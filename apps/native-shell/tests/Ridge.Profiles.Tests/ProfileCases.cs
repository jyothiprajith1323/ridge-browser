using System.Text;
using Ridge.Profiles;
using static Ridge.Profiles.Tests.Check;

namespace Ridge.Profiles.Tests;

internal static class ProfileCases
{
    public static IEnumerable<(string, Action)> All()
    {
        yield return ("profiles are created and listed", () => Scratch(folder =>
        {
            var store = Store(folder);
            foreach (var kind in Enum.GetValues<ProfileKind>()) store.Create(kind.ToString(), kind);
            var again = Store(folder).List();
            Same(5, again.Count);
            True(again.All(p => !p.Damaged && p.Details!.Avatar == Avatar.For(p.Details.Kind)));
        }));
        yield return ("each profile has its own browser data", () => Scratch(folder =>
        {
            var store = Store(folder);
            var a = store.Create("A", ProfileKind.Personal);
            var b = store.Create("B", ProfileKind.Company);
            using var openA = store.Open(a.Id);
            using var openB = store.Open(b.Id);
            File.WriteAllText(Path.Combine(openA.BrowserData, "Cookies"), "canary-a");
            True(openA.BrowserData != openB.BrowserData);
            var inB = Directory.EnumerateFiles(FolderOf(store, b), "*", SearchOption.AllDirectories);
            True(inB.All(f => Path.GetFileName(f) is "lock" || !File.ReadAllText(f).Contains("canary-a")));
            True(!openB.BrowserData.StartsWith(FolderOf(store, a), StringComparison.Ordinal));
        }));
        yield return ("the name never reaches a path", () => Scratch(folder =>
        {
            var store = Store(folder);
            store.Create("../../escape", ProfileKind.Custom);
            store.Create("CON", ProfileKind.Custom);
            True(Directory.EnumerateDirectories(store.Root).All(d => Path.GetFileName(d).Length == 40));
            True(!Directory.EnumerateFileSystemEntries(folder).Any(e => e.Contains("escape")));
        }));
        yield return ("misleading names are refused", () => Scratch(folder =>
        {
            var store = Store(folder);
            foreach (var bad in new[] { "", " a", "a ", "a\nb", "a\u202Eb", "a\u200Bb", "a\uFEFF", "\uD800", "e\u0301", "\uE000", new string('x', 41) })
                Refused(Problem.BadName, () => store.Create(bad, ProfileKind.Custom));
            store.Create("Work", ProfileKind.Custom);
            Refused(Problem.NameTaken, () => store.Create("WORK", ProfileKind.Custom));
            Same(1, store.List().Count);
        }));
        yield return ("rename, avatar and settings survive a restart", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("Old", ProfileKind.Custom);
            var other = store.Create("Other", ProfileKind.Custom);
            store.Rename(p.Id, "New");
            store.Rename(p.Id, "NEW"); // its own name in another case
            Refused(Problem.NameTaken, () => store.Rename(p.Id, "other"));
            store.SetAvatar(p.Id, new Avatar(AvatarSymbol.Star, AvatarColour.Rose));
            store.SetSettings(p.Id, new ProfileSettings(true, false, true));
            var all = Store(folder).List();
            var read = all.Single(e => e.Id == p.Id).Details!;
            Same("NEW", read.Name);
            Same(new Avatar(AvatarSymbol.Star, AvatarColour.Rose), read.Avatar);
            Same(new ProfileSettings(true, false, true), read.Settings);
            Same(ProfileSettings.Default, all.Single(e => e.Id == other.Id).Details!.Settings);
        }));
        yield return ("an open profile cannot be opened twice or deleted", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            using (store.Open(p.Id))
            {
                Refused(Problem.InUse, () => Store(folder).Open(p.Id));
                Refused(Problem.InUse, () => store.Delete(p.Id, "P"));
            }
            store.Open(p.Id).Dispose();
        }));
        yield return ("switching opens the next before closing the current", () => Scratch(folder =>
        {
            var store = Store(folder);
            var a = store.Create("A", ProfileKind.Personal);
            var b = store.Create("B", ProfileKind.Research);
            var current = store.Open(a.Id);
            var closed = 0;
            var next = store.Switch(current, b.Id, () => { closed++; True(!current.Closed); });
            Same(b.Id, next.Id);
            Same(1, closed);
            True(current.Closed);
            True(ReferenceEquals(next, store.Switch(next, b.Id, () => closed++)));
            Same(1, closed);
            next.Dispose();
        }));
        yield return ("a failed switch keeps the current profile", () => Scratch(folder =>
        {
            var store = Store(folder);
            var a = store.Create("A", ProfileKind.Personal);
            var b = store.Create("B", ProfileKind.Research);
            using var current = store.Open(a.Id);
            using (store.Open(b.Id)) Refused(Problem.InUse, () => store.Switch(current, b.Id, () => throw new InvalidOperationException()));
            try { store.Switch(current, b.Id, () => throw new TimeoutException()); True(false); } catch (TimeoutException) { }
            True(!current.Closed);
            Refused(Problem.InUse, () => store.Open(a.Id));
            store.Open(b.Id).Dispose(); // the target was let go
        }));
        yield return ("deletion needs the exact name", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("Keep me", ProfileKind.Personal);
            foreach (var typed in new[] { "", "keep me", "Keep me " }) Refused(Problem.NotConfirmed, () => store.Delete(p.Id, typed));
            Same(1, store.List().Count);
        }));
        yield return ("deletion removes everything and only that profile", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("Gone", ProfileKind.Personal);
            var other = store.Create("Stays", ProfileKind.Company);
            using (var open = store.Open(p.Id)) Directory.CreateDirectory(Path.Combine(open.BrowserData, "Default", "deep"));
            using (var open = store.Open(other.Id)) File.WriteAllText(Path.Combine(open.BrowserData, "Cookies"), "stays");
            True(store.Delete(p.Id, "Gone"));
            Same(other.Id, store.List().Single().Id);
            Same(1, Directory.EnumerateDirectories(store.Root).Count());
            Same("stays", File.ReadAllText(Path.Combine(FolderOf(store, other), "browser", "Cookies")));
            Refused(Problem.Unknown, () => store.Open(p.Id));
        }));
        yield return ("a profile with a link inside is not deleted", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            var outside = Directory.CreateDirectory(Path.Combine(folder, "outside")).FullName;
            File.WriteAllText(Path.Combine(outside, "file"), "precious");
            Link(Path.Combine(FolderOf(store, p), "browser", "link"), outside);
            Refused(Problem.Linked, () => store.Delete(p.Id, "P"));
            Same("precious", File.ReadAllText(Path.Combine(outside, "file")));
            Same(1, store.List().Count);
        }));
        yield return ("a redirected browser folder is not opened", () => Scratch(folder =>
        {
            var store = Store(folder);
            var a = store.Create("A", ProfileKind.Personal);
            var b = store.Create("B", ProfileKind.Company);
            var data = Path.Combine(FolderOf(store, a), "browser");
            Directory.Delete(data);
            Link(data, Path.Combine(FolderOf(store, b), "browser"));
            Refused(Problem.Redirected, () => store.Open(a.Id));
        }));
        yield return ("files that cannot be deleted yet are reported and finished later", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            var deep = Directory.CreateDirectory(Path.Combine(FolderOf(store, p), "browser", "deep")).FullName;
            var file = Path.Combine(deep, "Cookies");
            File.WriteAllText(file, "x");
            File.SetAttributes(file, FileAttributes.ReadOnly);
            if (OperatingSystem.IsWindows())
            {
                // Held with delete sharing, so the folder can be renamed but the file cannot be opened again.
                var other = store.Create("Read only", ProfileKind.Personal);
                var plain = Path.Combine(FolderOf(store, other), "browser", "Cookies");
                File.WriteAllText(plain, "x");
                File.SetAttributes(plain, FileAttributes.ReadOnly);
                True(store.Delete(other.Id, "Read only"), "read-only files are deleted");
                Directory.Move(FolderOf(store, p), Path.Combine(store.Root, "trash-" + p.Id));
                using (File.Open(Path.Combine(store.Root, "trash-" + p.Id, "browser", "deep", "Cookies"), FileMode.Open, FileAccess.Read, FileShare.Read))
                    Same(new Recovery(0, 0, 0, 1), store.Recover());
            }
            else
            {
                File.SetUnixFileMode(deep, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                True(!store.Delete(p.Id, "P"), "not finished");
                Same(0, store.List().Count);
                Same(new Recovery(0, 0, 0, 1), store.Recover());
                File.SetUnixFileMode(Path.Combine(store.Root, "trash-" + p.Id, "browser", "deep"),
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
            Same(new Recovery(0, 1, 0, 0), store.Recover());
        }));
        yield return ("an unrecognised profile folder is reported, not hidden", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            File.WriteAllText(Path.Combine(FolderOf(store, p), "ridge-profile"), ""); // as after a power cut
            Same(0, store.List().Count);
            Same(new Recovery(0, 0, 0, 1), store.Recover());
            True(Directory.Exists(FolderOf(store, p)));
        }));
        yield return ("a running engine blocks opening", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            var engine = Directory.CreateDirectory(Path.Combine(FolderOf(store, p), "browser", "EBWebView")).FullName;
            using (File.Open(Path.Combine(engine, "lockfile"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                Refused(Problem.InUse, () => store.Open(p.Id));
            store.Open(p.Id).Dispose();
        }));
        yield return ("a running engine blocks deletion", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            using (File.Open(Path.Combine(FolderOf(store, p), "browser", "lockfile"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                Refused(Problem.InUse, () => store.Delete(p.Id, "P"));
            store.Delete(p.Id, "P");
        }));
        yield return ("an interrupted create is undone", () => Scratch(folder =>
        {
            var store = Store(folder);
            var made = store.Create("Whole", ProfileKind.Personal);
            var half = Directory.CreateDirectory(Path.Combine(store.Root, "staging-" + new string('a', 32))).FullName;
            Directory.CreateDirectory(Path.Combine(half, "browser"));
            File.WriteAllText(Path.Combine(half, "profile.json.new"), "{");
            Directory.CreateDirectory(Path.Combine(store.Root, "staging-" + new string('b', 32)));
            Same(new Recovery(2, 0, 0, 0), store.Recover());
            Same(made.Id, store.List().Single().Id);
        }));
        yield return ("an interrupted delete is finished", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            File.WriteAllText(Path.Combine(FolderOf(store, p), "browser", "Cookies"), "x");
            Directory.Move(FolderOf(store, p), Path.Combine(store.Root, "trash-" + p.Id));
            Same(0, store.List().Count);
            Directory.CreateDirectory(Path.Combine(store.Root, "trash-" + new string('c', 32))); // stopped at the last step
            Same(new Recovery(0, 2, 0, 0), store.Recover());
            True(!Directory.EnumerateDirectories(store.Root).Any());
        }));
        yield return ("an interrupted edit keeps the old description", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("Old", ProfileKind.Personal);
            File.WriteAllText(Path.Combine(FolderOf(store, p), "profile.json.new"), "{\"version\":1,");
            Same("Old", store.List().Single().Details!.Name);
            Same(new Recovery(0, 0, 1, 0), store.Recover());
            Same(new Recovery(0, 0, 0, 0), store.Recover());
        }));
        yield return ("recovery leaves unknown folders alone", () => Scratch(folder =>
        {
            var store = Store(folder);
            var staging = Directory.CreateDirectory(Path.Combine(store.Root, "staging-" + new string('d', 32))).FullName;
            File.WriteAllText(Path.Combine(staging, "notes.txt"), "mine");
            var trash = Directory.CreateDirectory(Path.Combine(store.Root, "trash-" + new string('e', 32))).FullName;
            File.WriteAllText(Path.Combine(trash, "notes.txt"), "mine");
            var other = Directory.CreateDirectory(Path.Combine(store.Root, "trash-mine")).FullName;
            Same(new Recovery(0, 0, 0, 2), store.Recover());
            True(File.Exists(Path.Combine(staging, "notes.txt")) && File.Exists(Path.Combine(trash, "notes.txt")) && Directory.Exists(other));
        }));
        yield return ("a damaged description keeps the data and can be repaired", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            File.WriteAllText(Path.Combine(FolderOf(store, p), "browser", "Cookies"), "kept");
            File.WriteAllText(Path.Combine(FolderOf(store, p), "profile.json"), "junk");
            True(store.List().Single().Damaged);
            Refused(Problem.Damaged, () => store.Open(p.Id));
            Refused(Problem.NotConfirmed, () => store.Delete(p.Id, "P"));
            store.Repair(p.Id, "Back", ProfileKind.Personal);
            Refused(Problem.NotAllowed, () => store.Repair(p.Id, "Again", ProfileKind.Personal));
            using var open = store.Open(p.Id);
            Same("kept", File.ReadAllText(Path.Combine(open.BrowserData, "Cookies")));
        }));
        yield return ("a changed description is refused", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            var file = Path.Combine(FolderOf(store, p), "profile.json");
            var good = File.ReadAllText(file);
            foreach (var bad in new[]
            {
                good.Replace("\"version\": 1", "\"version\": 2"),
                good.Replace("\"version\": 1", "\"version\": 1, \"smartScreen\": false"),
                good.Replace("\"name\": \"P\"", "\"name\": \"P\", \"name\": \"Q\""),
                good.Replace("\"name\": \"P\"", "\"name\": null"),
                good.Replace("\"kind\": \"personal\"", "\"kind\": 0"),
                good + new string(' ', 20000),
            })
            {
                True(bad != good, "the test changed the file");
                File.WriteAllText(file, bad);
                True(store.List().Single().Damaged, bad.Length > 1000 ? "oversized" : bad);
            }
            File.WriteAllText(file, good);
            True(!store.List().Single().Damaged);
        }));
        yield return ("a backup holds no browser data", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("Backed up", ProfileKind.Research, new Avatar(AvatarSymbol.Book, AvatarColour.Green));
            using (var open = store.Open(p.Id))
            {
                File.WriteAllText(Path.Combine(open.BrowserData, "Cookies"), "secret-canary");
                MigrationPlan.Load(open).Add(AccountProvider.GitHub, "label-canary");
            }
            var file = Path.Combine(folder, "backup.json");
            store.Export(p.Id, file);
            var text = File.ReadAllText(file);
            True(!text.Contains("canary") && !text.Contains(p.Id.Value) && !text.Contains(folder));
            Refused(Problem.FileExists, () => store.Export(p.Id, file));
            Refused(Problem.NameTaken, () => store.Import(file));
            var copy = store.Import(file, "Restored");
            Same(p.Details!.Avatar, copy.Details!.Avatar);
            using var fresh = store.Open(copy.Id);
            True(!Directory.EnumerateFileSystemEntries(fresh.BrowserData).Any() && !Directory.EnumerateFileSystemEntries(fresh.ShellState).Any());
        }));
        yield return ("an invalid backup is refused whole", () => Scratch(folder =>
        {
            var store = Store(folder);
            var p = store.Create("P", ProfileKind.Personal);
            var file = Path.Combine(folder, "backup.json");
            store.Export(p.Id, file);
            store.Delete(p.Id, "P");
            var good = File.ReadAllText(file);
            foreach (var bad in new[]
            {
                "", "[]", "null", "url,username,password\nhttps://example.org,a,b\n",
                good.Replace("ridge-profile-backup", "other"), good.Replace("\"version\": 1", "\"version\": 9"),
                good.Replace("\"version\": 1", "\"version\": 1, \"cookies\": []"), new string('x', 20000),
            })
            {
                File.WriteAllText(file, bad);
                Refused(Problem.BadFile, () => store.Import(file));
            }
            File.WriteAllBytes(file, [0xff, 0xfe, 0x00]);
            Refused(Problem.BadFile, () => store.Import(file));
            Refused(Problem.BadFile, () => store.Import(Path.Combine(folder, "absent.json")));
            Same(0, store.List().Count);
            Same(new Recovery(0, 0, 0, 0), store.Recover());
        }));
        yield return ("another browser's folder is refused", () => Scratch(folder =>
        {
            foreach (var place in new[] { "Microsoft/Edge/User Data", "microsoft/edge", "Google/Chrome/x", "BraveSoftware", ".mozilla/firefox", "a/User Data/b" })
            {
                Refused(Problem.RealBrowserData, () => new ProfileStore(Path.Combine(folder, place), _ => true));
            }
            var renamed = Directory.CreateDirectory(Path.Combine(folder, "renamed")).FullName;
            File.WriteAllText(Path.Combine(renamed, "Local State"), "{}");
            Refused(Problem.RealBrowserData, () => new ProfileStore(renamed, _ => true));
            Refused(Problem.RealBrowserData, () => new ProfileStore(Path.Combine(renamed, "profiles"), _ => true));
            True(!Directory.Exists(Path.Combine(folder, "Microsoft")), "nothing was made");
        }));
        yield return ("a redirected or foreign root is refused", () => Scratch(folder =>
        {
            var real = Directory.CreateDirectory(Path.Combine(folder, "real")).FullName;
            Link(Path.Combine(folder, "link"), real);
            Refused(Problem.Redirected, () => new ProfileStore(Path.Combine(folder, "link", "profiles"), _ => true));
            Refused(Problem.NotOurs, () => new ProfileStore(Path.Combine(folder, "other"), _ => false));
            True(!Directory.EnumerateFileSystemEntries(real).Any());
        }));
        yield return ("two stores changing at once do not lose a profile", () => Scratch(folder =>
        {
            var stores = new[] { Store(folder), Store(folder) };
            Parallel.For(0, 12, i => stores[i % 2].Create($"P{i}", ProfileKind.Custom));
            Same(12, Store(folder).List().Count);
        }));
        yield return ("the number of profiles is limited", () => Scratch(folder =>
        {
            var store = Store(folder);
            for (var i = 0; i < ProfileStore.Most; i++) store.Create($"P{i}", ProfileKind.Custom);
            Refused(Problem.TooMany, () => store.Create("more", ProfileKind.Custom));
        }));
        yield return ("agent sessions never touch profiles", () => Scratch(folder =>
        {
            var store = Store(folder);
            store.Create("Personal", ProfileKind.Personal);
            var before = Tree(store.Root);
            foreach (var root in new[] { store.Root, Path.Combine(store.Root, "agents"), folder, store.Root.ToUpperInvariant() })
                Refused(Problem.Overlapping, () => new TemporarySessions(root, TemporaryKind.Agent, store.Root, _ => true));
            var agents = new TemporarySessions(Path.Combine(folder, "agents"), TemporaryKind.Agent, store.Root, _ => true);
            using (var one = agents.Start())
            using (var two = agents.Start())
            {
                True(one.BrowserData != two.BrowserData);
                True(!Directory.EnumerateFileSystemEntries(one.BrowserData).Any(), "starts signed out");
                File.WriteAllText(Path.Combine(one.BrowserData, "Cookies"), "agent");
                Same((0, 2), agents.Sweep());
            }
            agents.Sweep();
            Same(before, Tree(store.Root));
            True(!Directory.EnumerateFileSystemEntries(agents.Root).Any(), "nothing left");
        }));
        yield return ("guest and agent sweeps leave each other alone", () => Scratch(folder =>
        {
            var shared = Path.Combine(folder, "temporary");
            var agents = new TemporarySessions(shared, TemporaryKind.Agent, Path.Combine(folder, "profiles"), _ => true);
            var guests = new TemporarySessions(shared, TemporaryKind.Guest, Path.Combine(folder, "profiles"), _ => true);
            var name = "guest-" + new string('f', 32);
            var gone = Directory.CreateDirectory(Path.Combine(shared, name)).FullName;
            File.WriteAllText(Path.Combine(gone, "ridge-temporary"), name);
            Same((0, 1), agents.Sweep());
            Same((1, 0), guests.Sweep());
        }));
        yield return ("a temporary session with a link is kept", () => Scratch(folder =>
        {
            var agents = new TemporarySessions(Path.Combine(folder, "agents"), TemporaryKind.Agent, Path.Combine(folder, "profiles"), _ => true);
            var outside = Directory.CreateDirectory(Path.Combine(folder, "outside")).FullName;
            File.WriteAllText(Path.Combine(outside, "file"), "precious");
            var session = agents.Start();
            Link(Path.Combine(session.BrowserData, "link"), outside);
            True(!session.Close());
            Same("precious", File.ReadAllText(Path.Combine(outside, "file")));
        }));
        yield return ("messages carry no path or name", () => Scratch(folder =>
        {
            foreach (var problem in Enum.GetValues<Problem>())
            {
                var text = new ProfileException(problem).Message;
                True(text.Length > 10 && !text.Contains('/') && !text.Contains('\\') && text != "The request was refused.", problem.ToString());
            }
        }));
    }

    private static string Tree(string folder)
    {
        var text = new StringBuilder();
        foreach (var entry in Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            text.AppendLine($"{entry} {(File.Exists(entry) ? new FileInfo(entry).Length + " " + File.GetLastWriteTimeUtc(entry).Ticks : "")}");
        return text.ToString();
    }
}
