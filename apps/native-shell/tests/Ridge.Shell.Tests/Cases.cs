using System.Diagnostics;
using Ridge.Shell.Policy;

namespace Ridge.Shell.Tests;

internal static class Cases
{
    private static readonly string[] Everywhere =
    [
        "a tab sleeps after its wait", "a chosen tab does not sleep", "a tab that cannot sleep waits again",
        "a page is unloaded only when all is known", "a site has a second page and no other", "an address finds only exact pages", "a gate says what state it is in",
        "standard users only", "exact destinations only", "every request is answered by the host",
        "content hidden until validated",
        "stale and cancelled completions are ignored", "a failed process stays hidden",
        "a hidden page says why", "every refusal is described", "a refused link is reported once", "repeated refusals are not spoken in a loop", "runtime floor",
        "a session is created, held and removed", "two sessions do not disturb each other",
        "a stale session is swept", "unrelated folders are left alone",
        "a redirected root is refused", "someone else's folder is refused", "a live browser lockfile is refused",
        "a live lockfile in a hidden folder is refused", "a link that appears after the first check is refused",
    ];

    // Links inside a session: junctions on Windows, which need no privilege; symbolic links elsewhere.
    public static List<string> Expected(bool windows) =>
        [.. Everywhere, windows ? "a junction is refused" : "a link inside is refused"];

    private static void True(bool value, string what = "condition")
    {
        if (!value) throw new InvalidOperationException($"not true: {what}");
    }

