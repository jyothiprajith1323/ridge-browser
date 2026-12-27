using System.Text.RegularExpressions;

namespace Ridge.Profiles;

/// <summary>
/// What <see cref="ProfileStore.Recover"/> found from operations that were cut short. Kept counts
/// folders with a Ridge name that could not be finished or are not recognised; the person should be told.
/// </summary>
public sealed record Recovery(int UnfinishedCreates, int UnfinishedDeletes, int UnfinishedEdits, int Kept);

/// <summary>
/// Profiles that are kept between launches. Each has its own folder with its own browser data, so
/// cookies, storage, cache and permissions of one are never in another's files.
///
///   root/store.lock                 held while the set of profiles changes
///   root/profile-ID/ridge-profile   marks the folder as ours
///   root/profile-ID/lock            held while the profile is open
///   root/profile-ID/profile.json    name, kind, avatar, settings
///   root/profile-ID/browser         the engine's data, one folder per profile
///   root/profile-ID/shell           Ridge's own state for this profile
///
/// Separate folders keep data apart. They are not a security boundary against programs that run as
/// the same user, and nothing here is encrypted.
/// </summary>
public sealed partial class ProfileStore
{
    public const int Most = 32;
    private const string Marker = "ridge-profile";
    private const string Description = "profile.json";
    private const string Browser = "browser";
    private const string Shell = "shell";
    private const string Kept = "profile-", Staging = "staging-", Trash = "trash-";
    private const int DescriptionLimit = 16 * 1024;

    private sealed record Stored(int Version, ProfileDetails Profile);
    private sealed record Backup(string Format, int Version, ProfileDetails Profile);
    private const string BackupFormat = "ridge-profile-backup";

    private readonly Func<string, bool> ownedByCaller;

    public ProfileStore(string root, Func<string, bool> ownedByCaller)
    {
        this.ownedByCaller = ownedByCaller;
        Root = Files.Root(root, ownedByCaller);
    }

    public string Root { get; }

    public IReadOnlyList<ProfileEntry> List()
    {
        var found = new List<ProfileEntry>();
        foreach (var folder in Directory.EnumerateDirectories(Root, Kept + "*").Order(StringComparer.Ordinal))
        {
            try
            {
                if (!Ours(folder)) continue;
                var details = Describe(folder);
                // Another window may be deleting it right now: gone is not damaged.
                if (details is null && !Directory.Exists(folder)) continue;
                found.Add(new ProfileEntry(ProfileId.Parse(Path.GetFileName(folder)[Kept.Length..]), details));
            }
            catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { }
        }
        return found;
    }

    public ProfileEntry Create(string name, ProfileKind kind, Avatar? avatar = null) =>
        Create(new ProfileDetails(name, kind, avatar ?? Avatar.For(kind), ProfileSettings.Default));

    private ProfileEntry Create(ProfileDetails details)
    {
        details.Checked();
        using var held = Changing();
        var all = List();
        if (all.Count >= Most) throw new ProfileException(Problem.TooMany);
        RefuseTaken(all, details.Name, except: null);

        // Built under another name and renamed when complete, so a listed profile is a whole one.
        var id = ProfileId.New();
        var folder = Path.Combine(Root, Staging + id);
        Files.MakeFolder(folder);
        Files.MakeFolder(Path.Combine(folder, Browser));
        Files.MakeFolder(Path.Combine(folder, Shell));
        File.WriteAllText(Path.Combine(folder, Files.Lock), "");
        Files.Replace(Path.Combine(folder, Description), new Stored(1, details));
        Files.WriteFlushed(Path.Combine(folder, Marker), id.Value);
        Directory.Move(folder, Folder(id));
        return new ProfileEntry(id, details);
    }

    public ProfileEntry Rename(ProfileId id, string name) => Edit(id, d => d with { Name = name });

    public ProfileEntry SetAvatar(ProfileId id, Avatar avatar) => Edit(id, d => d with { Avatar = avatar });

    public ProfileEntry SetSettings(ProfileId id, ProfileSettings settings) => Edit(id, d => d with { Settings = settings });

    private ProfileEntry Edit(ProfileId id, Func<ProfileDetails, ProfileDetails> change)
    {
        using var held = Changing();
        var folder = Existing(id);
        var details = change(Describe(folder) ?? throw new ProfileException(Problem.Damaged)).Checked();
        RefuseTaken(List(), details.Name, id);
        Files.Replace(Path.Combine(folder, Description), new Stored(1, details));
        return new ProfileEntry(id, details);
    }

    /// <summary>Gives a profile with an unreadable description a new one. Browser data stays as it is.</summary>
    public ProfileEntry Repair(ProfileId id, string name, ProfileKind kind)
    {
        using var held = Changing();
        var folder = Existing(id);
        if (Describe(folder) is not null) throw new ProfileException(Problem.NotAllowed);
        var details = new ProfileDetails(name, kind, Avatar.For(kind), ProfileSettings.Default).Checked();
        RefuseTaken(List(), name, id);
        Files.Replace(Path.Combine(folder, Description), new Stored(1, details));
        return new ProfileEntry(id, details);
    }

