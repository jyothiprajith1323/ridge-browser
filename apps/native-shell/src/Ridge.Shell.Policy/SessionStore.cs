using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Ridge.Shell.Policy;

/// <summary>Why a folder was left alone.</summary>
public enum Keep { NotOurs, Linked, Active, InUse }

public sealed record Sweep(int Removed, IReadOnlyList<Keep> Kept);

/// <summary>
/// Temporary browser data, one folder per launch under a root of its own. Only folders this class
/// made, that nothing holds and that contain no link are ever deleted.
/// </summary>
public sealed partial class SessionStore
{
    private const string Marker = "ridge-native-shell-session";
    private const string Lock = "lock";
    private const string Data = "webview";

    /// <summary>
    /// Every folder below, but nothing that is a link and nothing behind one. Hidden files are included
    /// and an unreadable folder is an error: the defaults would skip both and could miss a live browser.
    /// </summary>
    private static readonly EnumerationOptions NeverThroughLinks = new()
    {
        RecurseSubdirectories = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        IgnoreInaccessible = false,
        MatchType = MatchType.Win32,
    };

    private readonly string root;
    private readonly Func<string, bool> ownedByCaller;

    public SessionStore(string root, Func<string, bool> ownedByCaller)
    {
        this.root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        this.ownedByCaller = ownedByCaller;
    }

    /// <summary>A root reached through a link or junction could lead anywhere, so it is refused.</summary>
    public void Prepare()
    {
        for (var path = root; path is not null; path = Path.GetDirectoryName(path))
        {
            if (Path.Exists(path) && IsLink(path)) throw new IOException("the data folder is redirected");
        }
        Directory.CreateDirectory(root);
        if (!ownedByCaller(root)) throw new IOException("the data folder belongs to someone else");
    }

    public Session Create()
    {
        Prepare();
        var name = "session-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        var folder = Path.Combine(root, name);
        Directory.CreateDirectory(folder);
        // Lock first, then mark: a marked folder has been locked, so a sweep cannot take a new one.
        var held = new FileStream(Path.Combine(folder, Lock), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        File.WriteAllText(Path.Combine(folder, Marker), name);
        var data = Path.Combine(folder, Data);
        Directory.CreateDirectory(data);
        return new Session(this, folder, data, held);
    }

    public Sweep SweepStale()
    {
        var removed = 0;
        var kept = new List<Keep>();
        if (!Directory.Exists(root)) return new Sweep(0, kept);
        foreach (var entry in Directory.EnumerateFileSystemEntries(root).ToArray())
        {
            var reason = Remove(entry);
            if (reason is null) removed++;
            else kept.Add(reason.Value);
        }
        return new Sweep(removed, kept);
    }

    /// <returns>Null when the folder is gone, otherwise why it was kept.</returns>
    internal Keep? Remove(string folder)
    {
        try
        {
            var name = Path.GetFileName(folder);
            if (Path.GetDirectoryName(folder) != root || !SessionName().IsMatch(name)) return Keep.NotOurs;
            if (IsLink(folder)) return Keep.Linked;
            if (!Directory.Exists(folder) || !ownedByCaller(folder)) return Keep.NotOurs;
            var marker = Path.Combine(folder, Marker);
            if (!File.Exists(marker) || IsLink(marker) || File.ReadAllText(marker) != name) return Keep.NotOurs;
            if (HasLink(folder)) return Keep.Linked;

            var lockPath = Path.Combine(folder, Lock);
            FileStream held;
            try { held = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { return Keep.Active; }
            using (held)
            {
                // The checks above ran before the lock was held, so the folder could have changed since.
                if (IsLink(folder)) return Keep.Linked;
                if (!ownedByCaller(folder)) return Keep.NotOurs;
                if (HasLink(folder)) return Keep.Linked;
                // A browser that outlived its host still holds this file open.
                foreach (var live in Directory.EnumerateFiles(folder, "lockfile", NeverThroughLinks))
                {
                    try { new FileStream(live, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose(); }
                    catch (IOException) { return Keep.InUse; }
                }
                // Browser data goes first. If that fails part way, the marker is still here.
                var data = Path.Combine(folder, Data);
                if (Directory.Exists(data)) Directory.Delete(data, recursive: true);
            }
            Directory.Delete(folder, recursive: true);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return Keep.InUse;
        }
    }

    private static bool IsLink(string path) => (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;

    private static bool HasLink(string folder)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
        {
            var attributes = File.GetAttributes(entry);
            if ((attributes & FileAttributes.ReparsePoint) != 0) return true;
            if ((attributes & FileAttributes.Directory) != 0 && HasLink(entry)) return true;
        }
        return false;
    }

    [GeneratedRegex("^session-[0-9a-f]{32}$")]
    private static partial Regex SessionName();
}

/// <summary>This launch's folder. Held until <see cref="Close"/> or the process ends.</summary>
public sealed class Session(SessionStore store, string folder, string data, FileStream held) : IDisposable
{
    public string Folder { get; } = folder;
    public string UserData { get; } = data;

    /// <returns>Null when everything was removed; otherwise the next start tries again.</returns>
    public Keep? Close()
    {
        held.Dispose();
        return store.Remove(Folder);
    }

    public void Dispose() => held.Dispose();
}