    private static void Same<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"expected {expected}, got {actual}");
    }

    private static void Scratch(Action<string> body)
    {
        var folder = Directory.CreateTempSubdirectory("ridge-native-test-").FullName;
        try { body(folder); }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static SessionStore Store(string root) => new(Path.Combine(root, "root"), _ => true);

    /// <summary>A session whose host has gone: its lock is free and its files remain.</summary>
    private static string Abandoned(SessionStore store)
    {
        var session = store.Create();
        File.WriteAllText(Path.Combine(session.UserData, "Cookies"), "synthetic");
        session.Dispose();
        return session.Folder;
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        var tab = Fixtures.Tabs[0];
        var page = tab.Page;

        yield return ("a tab sleeps after its wait", () =>
        {
            var sleep = new TabSleep<int>(TimeSpan.FromMinutes(15));
            static TimeSpan At(double minutes) => TimeSpan.FromMinutes(minutes);
            Same(null, sleep.Wait(At(0)));
            sleep.Left(1, At(0));
            sleep.Left(2, At(5));
            sleep.Left(1, At(10)); // said again: the wait does not start again
            Same(At(5), sleep.Wait(At(10))!.Value);
            Same(0, sleep.Due(At(14.9)).Count);
            True(sleep.Due(At(15)).SequenceEqual([1]), "only the first is due");
            Same(TimeSpan.Zero, sleep.Wait(At(16))!.Value);
            sleep.Settled(1); // asleep
            Same(At(4), sleep.Wait(At(16))!.Value);
            True(sleep.Due(At(20)).SequenceEqual([2]), "then the second");
        });

        yield return ("a chosen tab does not sleep", () =>
        {
            var sleep = new TabSleep<int>(TabSleep.Default);
            sleep.Left(0, TimeSpan.Zero);
            sleep.Settled(0); // on screen again
            Same(0, sleep.Due(TimeSpan.FromDays(1)).Count);
            Same(null, sleep.Wait(TimeSpan.FromDays(1)));
        });

        yield return ("a tab that cannot sleep waits again", () =>
        {
            var sleep = new TabSleep<int>(TimeSpan.FromMinutes(15));
            sleep.Left(1, TimeSpan.Zero);
            sleep.Again(1, TimeSpan.FromMinutes(15));
            sleep.Again(0, TimeSpan.FromMinutes(15)); // was not waiting, so still is not
            Same(0, sleep.Due(TimeSpan.FromMinutes(29)).Count);
            True(sleep.Due(TimeSpan.FromMinutes(30)).SequenceEqual([1]));
        });

        yield return ("a page is unloaded only when all is known", () =>
        {
            var safe = new PageFacts(OnScreen: false, Loaded: true, Restorable: true, Audible: false, Downloading: false, Asking: false, Edited: false);
            Same(null, Unloading.Reason(safe));
            foreach (var (facts, why) in new[]
            {
                (safe with { OnScreen = true }, Kept.OnScreen), (safe with { Loaded = false }, Kept.NotLoaded),
                (safe with { Restorable = false }, Kept.NotKnownSafe),
                (safe with { Audible = true }, Kept.Audible), (safe with { Audible = null }, Kept.Audible),
                (safe with { Downloading = true }, Kept.Downloading), (safe with { Downloading = null }, Kept.Downloading),
                (safe with { Asking = true }, Kept.Asking), (safe with { Asking = null }, Kept.Asking),
                (safe with { Edited = true }, Kept.Edited), (safe with { Edited = null }, Kept.Edited),
            })
                Same(why, Unloading.Reason(facts));
            True(Unloading.Reason(default) is not null, "knowing nothing keeps the page");
        });

        yield return ("a site has a second page and no other", () =>
        {
            foreach (var site in Fixtures.Tabs)
            {
                True(site.MayNavigate($"https://{site.Host}/second.html") && site.MayLoad($"https://{site.Host}/second.html"));
                Same(Serve.Packaged, Serving.Decide(site, $"https://{site.Host}/second.html", false));
                foreach (var name in new[] { "third.html", "second.html?x", "second.html#x", "Second.html", "../second.html", "" })
                    True(!site.MayLoad($"https://{site.Host}/{name}"), name);
            }
            True(!tab.MayNavigate(Fixtures.Tabs[1].More[0]), "another site's second page");
        });

        yield return ("an address finds only exact pages", () =>
        {
            Same((tab, page), Fixtures.Find(Fixtures.Tabs, page)!.Value);
            Same((tab, page), Fixtures.Find(Fixtures.Tabs, "https://alpha.ridge.invalid/")!.Value);
            Same((tab, tab.More[0]), Fixtures.Find(Fixtures.Tabs, tab.More[0])!.Value);
            foreach (var uri in new[] { "", "https://example.org/", "http://alpha.ridge.invalid/", "https://alpha.ridge.invalid", "https://alpha.ridge.invalid/?q",
                         "https://alpha.ridge.invalid:443/", "https://alpha.ridge.invalid.example.org/", tab.Resources[0] })
                Same(null, Fixtures.Find(Fixtures.Tabs, uri));
            // A test server is found by its exact page only, never by its bare name.
            var server = new FixtureTab("Server", "https://127.0.0.1:4443/index.html", []);
            Same(null, Fixtures.Find([server], "https://127.0.0.1/"));
            True(Fixtures.Find([server], server.Page) is not null);
        });

        yield return ("a gate says what state it is in", () =>
        {
            var gate = new TabGate(tab);
            Same(GateState.Loading, gate.State);
            gate.Starting(1, page);
            Same(GateState.Loading, gate.State);
            True(!gate.Completed(7, true, page), "not the one being waited for");
            True(gate.Completed(1, true, page));
            Same(GateState.Shown, gate.State);
            gate.SourceChanged("https://example.org/");
            Same(GateState.Blocked, gate.State);
            gate.Starting(2, tab.More[0]);
            gate.Completed(2, true, tab.More[0]);
            Same(GateState.Shown, gate.State);
            gate.Fail();
            Same(GateState.Failed, gate.State);
            True(!gate.Starting(3, page), "only a new gate opens again");
        });

        yield return ("standard users only", () =>
        {
            Same(null, Privilege.Refusal(new TokenFacts(false, Privilege.Medium)));
            Same(null, Privilege.Refusal(new TokenFacts(false, Privilege.Medium + 0x100)));
            foreach (var token in new TokenFacts[] { new(true, Privilege.Medium), new(false, Privilege.High),
                         new(true, Privilege.High), new(false, 0x4000), new(false, 0x1000), new(false, 0) })
                True(Privilege.Refusal(token) is not null, token.ToString());
        });

        yield return ("exact destinations only", () =>
        {
            True(tab.MayNavigate(page) && tab.MayLoad(tab.Resources[0]));
            True(!tab.MayNavigate(tab.Resources[0]), "a resource is not a destination");
            foreach (var uri in new[]
            {
                Fixtures.Tabs[1].Page, page + "?q=1", page + "#x", page.Replace("https", "http"),
                page.ToUpperInvariant(), "https://alpha.ridge.invalid/", "https://alpha.ridge.invalid:443/index.html",
                "https://user@alpha.ridge.invalid/index.html", "https://alpha.ridge.invalid.example.org/index.html",
                "https://alpha.ridge.invalid/../index.html", "https://example.org/", "about:blank", "file:///index.html",
                "data:text/html,x", "javascript:alert(1)", "ms-settings:", "",
            })
                True(!tab.MayLoad(uri), uri);
        });

        yield return ("every request is answered by the host", () =>
        {
            // The application's tabs: its own files, never the network, whatever the caller asks.
            foreach (var loopback in new[] { false, true })
            {
                Same(Serve.Packaged, Serving.Decide(tab, page, loopback));
                Same(Serve.Packaged, Serving.Decide(tab, tab.Resources[0], loopback));
                Same(Serve.Refuse, Serving.Decide(tab, "https://example.org/", loopback));
            }
            // A tab elsewhere is refused unless it is on 127.0.0.1 and the harness asked for that.
            var local = new FixtureTab("Local", "https://127.0.0.1:4443/index.html", []);
            var named = new FixtureTab("Named", "https://localhost:4443/index.html", []);
            var remote = new FixtureTab("Remote", "https://example.org/index.html", []);
            Same(Serve.Refuse, Serving.Decide(local, local.Page, false));
            Same(Serve.PassThrough, Serving.Decide(local, local.Page, true));
            Same(Serve.Refuse, Serving.Decide(local, "https://127.0.0.1:4443/other.html", true));
            Same(Serve.Refuse, Serving.Decide(named, named.Page, true));
            Same(Serve.Refuse, Serving.Decide(remote, remote.Page, true));
        });

        yield return ("content hidden until validated", () =>
        {
            var gate = new TabGate(tab);
            Same(TabGate.Blocked, gate.Origin);
            True(gate.Starting(1, page) && !gate.Visible);
            gate.Completed(1, true, page);
            True(gate.Visible);
            Same("LOCAL FIXTURE · alpha.ridge.invalid", gate.Origin);
            True(!gate.Starting(2, "https://example.org/") && gate.Visible, "a refusal changes nothing");
            gate.SourceChanged("https://example.org/");
            Same(TabGate.Blocked, gate.Origin);
            gate.Starting(3, page);
            gate.Completed(3, false, page);
            True(!gate.Visible, "a failed load stays hidden");
            gate.Starting(4, page);
            gate.Completed(4, true, "about:blank");
            True(!gate.Visible, "the source is checked again");
        });

        yield return ("stale and cancelled completions are ignored", () =>
        {
            var gate = new TabGate(tab);
            gate.Starting(1, page);
            gate.Starting(2, page);
            gate.Completed(1, true, page);
            True(!gate.Visible, "older navigation");
            gate.Completed(2, true, page);
            gate.Completed(9, false, "about:blank");
            True(gate.Visible, "a cancelled navigation hides nothing");
        });

        yield return ("a failed process stays hidden", () =>
        {
            var gate = new TabGate(tab);
            gate.Starting(1, page);
            gate.Fail();
            gate.Completed(1, true, page);
            True(!gate.Visible && !gate.Starting(2, page));
        });

        yield return ("a hidden page says why", () =>
        {
            var gate = new TabGate(tab);
            gate.SourceChanged("about:blank");
            Same("Loading a local page…", gate.Notice);
            gate.Starting(1, page);
            Same("Loading a local page…", gate.Notice);
            gate.Completed(1, true, page);
            Same("", gate.Notice);
            gate.SourceChanged("https://example.org/");
            Same("This page is blocked, so it is not shown.", gate.Notice);
            gate.Fail();
            Same("This page stopped.", gate.Notice);
        });

        yield return ("every refusal is described", () =>
        {
            var kinds = Enum.GetValues<Denied>();
            var texts = kinds.Select(kind => Refusals.Describe("Alpha", kind)).ToList();
            Same(kinds.Length, texts.Distinct().Count());
            foreach (var text in texts) True(text.StartsWith("Blocked in Alpha: ") && text.EndsWith('.'), text);
        });

        yield return ("a refused link is reported once", () =>
        {
            var link = new RefusedNavigation();
            True(!link.IsOwnRequest("https://example.org/"), "nothing was refused yet");
            link.Refused("https://example.org/#part");
            True(!link.IsOwnRequest("https://example.org/x.png"), "another file is its own refusal");
            True(link.IsOwnRequest("https://example.org/"), "the link's own request");
            True(!link.IsOwnRequest("https://example.org/"), "only once");
        });

        yield return ("repeated refusals are not spoken in a loop", () =>
        {
            var pace = new AnnouncementPace();
            True(pace.Offer(), "the first is spoken at once");
            for (var i = 0; i < 1000; i++) True(!pace.Offer(), "nothing more during the pause");
            True(pace.PauseEnded(), "the latest is spoken once after it");
            True(!pace.Offer(), "which starts another pause");
            True(pace.PauseEnded() && !pace.PauseEnded(), "then it is over");
            True(pace.Offer(), "and the next is spoken at once");
        });

        yield return ("runtime floor", () =>
        {
            True(RuntimeFloor.Accepts("157.0.0.0") && RuntimeFloor.Accepts("159.0.4400.1"));
            foreach (var version in new[] { "156.0.9999.0", "160.0.1.0 beta", "", null, "latest" })
                True(!RuntimeFloor.Accepts(version), version ?? "null");
        });

        yield return ("a session is created, held and removed", () => Scratch(root =>
        {
            var store = Store(root);
            var session = store.Create();
            True(Directory.Exists(session.UserData));
            Same(Keep.Active, store.SweepStale().Kept.Single());
            Same(null, session.Close());
            True(!Directory.Exists(session.Folder));
        }));

        yield return ("two sessions do not disturb each other", () => Scratch(root =>
        {
            var store = Store(root);
            var first = store.Create();
            var second = store.Create();
            True(first.Folder != second.Folder);
            Same(null, first.Close());
            True(Directory.Exists(second.UserData));
            Same(null, second.Close());
        }));

        yield return ("a stale session is swept", () => Scratch(root =>
        {
            var store = Store(root);
            var folder = Abandoned(store);
            Same(1, store.SweepStale().Removed);
            True(!Directory.Exists(folder));
        }));

        yield return ("unrelated folders are left alone", () => Scratch(root =>
        {
            var store = Store(root);
            store.Prepare();
            var inside = Path.Combine(root, "root");
            var look = "session-" + new string('a', 32);
            foreach (var name in new[] { "Documents", look })
            {
                Directory.CreateDirectory(Path.Combine(inside, name));
                File.WriteAllText(Path.Combine(inside, name, "keep.txt"), "mine");
            }
            File.WriteAllText(Path.Combine(inside, "note.txt"), "mine");
            // Marked, but the marker names another folder: a copy, not ours to delete.
            var copied = Path.Combine(inside, "session-" + new string('b', 32));
            Directory.CreateDirectory(copied);
            File.WriteAllText(Path.Combine(copied, "ridge-native-shell-session"), look);
            var sweep = store.SweepStale();
            Same(0, sweep.Removed);
            Same(4, sweep.Kept.Count(k => k == Keep.NotOurs));
            True(File.Exists(Path.Combine(inside, "Documents", "keep.txt")));
        }));

        if (!OperatingSystem.IsWindows()) yield return ("a link inside is refused", () => Scratch(root =>
        {
            var store = Store(root);
            var folder = Abandoned(store);
            var outside = Directory.CreateDirectory(Path.Combine(root, "outside")).FullName;
            File.WriteAllText(Path.Combine(outside, "keep.txt"), "mine");
            Directory.CreateSymbolicLink(Path.Combine(folder, "webview", "escape"), outside);
            Same(Keep.Linked, store.SweepStale().Kept.Single());
            True(File.Exists(Path.Combine(outside, "keep.txt")));
        }));

        yield return ("a redirected root is refused", () => Scratch(root =>
        {
            var real = Directory.CreateDirectory(Path.Combine(root, "real")).FullName;
            var link = Path.Combine(root, "link");
            Link(link, real);
            try
            {
                new SessionStore(Path.Combine(link, "root"), _ => true).Create();
                True(false, "created through a link");
            }
            catch (IOException) { }
            True(!Directory.EnumerateFileSystemEntries(real).Any());
            Directory.Delete(link);
        }));

        yield return ("someone else's folder is refused", () => Scratch(root =>
        {
            var folder = Abandoned(Store(root));
            var other = new SessionStore(Path.Combine(root, "root"), path => path != folder);
            Same(Keep.NotOurs, other.SweepStale().Kept.Single());
            True(Directory.Exists(folder));
        }));

        yield return ("a live browser lockfile is refused", () => Scratch(root =>
        {
            var store = Store(root);
            var folder = Abandoned(store);
            var lockfile = Path.Combine(folder, "webview", "lockfile");
            using (new FileStream(lockfile, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                Same(Keep.InUse, store.SweepStale().Kept.Single());
                True(File.Exists(Path.Combine(folder, "webview", "Cookies")), "nothing was deleted");
            }
            Same(1, store.SweepStale().Removed);
        }));

        yield return ("a live lockfile in a hidden folder is refused", () => Scratch(root =>
        {
            var store = Store(root);
            var folder = Abandoned(store);
            // A leading dot hides a folder on Linux, the attribute on Windows.
            var hidden = Directory.CreateDirectory(Path.Combine(folder, "webview", ".hidden")).FullName;
            if (OperatingSystem.IsWindows()) File.SetAttributes(hidden, FileAttributes.Directory | FileAttributes.Hidden);
            using (new FileStream(Path.Combine(hidden, "lockfile"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                Same(Keep.InUse, store.SweepStale().Kept.Single());
                True(File.Exists(Path.Combine(folder, "webview", "Cookies")), "nothing was deleted");
            }
            Same(1, store.SweepStale().Removed);
        }));

        yield return ("a link that appears after the first check is refused", () => Scratch(root =>
        {
            var folder = Abandoned(Store(root));
            var outside = Directory.CreateDirectory(Path.Combine(root, "outside")).FullName;
            File.WriteAllText(Path.Combine(outside, "keep.txt"), "mine");
            var link = Path.Combine(folder, "webview", "escape");
            // The owner is asked once before the lock and once under it. By the second time the first look
            // for links has found none, so only a second look can see this one.
            var asked = 0;
            var store = new SessionStore(Path.Combine(root, "root"), path =>
            {
                if (path == folder && ++asked == 2) Link(link, outside);
                return true;
            });
            Same(Keep.Linked, store.SweepStale().Kept.Single());
            Same(2, asked);
            True(File.Exists(Path.Combine(outside, "keep.txt")));
            True(File.Exists(Path.Combine(folder, "webview", "Cookies")), "nothing was deleted");
            Directory.Delete(link);
        }));

        if (OperatingSystem.IsWindows())
        {
            yield return ("a junction is refused", () => Scratch(root =>
            {
                var store = Store(root);
                var folder = Abandoned(store);
                var outside = Directory.CreateDirectory(Path.Combine(root, "outside")).FullName;
                File.WriteAllText(Path.Combine(outside, "keep.txt"), "mine");
                var junction = Path.Combine(folder, "webview", "escape");
                Link(junction, outside);
                Same(Keep.Linked, store.SweepStale().Kept.Single());
                True(File.Exists(Path.Combine(outside, "keep.txt")));
                Directory.Delete(junction);
            }));
        }
    }

    private static void Link(string link, string target)
    {
        if (!OperatingSystem.IsWindows()) { Directory.CreateSymbolicLink(link, target); return; }
        using var mklink = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target])
            { RedirectStandardOutput = true })!;
        mklink.WaitForExit();
        Same(0, mklink.ExitCode);
    }
}
