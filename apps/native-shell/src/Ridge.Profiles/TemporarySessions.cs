using System.Text.RegularExpressions;

namespace Ridge.Profiles;

public enum TemporaryKind { Guest, Agent }

/// <summary>
/// Sessions that leave nothing behind. Guest sessions are for a person; agent sessions are the only
/// kind automation gets. Neither can open a profile: this class has no reference to
/// <see cref="ProfileStore"/>, takes no profile ID and refuses a root that touches the profiles.
/// </summary>
public sealed partial class TemporarySessions
{
    private const string Marker = "ridge-temporary";
    private const string Browser = "browser";

    private readonly Func<string, bool> ownedByCaller;
    private readonly string prefix;

    public TemporarySessions(string root, TemporaryKind kind, string profilesRoot, Func<string, bool> ownedByCaller)
    {
        var profiles = Path.TrimEndingDirectorySeparator(Path.GetFullPath(profilesRoot));
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        if (Inside(full, profiles) || Inside(profiles, full)) throw new ProfileException(Problem.Overlapping);
        this.ownedByCaller = ownedByCaller;
        Kind = kind;
        prefix = kind == TemporaryKind.Agent ? "agent-" : "guest-";
        Root = Files.Root(full, ownedByCaller);
    }

    public string Root { get; }
    public TemporaryKind Kind { get; }

    public TemporarySession Start()
    {
        var name = prefix + ProfileId.New();
        var folder = Path.Combine(Root, name);
        Files.MakeFolder(folder);
        // Lock, then mark: a marked folder has been locked, so a sweep cannot take a new one.
        var held = Files.TryHold(Path.Combine(folder, Files.Lock)) ?? throw new ProfileException(Problem.Busy);
        try
        {
            File.WriteAllText(Path.Combine(folder, Marker), name);
            var data = Path.Combine(folder, Browser);
            Files.MakeFolder(data);
            return new TemporarySession(this, folder, data, held);
        }
        catch { held.Dispose(); throw; }
    }

    /// <summary>Removes sessions whose owner has gone.</summary>
    public (int Removed, int Kept) Sweep()
    {
        int removed = 0, kept = 0;
        foreach (var folder in Directory.EnumerateDirectories(Root).ToArray())
        {
            if (Remove(folder)) removed++; else kept++;
        }
        return (removed, kept);
    }

    internal bool Remove(string folder)
    {
        try
        {
            var name = Path.GetFileName(folder);
            var marker = Path.Combine(folder, Marker);
            if (Path.GetDirectoryName(folder) != Root || !SessionName().IsMatch(name)
                || !name.StartsWith(prefix, StringComparison.Ordinal)
                || Files.IsLink(folder) || !ownedByCaller(folder)
                || !File.Exists(marker) || Files.IsLink(marker) || File.ReadAllText(marker) != name) return false;
            using (var held = Files.TryHold(Path.Combine(folder, Files.Lock)))
            {
                // Links are looked for under the lock, so none can appear from another Ridge process.
                if (held is null || Files.HasLink(folder) || Files.EngineRunning(folder)) return false;
                var data = Path.Combine(folder, Browser);
                if (Directory.Exists(data)) Directory.Delete(data, recursive: true);
            }
            Directory.Delete(folder, recursive: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    private static bool Inside(string path, string parent) =>
        path.Equals(parent, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(Path.TrimEndingDirectorySeparator(parent) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\A(agent|guest)-[0-9a-f]{32}\z")]
    private static partial Regex SessionName();
}

public sealed class TemporarySession : IDisposable
{
    private readonly TemporarySessions owner;
    private readonly string folder;
    private readonly FileStream held;

    internal TemporarySession(TemporarySessions owner, string folder, string browserData, FileStream held)
    {
        (this.owner, this.folder, this.held) = (owner, folder, held);
        BrowserData = browserData;
    }

    public TemporaryKind Kind => owner.Kind;
    public Persistence Persistence => Persistence.Disposable;
    public string BrowserData { get; }
    internal string Name => Path.GetFileName(folder);

    /// <summary>Stop the engine first. Files it lets go of a moment later are tried again for a second.</summary>
    /// <returns>False when something is still using it; a later sweep tries again.</returns>
    public bool Close()
    {
        held.Dispose();
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (owner.Remove(folder)) return true;
            Thread.Sleep(100);
        }
        return false;
    }

    public void Dispose() => Close();
}