    /// <summary>Opens a profile for one window. A second open of the same profile is refused.</summary>
    public OpenProfile Open(ProfileId id)
    {
        using var held = Changing();
        var folder = Existing(id);
        var details = Describe(folder) ?? throw new ProfileException(Problem.Damaged);
        var use = Files.TryHold(Path.Combine(folder, Files.Lock)) ?? throw new ProfileException(Problem.InUse);
        try
        {
            // A redirected data folder would put this profile's data in someone else's.
            foreach (var part in new[] { Browser, Shell, Path.Combine(Browser, "EBWebView") })
            {
                var path = Path.Combine(folder, part);
                if (Path.Exists(path) && Files.IsLink(path)) throw new ProfileException(Problem.Redirected);
            }
            Files.MakeFolder(Path.Combine(folder, Browser));
            Files.MakeFolder(Path.Combine(folder, Shell));
            // A browser that outlived its window still has this data open.
            foreach (var live in new[] { "lockfile", Path.Combine("EBWebView", "lockfile") })
            {
                var path = Path.Combine(folder, Browser, live);
                if (!File.Exists(path)) continue;
                using var free = Files.TryHold(path) ?? throw new ProfileException(Problem.InUse);
            }
            return new OpenProfile(id, details, Path.Combine(folder, Browser), Path.Combine(folder, Shell), use);
        }
        catch { use.Dispose(); throw; }
    }

    /// <summary>
    /// Opens the target first, then closes the current profile. If the target cannot be opened, or
    /// the current one's views cannot be closed, the current profile stays open and usable.
    /// </summary>
    /// <param name="closeViews">Must return only when the current profile's engine has stopped.</param>
    public OpenProfile Switch(OpenProfile current, ProfileId id, Action closeViews)
    {
        if (current.Id == id) return current;
        var next = Open(id);
        try { closeViews(); }
        catch { next.Dispose(); throw; }
        current.Dispose();
        return next;
    }

    /// <summary>
    /// Deletes a profile and everything in it. The person types the profile's name; a damaged
    /// profile has no name, so its ID is typed instead.
    /// </summary>
    /// <returns>
    /// False when the profile is gone from the list but some of its files are still on disk, because
    /// another program holds them. Say so: <see cref="Recover"/> tries again at the next start.
    /// </returns>
    public bool Delete(ProfileId id, string typedName)
    {
        using var held = Changing();
        var folder = Existing(id);
        if (typedName != (Describe(folder)?.Name ?? id.Value)) throw new ProfileException(Problem.NotConfirmed);
        // Opening also needs the store lock, so a profile that is free now stays free until we are done.
        using (var use = Files.TryHold(Path.Combine(folder, Files.Lock)))
        {
            if (use is null) throw new ProfileException(Problem.InUse);
            if (Files.HasLink(folder)) throw new ProfileException(Problem.Linked);
            if (Files.EngineRunning(folder)) throw new ProfileException(Problem.InUse);
        }
        // The rename is the point of no return. Recover finishes the rest if it is cut short.
        var trash = Path.Combine(Root, Trash + id);
        try { Directory.Move(folder, trash); }
        catch (IOException) { throw new ProfileException(Problem.InUse); }
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (Empty(trash)) return true;
            Thread.Sleep(100);
        }
        return false;
    }

    /// <summary>Finishes or undoes what an interrupted run left. Call once at start.</summary>
    public Recovery Recover()
    {
        using var held = Changing();
        int creates = 0, deletes = 0, edits = 0, kept = 0;
        foreach (var folder in Directory.EnumerateDirectories(Root).ToArray())
        {
            var name = Path.GetFileName(folder);
            if (!FolderName().IsMatch(name) || Files.IsLink(folder) || !ownedByCaller(folder)) continue;
            if (name.StartsWith(Kept, StringComparison.Ordinal))
            {
                var next = Path.Combine(folder, Description + ".new");
                if (!Ours(folder)) kept++;
                else if (File.Exists(next)) { File.Delete(next); edits++; }
            }
            else if (name.StartsWith(Staging, StringComparison.Ordinal))
            {
                if (RemoveStaging(folder)) creates++; else kept++;
            }
            else if (Empty(trash: folder)) deletes++;
            else kept++;
        }
        return new Recovery(creates, deletes, edits, kept);
    }

    /// <summary>
    /// Writes the name, kind, avatar and settings to a new file. Browser data, sign-ins and
    /// migration plans are never included: a restored profile starts signed out.
    /// </summary>
    public void Export(ProfileId id, string file)
    {
        var details = Describe(Existing(id)) ?? throw new ProfileException(Problem.Damaged);
        Files.WriteNew(file, new Backup(BackupFormat, 1, details));
    }

    /// <summary>Makes a new profile from a backup. Refused whole if anything in it is unexpected.</summary>
    public ProfileEntry Import(string file, string? name = null)
    {
        var backup = Files.Read<Backup>(file, DescriptionLimit);
        if (backup.Format != BackupFormat || backup.Version != 1) throw new ProfileException(Problem.BadFile);
        return Create(name is null ? backup.Profile : backup.Profile with { Name = name });
    }

    private FileStream Changing()
    {
        var path = Path.Combine(Root, "store.lock");
        if (Path.Exists(path) && Files.IsLink(path)) throw new ProfileException(Problem.Redirected);
        for (var attempt = 0; attempt < 40; attempt++)
        {
            if (Files.TryHold(path) is { } held) return held;
            Thread.Sleep(50);
        }
        throw new ProfileException(Problem.Busy);
    }

    private string Folder(ProfileId id) => Path.Combine(Root, Kept + id);

    private string Existing(ProfileId id)
    {
        var folder = Folder(id);
        return id.Value is not null && Directory.Exists(folder) && Ours(folder)
            ? folder : throw new ProfileException(Problem.Unknown);
    }

    private bool Ours(string folder)
    {
        var name = Path.GetFileName(folder);
        var marker = Path.Combine(folder, Marker);
        return FolderName().IsMatch(name) && !Files.IsLink(folder) && ownedByCaller(folder)
            && File.Exists(marker) && !Files.IsLink(marker)
            && new FileInfo(marker).Length == 32 && File.ReadAllText(marker) == name[(name.IndexOf('-') + 1)..];
    }

    private static ProfileDetails? Describe(string folder)
    {
        try
        {
            var stored = Files.Read<Stored>(Path.Combine(folder, Description), DescriptionLimit);
            return stored.Version == 1 ? stored.Profile.Checked() : null;
        }
        catch (ProfileException error) when (error.Problem != Problem.Busy) { return null; }
    }

    private static void RefuseTaken(IEnumerable<ProfileEntry> all, string name, ProfileId? except)
    {
        if (all.Any(p => p.Id != except && p.Details is { } d && ProfileDetails.SameName(d.Name, name)))
            throw new ProfileException(Problem.NameTaken);
    }

    /// <summary>
    /// A folder that never became a profile may lack its marker, so only the empty parts that
    /// Create makes are removed. Anything else in it means it is kept.
    /// </summary>
    private static bool RemoveStaging(string folder)
    {
        try
        {
            string[] files = [Files.Lock, Description, Description + ".new", Marker];
            string[] folders = [Browser, Shell];
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
            {
                var name = Path.GetFileName(entry);
                var known = Directory.Exists(entry)
                    ? folders.Contains(name) && !Files.IsLink(entry) && !Directory.EnumerateFileSystemEntries(entry).Any()
                    : files.Contains(name);
                if (!known) return false;
            }
            foreach (var name in folders) if (Directory.Exists(Path.Combine(folder, name))) Directory.Delete(Path.Combine(folder, name));
            foreach (var name in files) File.Delete(Path.Combine(folder, name));
            Directory.Delete(folder);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Browser data goes first and the marker last, so a part-deleted folder is still ours.</summary>
    private bool Empty(string trash)
    {
        try
        {
            if (Directory.EnumerateFileSystemEntries(trash).Any())
            {
                if (!Ours(trash) || Files.HasLink(trash) || Files.EngineRunning(trash)) return false;
                // Windows does not delete a read-only file. There are no links here, so this stays inside.
                foreach (var file in Directory.EnumerateFiles(trash, "*", SearchOption.AllDirectories))
                {
                    if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) File.SetAttributes(file, FileAttributes.Normal);
                }
                foreach (var entry in Directory.EnumerateFileSystemEntries(trash).ToArray())
                {
                    if (Path.GetFileName(entry) == Marker) continue;
                    if (Directory.Exists(entry)) Directory.Delete(entry, recursive: true);
                    else File.Delete(entry);
                }
                File.Delete(Path.Combine(trash, Marker));
            }
            Directory.Delete(trash);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    [GeneratedRegex(@"\A(profile|staging|trash)-[0-9a-f]{32}\z")]
    private static partial Regex FolderName();
}

/// <summary>A profile in use. Holds its lock until disposed or the process ends.</summary>
public sealed class OpenProfile : IDisposable
{
    private readonly FileStream held;

    internal OpenProfile(ProfileId id, ProfileDetails details, string browserData, string shellState, FileStream held)
    {
        (Id, Details, BrowserData, ShellState) = (id, details, browserData, shellState);
        this.held = held;
    }

    public ProfileId Id { get; }
    public Persistence Persistence => Persistence.Persistent;
    public ProfileDetails Details { get; }

    /// <summary>The engine's user data folder. Give it to exactly one engine environment.</summary>
    public string BrowserData { get; }

    /// <summary>For Ridge's own per-profile files, such as tabs. Never inside the engine's folder.</summary>
    public string ShellState { get; }

    public bool Closed { get; private set; }

    /// <summary>Stop the engine first: this lets another window open or delete the profile.</summary>
    public void Dispose()
    {
        Closed = true;
        held.Dispose();
    }
}
