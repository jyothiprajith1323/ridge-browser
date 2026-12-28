using System.Text.Json.Nodes;

namespace Ridge.Experience.Tests;

internal static class Cases
{
    public static readonly IReadOnlyList<string> Expected =
    [
        "page text is cleaned", "a cut never splits a character", "a note keeps its lines", "a tab is described in words",
        "https names are accepted", "other addresses are refused", "http and file links are refused, not read as words",
        "numeric hosts are refused", "a numeric host with a final dot is refused", "look-alike names are refused",
        "words are not addresses", "private parts are cut for disk",

        "dropping a tab takes its neighbour's place", "stepping stays in its section", "tab order holds after every operation",
        "closing picks the next tab", "closed tabs are capped, home tabs are not kept", "reopen and duplicate",
        "cycling and numbers", "groups", "the active tab is not left in a collapsed group", "a tab moves between workspaces",
        "a full workspace takes no more tabs",

        "workspaces are created and edited", "workspace names are checked", "a long name is refused, not cut",
        "workspaces are reordered and deleted", "workspaces have a limit",

        "settings refuse what they do not know", "the settings list is consistent", "settings say only what is true for the host",
        "keys can be changed", "keys that cannot be used are refused", "changed keys are saved together or not at all",
        "a deleted workspace comes back", "undo keeps what it cannot bring back", "old tabs are offered, closed and put back",
        "tidying leaves what is in use", "the last use is saved only while tidying is on", "the tab layout is a setting",
        "sums are worked out", "what is not a sum is left alone", "a sum is copied, not opened",
        "every command has a handler", "no key is used twice", "a command says why not",

        "the page shows only when it is ready", "choosing a tab does not show the old one first", "the origin comes only from reports",
        "typed words stay out of the engine", "refused addresses stay out of the engine", "late reports are ignored",
        "a late refusal is not spoken", "a restored tab starts when it is first selected", "each way of opening a tab opens it once",
        "selecting a loaded tab opens nothing", "a sleeping tab is woken once",
        "closing the others opens only the kept tab", "a refusal while loading is spoken", "a repeated report is spoken once",
        "a new page drops the old title", "history follows the setting", "a page is one visit", "history takes the later title",
        "a full list does not say already saved", "a full workspace is announced", "escape leaves the top first",
        "a covered tab is left alone", "a closed tab comes back where it was", "focus mode keeps the page", "saving says what was cut",
        "a form is not lost to a key", "a question is about one thing until it is answered", "a message stays with its tab",
        "the workspace editor", "an engine with one view needs no more",

        "two places never overlap",
        "two tabs side by side",
        "a split view needs a reason to say no",
        "either side of a split view can close",
        "another tab can be opened from a split view",
        "a split view ends with its workspace",
        "one page of two can stop",
        "too narrow shows one page",
        "quick look is not a tab until it is kept",
        "quick look closes its view",
        "quick look opens only what it may",

        "the window can only take away",
        "a command to copy is only a command",
        "an earlier setup can still be stopped",
        "nothing is offered that is not connected",
        "profile names are checked",
        "a profile form waits for its answer",
        "what failed is not said as done", "a slow change waits and is not said as failed", "a lost answer is neither done nor refused",
        "a profile switch asks and waits", "a profile switch says what is lost", "the same tabs for a new engine", "the stop works while pages close", "waiting does not take an undo away", "one page can be narrower",
        "a tab says its group and its pair",
        "closing the others is announced",
        "a group name that cannot be used is explained",
        "zoom waits for the engine",
        "a key held in a page is one press", "a held key is one press wherever it is heard",
        "a title cannot name another site",
        "a page that is not there is named by its host",

        "the palette ranks titles", "the palette has a limit", "the palette shows refused addresses", "a refused row gives its reason once",
        "the palette follows the history setting", "the palette opens with the given text", "an empty palette offers what can be done",

        "the session round trips", "private values are not written", "a changed file is refused whole", "broken text is refused",
        "an empty entry in a list is refused", "a long path can be read back", "a reported address can be read back",
        "a long host can be read back", "a refused file is set aside",
    ];

    private static void True(bool value, string what = "condition")
    {
        if (!value) throw new InvalidOperationException($"not true: {what}");
    }

    private static void Same<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"expected {expected}, got {actual}");
    }

    private static void Throws<T>(Action body) where T : Exception
    {
        try { body(); }
        catch (T) { return; }
        throw new InvalidOperationException($"expected {typeof(T).Name}");
    }

    private static void Scratch(Action<string> body)
    {
        var folder = Directory.CreateTempSubdirectory("ridge-experience-test-").FullName;
        try { body(folder); }
        finally { Directory.Delete(folder, recursive: true); }
    }

    private static Tab Page(string name) => new() { Address = $"https://{name}.example/", Title = name };

    /// <summary>A workspace as if restored: its tabs have addresses and none has started.</summary>
    private static Workspace Space(string name, params string[] tabs)
    {
        var made = new Workspace(name, "home", "white");
        foreach (var tab in tabs) made.Tabs.Add(Page(tab));
        return made;
    }

    private static (ShellModel Shell, FakeEngine Engine) Shell(params Workspace[] spaces)
    {
        var engine = new FakeEngine();
        return (new ShellModel(new Session(spaces.Length > 0 ? spaces : null), engine, new SettingValues(), saves: true), engine);
    }

    /// <summary>Runs with a clock that stands still until it is set to a day.</summary>
    private static void At(Action<Action<int>> body)
    {
        var (real, start) = (Tab.Clock, new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));
        Tab.Clock = () => start;
        try { body(day => Tab.Clock = () => start.AddDays(day)); }
        finally { Tab.Clock = real; }
    }

    private static string Titles(Workspace w) => string.Join(" ", w.Tabs.Select(t => t.Title));

    private static void Ordered(Session session, string after)
    {
        foreach (var w in session.Workspaces)
        {
            var groups = w.Groups.Select(g => g.Id).ToList();
            var places = w.Tabs.Select(t => t.Pinned ? -1 : t.Group is { } g ? groups.IndexOf(g) : groups.Count).ToList();
            True(places.SequenceEqual(places.Order()), $"pinned, groups, rest after {after}");
            True(w.Tabs.All(t => t.Group is not { } g || (!t.Pinned && groups.Contains(g))), $"groups are real after {after}");
            True(w.Groups.All(g => g.Count > 0 && g.Count == w.Tabs.Count(t => t.Group == g.Id)), $"group counts after {after}");
            True(w.Tabs.Count > 0 && w.Tabs.Distinct().Count() == w.Tabs.Count, $"tabs are there once after {after}");
            True(w.Tabs.Contains(w.Active!) && w.Tabs.Single(t => t.Current) == w.Active, $"one current tab after {after}");
        }
        Same(session.Current, session.Workspaces.Single(w => w.Current));
    }

    public static IEnumerable<(string Name, Action Body)> All() => [.. Text(), .. Tabs(), .. Spaces(), .. Lists(), .. Chrome(), .. Two(), .. People(), .. Reviewed(), .. Search(), .. Files()];

    private static IEnumerable<(string Name, Action Body)> Text()
    {
        yield return ("page text is cleaned", () =>
        {
            Same("a b", TextRules.Clean("  a\r\n\t b \u0085"));
            Same("a b", TextRules.Clean("a\u0000\u001Bb"));
            Same("invoicefdp.exe", TextRules.Clean("invoice\u202Efdp.exe"));
            Same("ab", TextRules.Clean("a\u200B\u2066\u200F\uFEFF\u00ADb"));
            Same("", TextRules.Clean(null));
            Same("a.example", new Tab { Address = "https://a.example/", Title = "\u202E\u200B" }.Title);
        });

        yield return ("a cut never splits a character", () =>
        {
            Same("ab", TextRules.Clean("ab\U0001F600", 3));
            Same("ab\U0001F600", TextRules.Clean("ab\U0001F600", 4));
            Same("ab", TextRules.Clean("ab c", 3));
            True(!TextRules.Clean("a\uD83D").Any(char.IsSurrogate), "half a pair is not kept");
            Same(TextRules.MaxNote - 1, TextRules.Note(new string('a', TextRules.MaxNote - 1) + "\U0001F600").Length);
        });

        yield return ("a note keeps its lines", () => Same("a\nb\tc", TextRules.Note("a\r\nb\tc\u0007")));

        yield return ("a tab is described in words", () =>
        {
            var tab = new Tab { Address = "https://www.example.org/a?b#c", Title = "Hello", Pinned = true, Audible = true, Suspended = true };
            Same("Hello, www.example.org, pinned, playing sound, asleep", tab.Spoken);
            Same("E", tab.Monogram);
            Same("/a?b#c", tab.Path);
            tab.Muted = true;
            tab.State = PageState.Offline;
            Same("Hello, www.example.org, pinned, muted, asleep, not reachable", tab.Spoken);
            Same("New tab", new Tab().Spoken);
        });

        yield return ("https names are accepted", () =>
        {
            foreach (var (typed, address) in new[]
            {
                ("example.org", "https://example.org/"), ("HTTPS://Example.ORG/A", "https://example.org/A"),
                ("example.org:8443/x", "https://example.org:8443/x"), ("https://example.org:443/", "https://example.org/"),
                ("  example.org/?q=1#x ", "https://example.org/?q=1#x"), ("https://example.org/@name", "https://example.org/@name"),
            })
            {
                Same(new Entry(EntryKind.Address, address), Entry.Read(typed));
                Same(new Entry(EntryKind.Address, address), Entry.Read(address));
            }
        });

        yield return ("other addresses are refused", () =>
        {
            foreach (var typed in new[]
            {
                "javascript:alert(1)", "data:text/html,x", "about:blank", "mailto:a@b.example", "https:example.org",
                "view-source:https://example.org/", "https://user@example.org/", "https://user:pw@example.org/",
                "https://@example.org/", "user@example.org", "https://example.org\\@other.example/", "https://example.org:99999/",
                "https://", "https://example.org/a b", "https://example.org/\u0000", "example.org/" + new string('a', TextRules.MaxAddress),
            })
                True(Entry.Read(typed).Kind == EntryKind.Refused, typed.Length < 60 ? typed : "over-long");
        });

        yield return ("http and file links are refused, not read as words", () =>
        {
            foreach (var typed in new[] { "http://example.org/", "HTTP://example.org", "http://localhost:80/", "file:///c:/x.txt", "ftp://example.org/" })
                Same(new Entry(EntryKind.Refused, "Only https addresses can be opened."), Entry.Read(typed));
        });

        yield return ("numeric hosts are refused", () =>
        {
            foreach (var typed in new[] { "1.2.3.4", "https://127.0.0.1/", "https://127.0.0.1:8443/", "https://[::1]/", "https://2130706433/",
                         "https://0x7f000001/", "https://127.1/", "https://0177.0.0.1/" })
                True(Entry.Read(typed).Kind == EntryKind.Refused, typed);
        });

        yield return ("a numeric host with a final dot is refused", () =>
        {
            foreach (var typed in new[] { "https://127.0.0.1./", "https://127.1./", "127.0.0.1./" })
                True(Entry.Read(typed).Kind == EntryKind.Refused, typed);
        });

        yield return ("look-alike names are refused", () =>
        {
            foreach (var typed in new[] { "xn--80ak6aa92e.example", "https://a.XN--p1ai/", "https://ex\u0430mple.org/", "https://\uFF11\uFF12\uFF17.0.0.1/" })
                True(Entry.Read(typed).Kind == EntryKind.Refused, typed);
        });

        yield return ("words are not addresses", () =>
        {
            foreach (var typed in new[] { "hello", "two words", "what is 3.5", "localhost:8080", "see a.example" })
                Same(new Entry(EntryKind.Words, typed), Entry.Read(typed));
            foreach (var typed in new[] { "", "  ", null }) Same(EntryKind.Empty, Entry.Read(typed).Kind);
        });

        yield return ("private parts are cut for disk", () =>
        {
            Same("https://a.example:8443/b", Entry.ForDisk("https://name:pw@a.example:8443/b?token=1#part"));
            Same("", Entry.ForDisk("http://a.example/"));
            Same("", Entry.ForDisk(""));
        });
    }

    private static IEnumerable<(string Name, Action Body)> Tabs()
    {
        yield return ("dropping a tab takes its neighbour's place", () =>
        {
            var session = new Session([Space("One", "a", "b", "c")]);
            var w = session.Current;
            var (a, b, c) = (w.Tabs[0], w.Tabs[1], w.Tabs[2]);
            void Expect(string order) { Same(order, Titles(w)); Ordered(session, order); }
            session.Drop(a, c, after: true); Expect("b c a");
            session.Drop(a, b, after: false); Expect("a b c");
            session.SetPinned(c, true); Expect("c a b");
            session.Drop(b, c, after: false); Expect("b c a");
            True(b.Pinned, "dropped among the pinned");
            session.Drop(b, a, after: true); Expect("c a b");
            True(!b.Pinned, "dropped among the rest");
            session.Group(b, "Work"); Expect("c b a");
            session.Drop(a, b, after: false); Expect("c a b");
            Same(b.Group, a.Group);
            session.Drop(c, a, after: true); Expect("a c b");
            Same(b.Group, c.Group);
            session.Drop(a, a, after: true); Expect("a c b");
        });

        yield return ("stepping stays in its section", () =>
        {
            var session = new Session([Space("One", "a", "b", "c")]);
            var w = session.Current;
            var b = w.Tabs[1];
            session.SetPinned(w.Tabs[0], true);
            True(!session.Step(b, -1), "not among the pinned");
            True(session.Step(b, 1) && !session.Step(b, 1), "to the end and no further");
            Same("a c b", Titles(w));
            session.Group(b, "Work");
            True(!session.Step(b, 1), "not out of its group");
            Ordered(session, "stepping");
        });

        yield return ("tab order holds after every operation", () =>
        {
            var random = new Random(7);
            var session = new Session([Space("One", "a", "b", "c", "d"), Space("Two", "e", "f")]);
            for (var i = 0; i < 3000; i++)
            {
                var all = session.Workspaces.SelectMany(w => w.Tabs).ToList();
                var tab = all[random.Next(all.Count)];
                var other = all[random.Next(all.Count)];
                var what = random.Next(13);
                switch (what)
                {
                    case 0: if (all.Count < 30) session.NewTab($"https://n{i}.example/", null, random.Next(2) == 0); break;
                    case 1: session.Close(tab); break;
                    case 2: session.Select(tab); break;
                    case 3: session.SetPinned(tab, !tab.Pinned); break;
                    case 4: case 5: session.Drop(tab, other, random.Next(2) == 0); break;
                    case 6: session.Step(tab, random.Next(2) == 0 ? 1 : -1); break;
                    case 7: case 8: session.Group(tab, "Group " + random.Next(3)); break;
                    case 9: session.Ungroup(tab); break;
                    case 10: session.MoveTo(tab, session.Workspaces[random.Next(2)]); break;
                    case 11: if (all.Count < 30) session.Duplicate(tab); break;
                    default: session.Reopen(); session.Cycle(-1); break;
                }
                Ordered(session, $"step {i}, operation {what}");
            }
        });

        yield return ("closing picks the next tab", () =>
        {
            var session = new Session([Space("One", "a", "b", "c", "d")]);
            var w = session.Current;
            var gone = new List<string>();
            session.TabClosed += t => gone.Add(t.Title);
            session.Close(w.Tabs[3]);
            Same("a", session.Active.Title);
            session.Select(w.Tabs[1]);
            session.Close(session.Active);
            Same("c", session.Active.Title);
            session.Close(session.Active);
            Same("a", session.Active.Title);
            session.Close(session.Active);
            True(w.Tabs.Count == 1 && session.Active.IsHome, "the last one is replaced");
            Same("d b c a", string.Join(" ", gone));
            Same("a c b d", string.Join(" ", w.Closed.Select(t => t.Title)));
            Ordered(session, "closing");
        });

        yield return ("closed tabs are capped, home tabs are not kept", () =>
        {
            var session = new Session([Space("One")]);
            session.Close(session.Active);
            Same(0, session.Current.Closed.Count);
            for (var i = 0; i < Workspace.MaxClosed + 5; i++) session.Close(session.NewTab("https://a.example/", $"t{i}")!);
            Same(Workspace.MaxClosed, session.Current.Closed.Count);
            Same($"t{Workspace.MaxClosed + 4}", session.Current.Closed[0].Title);
        });

        yield return ("reopen and duplicate", () =>
        {
            var session = new Session([Space("One", "a", "b"), Space("Two", "c")]);
            var (one, two) = (session.Workspaces[0], session.Workspaces[1]);
            var a = one.Tabs[0];
            (a.State, a.Origin, a.CanGoBack) = (PageState.Ready, "https://a.example", true);
            session.Close(a);
            session.Switch(two);
            Same(null, session.Reopen(a));
            session.Switch(one);
            var back = session.Reopen()!;
            True(back.Title == "a" && back.Address == a.Address && back == session.Active, "the same page, selected");
            True(back.State == PageState.NotStarted && back.Origin == "" && !back.CanGoBack, "nothing said about the old view is kept");
            True(one.Closed.Count == 0 && session.Reopen() is null, "only once");

            session.SetPinned(back, true);
            var copy = session.Duplicate(back)!;
            True(copy != back && copy.Address == back.Address && !copy.Pinned && copy == session.Active, "a plain copy, selected");
            Ordered(session, "duplicate");
        });

        yield return ("cycling and numbers", () =>
        {
            var session = new Session([Space("One", "a", "b", "c")]);
            void Expect(string title) => Same(title, session.Active.Title);
            session.Cycle(-1); Expect("c");
            session.Cycle(1); Expect("a");
            session.SelectNumber(2); Expect("b");
            session.SelectNumber(8); Expect("b");
            session.SelectNumber(9); Expect("c");
            session.SelectNumber(0); Expect("c");
        });

        yield return ("groups", () =>
        {
            var session = new Session([Space("One", "a", "b", "c")]);
            var w = session.Current;
            var (a, c) = (w.Tabs[0], w.Tabs[2]);
            var group = session.Group(c, "Work")!;
            Same(group, session.Group(a, "  work "));
            Same(null, session.Group(a, "\u202E "));
            True(w.Groups.Count == 1 && group.Count == 2, "one group of two");
            session.SetPinned(a, true);
            True(a.Group is null && group.Count == 1, "a pinned tab leaves its group");
            group.Collapsed = true;
            session.Select(c);
            True(!group.Collapsed, "selecting a tab opens its group");
            session.Dissolve(group);
            True(w.Groups.Count == 0 && c.Group is null && w.Tabs.Count == 3, "the tabs stay");
            var work = session.Group(c, "Work")!;
            var play = session.Group(w.Tabs.First(t => !t.Pinned && t != c), "Play")!;
            True(!session.Rename(work, " ") && !session.Rename(work, "PLAY") && session.Rename(work, "WORK") && work.Name == "WORK");
            Same("Play, group of 1, expanded", play.Spoken);
            session.Dissolve(play);
            True(!session.Rename(play, "Gone"), "not one of ours");
            session.Ungroup(c);
            Same(0, w.Groups.Count);
            Ordered(session, "groups");
        });

        yield return ("the active tab is not left in a collapsed group", () =>
        {
            var session = new Session([Space("One", "a", "b", "c")]);
            var (a, b) = (session.Current.Tabs[0], session.Current.Tabs[1]);
            var first = session.Group(a, "First")!;
            var second = session.Group(b, "Second")!;
            second.Collapsed = true;
            session.Close(a);
            Same(b, session.Active);
            True(!second.Collapsed && !session.Current.Groups.Contains(first), "the group of the tab now active is open");
        });

        yield return ("a tab moves between workspaces", () =>
        {
            var session = new Session([Space("One", "a", "b"), Space("Two", "c")]);
            var (one, two) = (session.Workspaces[0], session.Workspaces[1]);
            var (a, b) = (one.Tabs[0], one.Tabs[1]);
            var closed = 0;
            session.TabClosed += _ => closed++;
            session.Group(a, "Work");
            True(!session.MoveTo(a, one) && session.MoveTo(a, two));
            True(session.Current == one && session.Active == b && two.Active!.Title == "c", "each workspace keeps an active tab");
            True(a.Group is null && !a.Current && two.Tabs.Contains(a) && one.Groups.Count == 0);
            True(session.MoveTo(b, two) && one.Tabs.Count == 1 && session.Active.IsHome, "the last one is replaced");
            Same(0, closed);
            Ordered(session, "moving");
        });

        yield return ("a full workspace takes no more tabs", () =>
        {
            var full = Space("Full", [.. Enumerable.Range(0, Session.MaxTabs).Select(i => $"t{i}")]);
            var session = new Session([full, Space("Two", "a")]);
            True(session.NewTab() is null && session.Duplicate(full.Tabs[0]) is null && !session.MoveTo(session.Workspaces[1].Tabs[0], full));
            Same(Session.MaxTabs, full.Tabs.Count);
        });
    }

    private static IEnumerable<(string Name, Action Body)> Spaces()
    {
        yield return ("workspaces are created and edited", () =>
        {
            var session = new Session([Space("One", "a")]);
            var made = session.Create("  My\u202E  work ", "code", "teal")!;
            True(made.Name == "My work" && session.Current == made && session.Active.IsHome);
            True(session.Edit(made, "MY WORK", "book", "blue"), "its own name is not taken");
            True(made.Name == "MY WORK" && made.Icon == "book" && made.Colour == "blue");
            True(!session.Edit(made, "one", "book", "blue") && !session.Edit(made, "New", "skull", "blue") && !session.Edit(made, "New", "book", "red"));
            Same("MY WORK", made.Name);
            True(!session.Edit(Space("Other"), "New", "book", "blue"), "not one of ours");
        });

        yield return ("workspace names are checked", () =>
        {
            var session = new Session([Space("One")]);
            foreach (var name in new[] { null, "", " \u200B", "one", " ONE ", new string('a', TextRules.MaxName + 1) })
                True(session.NameProblem(name) is not null, name ?? "null");
            Same(null, session.NameProblem(new string('a', TextRules.MaxName)));
            Same(null, session.NameProblem("one", session.Current));
        });

        yield return ("a long name is refused, not cut", () =>
        {
            var session = new Session([Space("One")]);
            foreach (var extra in new[] { " b", "\U0001F600" })
                True(session.NameProblem(new string('a', TextRules.MaxName) + extra) is not null, $"{TextRules.MaxName} and '{extra}'");
        });

        yield return ("workspaces are reordered and deleted", () =>
        {
            var session = new Session([Space("One", "a"), Space("Two", "b", "c"), Space("Three", "d")]);
            var (one, two, three) = (session.Workspaces[0], session.Workspaces[1], session.Workspaces[2]);
            True(session.MoveWorkspace(three, 0) && !session.MoveWorkspace(three, 0) && !session.MoveWorkspace(three, 3) && !session.MoveWorkspace(three, -1));
            Same("Three One Two", string.Join(" ", session.Workspaces.Select(w => w.Name)));
            Same(one, session.Current);
            var gone = new List<string>();
            session.TabClosed += t => gone.Add(t.Title);
            session.Switch(two);
            True(session.Delete(two) && session.Current == one, "the neighbour is next");
            Same("b c", string.Join(" ", gone));
            True(session.Delete(three) && session.Current == one);
            True(!session.Delete(one) && !session.Delete(two), "the last one stays");
            Ordered(session, "deleting");
        });

        yield return ("workspaces have a limit", () =>
        {
            var session = new Session();
            for (var i = session.Workspaces.Count; i < Session.MaxWorkspaces; i++) True(session.Create($"W{i}", "home", "white") is not null);
            Same(null, session.Create("One more", "home", "white"));
            Same(Session.MaxWorkspaces, session.Workspaces.Count);
        });
    }

    private static IEnumerable<(string Name, Action Body)> Lists()
    {
        yield return ("settings refuse what they do not know", () =>
        {
            var values = new SettingValues();
            var changed = new List<string>();
            values.Changed += changed.Add;
            values["appearance.density"] = "compact";
            values["appearance.density"] = "compact";
            Same("appearance.density", changed.Single());
            Throws<ArgumentException>(() => values["appearance.density"] = "tiny");
            Throws<ArgumentException>(() => values["appearance.clock"] = "yes");
            Throws<ArgumentException>(() => values["nothing.here"] = "on");
            Throws<KeyNotFoundException>(() => _ = values["nothing.here"]);
            foreach (var setting in SettingsSchema.All.Where(s => s.Standing != Standing.Works))
                foreach (var value in new[] { "on", "off", "" }) Throws<ArgumentException>(() => values[setting.Key] = value);
            Same(1, values.Chosen.Count);
        });

        yield return ("the settings list is consistent", () =>
        {
            Same(SettingsSchema.All.Count, SettingsSchema.All.DistinctBy(s => s.Key).Count());
            foreach (var setting in SettingsSchema.All)
            {
                True(SettingsSchema.Sections.Any(s => s.Id == setting.Section), setting.Key);
                if (setting.Kind is SettingKind.Toggle or SettingKind.Choice) True(SettingValues.Valid(setting.Key, setting.Default), setting.Key);
                if (setting.Kind == SettingKind.Action) True(Commands.All.Any(c => c.Id == setting.Target), setting.Key);
            }
            True(SettingsSchema.Search("wallpaper").Single().Key == "appearance.background" && !SettingsSchema.Search(" ").Any());
        });

        yield return ("settings say only what is true for the host", () =>
        {
            var engine = new FakeEngine();
            var forgets = new ShellModel(new Session([Space("One", "a")]), engine, new SettingValues());
            var keeps = new ShellModel(new Session(), engine, new SettingValues(), saves: true);
            static Setting Of(ShellModel shell, string key) => shell.SettingList.Single(s => s.Key == key);
            True(!forgets.Saves, "a host that says nothing promises nothing");
            Same("profiles.guest", string.Join(",", SettingsSchema.All.Select(s => s.Key).Except(forgets.SettingList.Select(s => s.Key))));
            foreach (var key in new[] { "startup.open", "startup.sidebar", "tabs.tidy" })
                True(Of(keeps, key).Standing == Standing.Works && Of(forgets, key).Standing != Standing.Works, key);
            foreach (var key in new[] { "privacy.disk", "privacy.plain" }) True(Of(forgets, key).Target == "None" && Of(keeps, key).Target != "None", key);
            True(!forgets.SettingList.Any(s => s.Description.Contains("is saved") || s.Description.Contains("are stored")), "nothing is said to be kept");
            // The drafts of an assistant are another program's file, so that text stays.
            True(SettingsSchema.Search("unencrypted", forgets.SettingList).All(s => s.Key == "ai.drafts") && SettingsSchema.Search("unencrypted", keeps.SettingList).Any(s => s.Key == "privacy.plain"));

            Same(Standing.NotBuilt, Of(keeps, "tabs.sleep").Standing);
            engine.SleepsAfter = TimeSpan.FromMinutes(15);
            True(Of(keeps, "tabs.sleep") is { Standing: Standing.Fixed, Target: "After 15 minutes" });

            forgets.Settings["tabs.tidy"] = "7";
            True(forgets.Offer == "" && forgets.WhyNot("tab.tidy") is not null, "nothing old to close");
            engine.Ready(forgets.Tab);
            True(forgets.Run("save.bookmark") && forgets.Status.Contains("forgets"), forgets.Status);
        });

        yield return ("keys can be changed", () =>
        {
            var keys = new KeyChoices();
            Same("tab.new", keys.Find("Ctrl+T"));
            Same<string?>(null, keys.Set("tab.new", "Ctrl+Shift+Y"));
            True(keys.Find("Ctrl+T") is null && keys.Find("Ctrl+Shift+Y") == "tab.new" && keys.Shown("tab.new") == "Ctrl+Shift+Y");
            // The freed key can go to another command, and then its first owner cannot have it back.
            Same<string?>(null, keys.Set("tab.group", "Ctrl+T"));
            True(keys.Set("tab.new", "Ctrl+T")!.Contains("Put tab in a new group") && keys["tab.new"] == "Ctrl+Shift+Y");
            Same<string?>(null, keys.Set("tab.close", ""));
            True(keys.Find("Ctrl+W") is null && keys.Tip("tab.close") == "Close tab");
            keys.Reset();
            True(keys.Chosen.Count == 0 && keys.Find("Ctrl+T") == "tab.new" && keys.Find("Ctrl+W") == "tab.close");
            keys.Set("tab.new", "Ctrl+Shift+Y");
            keys.Set("tab.new", "Ctrl+T");
            Same(0, keys.Chosen.Count);
        });

        yield return ("keys that cannot be used are refused", () =>
        {
            var keys = new KeyChoices();
            foreach (var bad in new[]
            {
                "T", "Shift+T", "Left", "Ctrl", "Ctrl+", "Ctrl+C", "Ctrl+D3", "F2", "F5", "F6", "Alt+F4", "Shift+Ctrl+T", "ctrl+T", "Ctrl+t", "Ctrl+Escape", "Ctrl+Return",
                "Ctrl+Alt+Q", "Ctrl+Alt+D2", "Ctrl+Alt+OemPlus", "Ctrl+Ctrl+T", "Win+T", "Ctrl+Shift+Left", "Alt+Tab", "Ctrl+W",
            }) True(keys.Problem("tab.new", bad) is not null && keys.Set("tab.new", bad) is not null && keys["tab.new"] == "Ctrl+T", bad);
            foreach (var good in new[] { "F9", "Shift+F9", "Alt+Q", "Ctrl+Alt+PageDown", "Ctrl+Alt+Left", "Ctrl+OemPeriod", "Ctrl+Shift+D0" })
                True(keys.Problem("tab.new", good) is null, good);
            // Ctrl+1 to Ctrl+9 are fixed, Ctrl+0 is not: it is a command's key, and free when that command gives it up.
            True(keys.Problem("tab.new", "Ctrl+D0")!.Contains("Show the page at 100%") && keys.Set("page.normal", "") is null && keys.Problem("tab.new", "Ctrl+D0") is null);
            Same("Ctrl+0", Commands.Shown("Ctrl+D0"));
            Same("Ctrl+D", Commands.Shown("Ctrl+D"));
        });

        yield return ("changed keys are saved together or not at all", () =>
        {
            var settings = new SettingValues();
            settings.Keys.Set("tab.new", "Ctrl+W");
            Same(0, settings.Keys.Chosen.Count);
            settings.Keys.Set("tab.close", "");
            settings.Keys.Set("tab.new", "Ctrl+W");
            var text = StateFile.Write(new Session(), settings);
            var read = StateFile.Read(text)!.Value.Settings.Keys;
            True(read["tab.new"] == "Ctrl+W" && read["tab.close"] == "" && read.Find("Ctrl+W") == "tab.new");
            True(!StateFile.Write(new Session(), new SettingValues()).Contains("\"Keys\""), "nothing written when nothing changed");
            foreach (var (from, to) in new[] { ("\"tab.close\": \"\"", "\"tab.close\": \"Ctrl+W\""), ("\"tab.close\"", "\"tab.unknown\""), ("\"Ctrl\\u002BW\"", "\"W\""), ("\"Ctrl\\u002BW\"", "null") })
            {
                True(text.Contains(from), from);
                True(StateFile.Read(text.Replace(from, to)) is null, to);
            }
        });

        yield return ("a deleted workspace comes back", () =>
        {
            var (shell, engine) = Shell(Space("One", "a"), Space("Two", "b", "c"), Space("Three", "d"));
            var session = shell.Session;
            var two = session.Workspaces[1];
            True(shell.WhyNot("workspace.undo") is not null, "nothing yet");
            shell.Switch(two);
            session.Group(two.Tabs[1], "Kept");
            two.Note = "note";
            session.Add(two.Shortcuts, "Short", "https://s.example/");
            session.Close(session.NewTab("https://gone.example/")!);
            engine.Report(two.Active!.Id, FakeEngine.About(two.Active, PageState.Ready));
            var old = two.Active.Id;
            shell.AskDelete(two);
            shell.ConfirmDelete();
            Same("workspace.undo", shell.Offer);
            Same("Undo", shell.OfferWord);
            True(session.Workspaces.Count == 2 && shell.Run("workspace.undo"), "undone");
            var back = session.Workspaces[1];
            True(back.Id == two.Id && back == session.Current && back.Name == "Two" && back.Note == "note" && back.Shortcuts.Count == 1 && back.Closed.Count == 1);
            True(back.Tabs.Count == 2 && back.Groups.Single().Name == "Kept", "tabs and group");
            // The engine closed its views, so an old report must not reach the new tabs.
            True(back.Tabs.All(t => t.Id != old) && back.Active!.State == PageState.Loading, "loads again");
            True(shell.WhyNot("workspace.undo") is not null && shell.Offer == "", "once");
            Ordered(session, "undo");
            // A name given away meanwhile.
            shell.AskDelete(back);
            shell.ConfirmDelete();
            session.Create("two", "home", "white");
            shell.Run("workspace.undo");
            Same("Two 2", session.Workspaces[1].Name);
        });

        yield return ("undo keeps what it cannot bring back", () =>
        {
            var (shell, _) = Shell(Space("One", "a"), Space("Two", "b"));
            shell.AskDelete(shell.Session.Workspaces[1]);
            shell.ConfirmDelete();
            for (var i = 0; shell.Session.Create($"More {i}", "home", "white") is not null; i++) { }
            True(shell.Run("workspace.undo") && shell.WhyNot("workspace.undo") is null, "full, so it waits");
            shell.Session.Delete(shell.Session.Workspaces[5]);
            shell.Run("workspace.undo");
            True(shell.Session.Workspaces.Any(w => w.Name == "Two") && shell.WhyNot("workspace.undo") is not null);
        });

        yield return ("old tabs are offered, closed and put back", () => At(clock =>
        {
            var (shell, engine) = Shell(Space("One", "a", "b", "c", "d"), Space("Two", "e", "f"));
            var one = shell.Session.Workspaces[0];
            shell.Session.Group(one.Tabs[1], "Old");
            var before = Titles(one);
            clock(8);
            shell.OfferTidy();
            True(shell.Offer == "" && shell.WhyNot("tab.tidy") is not null, "off at first");
            shell.Settings["tabs.tidy"] = "7";
            Same("tab.tidy", shell.Offer);
            True(shell.Status.StartsWith("4 tabs were"), shell.Status);
            Same("a", one.Active!.Title);
            shell.Run("tab.tidy");
            Same("a", Titles(one));
            Same("e", Titles(shell.Session.Workspaces[1]));
            True(one.Closed.Count == 3 && shell.WhyNot("tab.tidy") is not null, "reopenable");
            var calls = engine.Calls.Count(c => c.StartsWith("open"));
            shell.Run("workspace.undo");
            Same(before, Titles(one));
            Same("Old", one.Groups.Single().Name);
            True(one.Closed.Count == 0 && one.Active.Title == "a" && engine.Calls.Count(c => c.StartsWith("open")) == calls, "nothing opened");
            Ordered(shell.Session, "tidy and undo");
        }));

        yield return ("tidying leaves what is in use", () => At(clock =>
        {
            var (shell, _) = Shell(Space("One", "a", "b", "c"));
            var one = shell.Session.Current;
            shell.Settings["tabs.tidy"] = "7";
            shell.Session.SetPinned(one.Tabs[2], true);
            var b = one.Tabs.First(t => t.Title == "b");
            var a = one.Tabs.First(t => t.Title == "a");
            clock(6);
            shell.Pick(b);
            clock(8);
            // Left six days ago... then used until now.
            shell.Pick(a);
            True(shell.WhyNot("tab.tidy") is not null, "b was open until now, c is pinned, a is open");
            clock(16);
            shell.Run("tab.tidy");
            Same("c a", Titles(one));
        }));

        yield return ("the last use is saved only while tidying is on", () => At(clock =>
        {
            var session = new Session([Space("One", "a", "b")]);
            var settings = new SettingValues();
            clock(3);
            True(!StateFile.Write(session, settings).Contains("Used"), "off");
            settings["tabs.tidy"] = "7";
            var text = StateFile.Write(session, settings);
            var tabs = StateFile.Read(text)!.Value.Session.Current.Tabs;
            True(Tab.Clock() - tabs[1].Used == TimeSpan.FromDays(3), "b since then");
            // A date in the future would keep a tab for ever.
            clock(1);
            True(StateFile.Read(text)!.Value.Session.Current.Tabs.All(t => t.Used <= Tab.Clock()), "not later than now");
        }));

        yield return ("the tab layout is a setting", () =>
        {
            var (shell, _) = Shell(Space("One", "a"));
            var seen = 0;
            shell.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ShellModel.Across)) seen++; };
            True(!shell.Across && shell.WhyNot("view.sidebar") is null, "vertical first");
            shell.Collapsed = true;
            True(shell.Rail);
            shell.Run("view.tabs");
            True(shell.Across && !shell.Rail && seen == 1 && shell.WhyNot("view.sidebar") is not null, "above");
            Same("horizontal", StateFile.Read(StateFile.Write(shell.Session, shell.Settings))!.Value.Settings["tabs.layout"]);
            shell.Run("view.tabs");
            True(!shell.Across && shell.Rail, "back as it was");
        });

        yield return ("sums are worked out", () =>
        {
            foreach (var (typed, answer) in new[]
            {
                ("18*42", "756"), ("0.1 + 0.2", "0.3"), ("2+3*4", "14"), ("(2+3)*4", "20"), ("10/4", "2.5"), ("1/3", "0.3333333333"), ("-5+2", "-3"), ("2*-3", "-6"),
                ("8-3-2", "3"), ("16/4/2", "2"), ("6×7", "42"), ("9÷3=", "3"), ("1.5*2", "3"),
            }) Same(answer, Sum.Read(typed)?.Answer);
        });

        yield return ("what is not a sum is left alone", () =>
        {
            foreach (var typed in new[] { null, "", "42", "-42", "1.5", "2+", "*2", "(2+3", "2+3)", "1/0", "a+b", "1e5+1", "10.0.0.1/8", "a.example/1+1", "2**3", ".", "()", "79228162514264337593543950335*2", new string('(', 99) + "1", string.Concat(Enumerable.Repeat("1+", 60)) + "1" })
                True(Sum.Read(typed) is null, typed ?? "null");
        });

        yield return ("a sum is copied, not opened", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            var hit = Palette.Find("1.5*2", shell)[0];
            True(hit.Kind == HitKind.Sum && hit.Title == "= 3" && hit.Off is null);
            shell.Choose(hit);
            True(shell.Status.StartsWith("The clipboard"), "no window, no clipboard");
            string? copied = null;
            shell.Copier = text => { copied = text; return true; };
            shell.Choose(hit);
            True(copied == "3" && shell.Status == "Copied 3." && engine.Calls.Count == 0);
        });

        yield return ("every command has a handler", () =>
        {
            var (shell, _) = Shell();
            foreach (var command in Commands.All.Where(c => c.Missing is null)) True(shell.Handles(command.Id), command.Id);
        });

        yield return ("no key is used twice", () =>
        {
            static string Plain(string keys) => string.Join("+", keys.ToUpperInvariant().Split('+').Order(StringComparer.Ordinal));
            var used = Commands.All.Where(c => c.Keys.Length > 0).Select(c => c.Keys)
                .Concat(Enumerable.Range(1, 9).Select(i => $"Ctrl+{i}")).Concat(["Esc", "F6", "Shift+F10", "Delete"])
                .Concat(["Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Y", "Ctrl+Z"]); // editing text
            foreach (var same in used.GroupBy(Plain)) True(same.Count() == 1, string.Join(" and ", same));
            Same("Ctrl+Shift+Page Up", Commands.Shown(Commands.Get("tab.up").Keys));
            Same("Settings  (Ctrl+,)", new KeyChoices().Tip("view.settings"));
            foreach (var command in Commands.All.Where(c => c.Keys.Length > 0)) True(new KeyChoices().Problem(command.Id, command.Keys) is null, command.Id);
        });

        yield return ("a command says why not", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            foreach (var command in Commands.All.Where(c => shell.WhyNot(c.Id) is not null))
                True(!shell.Run(command.Id) && shell.Status == shell.WhyNot(command.Id) + ".", command.Id);
            Same(0, engine.Calls.Count);
            foreach (var id in new[] { "go.back", "go.reload", "tab.mute", "tab.reopen", "save.bookmark", "save.clearhistory", "workspace.delete" })
                True(shell.WhyNot(id) is not null, id);

            shell.Go("a.example");
            True(shell.WhyNot("go.stop") is null && shell.WhyNot("go.reload") is null);
            engine.Report(shell.Tab.Id, FakeEngine.About(shell.Tab, PageState.Ready) with { CanGoBack = true });
            True(shell.WhyNot("go.stop") is not null && shell.WhyNot("go.back") is null && shell.WhyNot("go.forward") is not null);
            True(shell.Run("go.back") && engine.Calls[^1] == "back");
            engine.Asleep(shell.Tab);
            Same("Already asleep", shell.WhyNot("tab.sleep"));
            engine.Abilities = Ability.Navigate;
            foreach (var id in new[] { "go.reload", "tab.mute", "tab.sleep", "go.stop" }) Same("The page engine cannot do this", shell.WhyNot(id));

            var alone = new ShellModel(new Session(), new NoEngine(), new SettingValues());
            True(!alone.Go("a.example") && alone.Tab.IsHome && alone.Alert, "no engine opens nothing");
        });
    }

    /// <summary>Two loaded tabs side by side, and a third one alone.</summary>
    private static (ShellModel Shell, FakeEngine Engine, Tab A, Tab B, Tab C) Pair()
    {
        var (shell, engine) = Shell(Space("One", "a", "b", "c"), Space("Two", "d"));
        engine.Abilities |= Ability.Split | Ability.Peek;
        var tabs = shell.Session.Current.Tabs;
        shell.Wake();
        engine.Ready(tabs[0]);
        shell.Beside(tabs[1]);
        engine.Ready(tabs[1]);
        return (shell, engine, tabs[0], tabs[1], tabs[2]);
    }

    /// <summary>Set up by an earlier Ridge: nothing can be read, and only the stop works.</summary>
    private sealed class OlderAssistants : IAssistants
    {
        public bool Stopped { get; private set; }
        public string? Unavailable => "Set up by an earlier Ridge. Upgrade it to see it here.";
        public bool CanStop => true;
        public bool Off => Stopped;
        public IReadOnlyList<AssistantRow> All => [];
        public IReadOnlyList<Activity> History => [];
        public event Action? Changed { add { } remove { } }
        public bool Watched { set { } }
        private Task<string?> No => Task.FromResult(Unavailable);
        public Task<string?> Stop() { Stopped = true; return Task.FromResult<string?>(null); }
        public Task<string?> SwitchOff(string name) => No;
        public Task<string?> Disconnect(string name, string profile) => No;
        public Task<string?> MakeReadOnly(string name, string profile) => No;
        public Task<string?> Deny(string name, string profile, string permission) => No;
        public Task<string?> ToolOff(string name, string profile, string tool) => No;
        public Task<string?> Lower(string name, string profile, string limit, int most) => No;
    }

    private sealed class FakeProfiles : IProfiles
    {
        public ProfileAbility Abilities { get; set; } = ProfileAbility.Create | ProfileAbility.Rename;
        public IReadOnlyList<ProfileRow> All { get; set; } = [new("1", "Home", false), new("2", "Work", false)];
        public string CurrentId => "1";
        public MoveProgress? Move => new(5, 9, 0, 0);
        public event Action? Changed { add { } remove { } }
        public List<string> Asked { get; } = [];
        public TaskCompletionSource<string?> Answer { get; set; } = new();
        public Task<string?> Create(string name) { Asked.Add($"create {name}"); return Answer.Task; }
        public Task<string?> Rename(string id, string name) { Asked.Add($"rename {id} {name}"); return Answer.Task; }
        public Task<string?> Switch(string id) { Asked.Add($"switch {id}"); return Answer.Task; }
        public Task<string?> Guest() { Asked.Add("guest"); return Answer.Task; }
    }

    private static IEnumerable<(string Name, Action Body)> People()
    {
        yield return ("the window can only take away", () =>
        {
            // Everything an assistant could gain by is a word here. A new call has to be thought about, so the list is exact.
            var calls = typeof(IAssistants).GetMethods().Where(m => !m.IsSpecialName).Select(m => m.Name).Order(StringComparer.Ordinal);
            Same("Deny Disconnect Lower MakeReadOnly Stop SwitchOff ToolOff", string.Join(" ", calls));
        });

        yield return ("a command to copy is only a command", () =>
        {
            const string path = @"C:\Users\A Person\Ridge\bin\ridge.exe";
            Same($"& '{path}' assistant allow claude-code personal mail", Widening.Allow(path, "claude-code", "personal", "mail"));
            Same($"& '{path}' assistant read-only a_b work.1 off", Widening.Write(path, "a_b", "work.1"));
            Same($"& '{path}' assistant tool a b draft.create on", Widening.Tool(path, "a", "b", "draft.create"));
            foreach (var bad in new[] { null, "", "ridge", "ridge.exe", @"\\server\ridge.exe", @"C:\it's\ridge.exe", "C:\\a\u2019; b\\ridge.exe", "C:\\a\u201Bb\\ridge.exe", "C:\\a\nb\\ridge.exe", "C:\\a\"b\\ridge.exe" })
                True(Widening.On(bad, "a") is null, bad ?? "null");
            foreach (var bad in new[] { "", " ", "a b", "a;b", "a|b", "a&b", "$(a)", "`a`", "a\nb", "a\"b", "a'b", "-all", "--yes", "é", "a>b", "%PATH%", new string('a', 65) })
                True(Widening.On(path, bad) is null && Widening.Allow(path, "a", bad, "mail") is null && Widening.Tool(path, "a", "b", bad) is null, bad);
        });

        yield return ("an earlier setup can still be stopped", () =>
        {
            var older = new OlderAssistants();
            var shell = new ShellModel(new Session(), new FakeEngine(), new SettingValues()) { Assistants = older };
            True(shell.WhyNot("assistant.stop") is null && shell.Run("assistant.stop") && older.Stopped);
            True(shell.SettingList.All(s => s.Key != "ai.manage"), "it is connected, only not readable");
        });

        yield return ("nothing is offered that is not connected", () =>
        {
            var (shell, _) = Shell();
            True(shell.Profiles.Abilities == ProfileAbility.None && shell.Profiles.All.Single().Name == "Fake" && shell.Profiles.Move is null);
            True(shell.Assistants.Unavailable is not null && shell.Assistants.All.Count == 0 && shell.WhyNot("assistant.stop") is not null);
            foreach (var key in new[] { "profiles.manage", "ai.manage" }) Same(Standing.NotBuilt, shell.SettingList.Single(s => s.Key == key).Standing);
            shell.NameProfile(null);
            Same(Overlay.None, shell.Overlay);
            True(shell.Profiles.Create("x").Result is not null && shell.Assistants.Stop().Result is not null, "a call says why it did nothing");
            var joined = new ShellModel(new Session(), new FakeEngine(), new SettingValues()) { Profiles = new FakeProfiles() };
            True(joined.SettingList.All(s => s.Key != "profiles.manage"), "the real list takes its place");
            Same(0, joined.Profiles.Move!.Left);
        });

        yield return ("profile names are checked", () =>
        {
            var profiles = new FakeProfiles();
            var shell = new ShellModel(new Session(), new FakeEngine(), new SettingValues()) { Profiles = profiles };
            shell.NameProfile(profiles.All[1]);
            Same<string?>(null, shell.ProfileNameProblem("work"));
            foreach (var bad in new[] { null, "", " \u200B ", "HOME", new string('a', 41) }) True(shell.ProfileNameProblem(bad) is not null, bad ?? "null");
            True(shell.SaveProfile("home").Result is not null && shell.Overlay == Overlay.ProfileName && profiles.Asked.Count == 0);
            profiles.Answer.SetResult(null);
            Same<string?>(null, shell.SaveProfile(" Office ").Result);
            True(profiles.Asked.Single() == "rename 2 Office" && shell.Overlay == Overlay.None);
        });

        yield return ("a profile form waits for its answer", () =>
        {
            var profiles = new FakeProfiles();
            var shell = new ShellModel(new Session(), new FakeEngine(), new SettingValues()) { Profiles = profiles };
            shell.NameProfile(null);
            True(shell.Asking && !shell.Run("tab.new"), "a key does not throw the name away");
            var saving = shell.SaveProfile("New");
            True(!saving.IsCompleted && shell.Overlay == Overlay.ProfileName);
            shell.Leave();
            shell.Edit(null);
            profiles.Answer.SetResult(null);
            saving.Wait();
            Same(Overlay.WorkspaceEditor, shell.Overlay);
            shell.Leave();
            profiles.Answer = new();
            shell.NameProfile(null);
            saving = shell.SaveProfile("Other");
            profiles.Answer.SetResult("There is no room.");
            Same("There is no room.", saving.Result);
            Same(Overlay.ProfileName, shell.Overlay);
            // An answer that is lost, and one that comes when a new form is open.
            profiles.Answer = new();
            saving = shell.SaveProfile("Other");
            profiles.Answer.SetException(new IOException("x"));
            True(saving.Result!.Contains("not known") && shell.Overlay == Overlay.ProfileName, saving.Result!);
            profiles.Answer = new();
            saving = shell.SaveProfile("Other");
            shell.Leave();
            shell.NameProfile(null);
            profiles.Answer.SetResult("There is no room.");
            True(saving.Result is null && shell.Overlay == Overlay.ProfileName && shell.Alert && shell.Status == "There is no room.");
        });

        yield return ("what failed is not said as done", () =>
        {
            var (shell, _) = Shell();
            shell.Do("a", () => Task.FromResult<string?>("No."), "Done.").Wait();
            True(shell.Status == "No." && shell.Alert);
            shell.Do("a", () => Task.FromResult<string?>(null), "Done.").Wait();
            True(shell.Status == "Done." && !shell.Alert);
        });

        yield return ("a profile switch asks and waits", () =>
        {
            var profiles = new FakeProfiles();
            var shell = new ShellModel(new Session(), new FakeEngine(), new SettingValues()) { Profiles = profiles };
            shell.AskSwitch(profiles.All[1]);
            Same(Overlay.None, shell.Overlay);
            profiles.Abilities |= ProfileAbility.Switch | ProfileAbility.Guest;
            shell.AskSwitch(profiles.All[0]);
            shell.AskSwitch(new("3", "Old", false, Damaged: true));
            Same(Overlay.None, shell.Overlay);
            shell.AskSwitch(profiles.All[1]);
            True(shell.Overlay == Overlay.SwitchProfile && shell.Asking && profiles.Asked.Count == 0, "only a question");
            True(shell.Leave() && shell.Overlay == Overlay.None);
            shell.ConfirmSwitch().Wait();
            Same(0, profiles.Asked.Count);
            shell.AskSwitch(profiles.All[1]);
            var going = shell.ConfirmSwitch();
            shell.ConfirmSwitch().Wait();
            True(profiles.Asked.Single() == "switch 2" && shell.Switching, "one answer asks once");
            True(shell.Leave() && shell.Overlay == Overlay.SwitchProfile && !shell.Run("tab.new"), "it cannot be left halfway");
            True(shell.WhyNot("tab.new")!.Contains("closing") && shell.WhyNot("assistant.stop") == "No assistant is listed here", "a true reason, and the stop is not held up");
            profiles.Answer.SetResult("It is open in another window.");
            going.Wait();
            True(!shell.Switching && shell.Overlay == Overlay.None && shell.Alert && shell.Status == "It is open in another window.");
            profiles.Answer = new();
            shell.AskSwitch(null);
            going = shell.ConfirmSwitch();
            profiles.Answer.SetException(new IOException("x"));
            going.Wait();
            True(profiles.Asked[^1] == "guest" && !shell.Switching && shell.Alert && shell.Overlay == Overlay.None, shell.Status);
        });

        yield return ("a profile switch says what is lost", () =>
        {
            ShellModel With(bool saves, bool temporary) => new(new Session([Space("One", "a", "b")]), new FakeEngine(), new SettingValues(), saves)
                { Profiles = new FakeProfiles { All = [new("1", "Home", temporary), new("2", "Work", false)] } };
            True(With(false, false).SwitchCost.StartsWith("2 open tabs close.") && With(false, false).SwitchCost.Contains("lost"));
            True(With(true, false).SwitchCost.Contains("Home come back") && !With(true, false).SwitchCost.Contains("lost"));
            var odd = new ShellModel(new Session(), new FakeEngine(), new SettingValues(), true) { Profiles = new FakeProfiles { All = [] } };
            True(odd.SwitchCost.Length > 0, "a list without the current profile");
            True(With(true, true).SwitchCost.Contains("removed") && !With(true, true).SwitchCost.Contains("come back"), "a temporary session is never kept");
        });

        yield return ("the same tabs for a new engine", () =>
        {
            var (shell, engine) = Shell(Space("One", "a", "b"), Space("Two", "c"));
            shell.Wake();
            engine.Ready(shell.Tab);
            shell.Session.Group(shell.Session.Current.Tabs[1], "Later");
            shell.Session.Current.Note = "Keep";
            shell.Session.Add(shell.Session.Bookmarks, "A", "https://a.example/");
            var next = shell.Session.Again();
            string Told(Session s) => string.Join("|", s.Workspaces.Select(w => $"{w.Id} {w.Name} {w.Note} {string.Join(",", w.Tabs.Select(t => t.Address))} {w.Groups.Count} {w.Tabs.IndexOf(w.Active!)}"));
            Same(Told(shell.Session), Told(next));
            True(next.Current.Id == shell.Session.Current.Id && next.Bookmarks.Count == 1);
            True(next.Workspaces.SelectMany(w => w.Tabs).All(t => t.State == PageState.NotStarted && t.Origin.Length == 0), "nothing the old engine said stays");
        });

        yield return ("one page can be narrower", () =>
        {
            Same(new Box(205, 0, 390, 600), PaneLayout.One(800, 600, 390).First);
            Same(new Box(0, 0, 800, 600), PaneLayout.One(800, 600, 1280).First);
            var (shell, engine, _, _, c) = Pair();
            True(shell.WhyNot("dev.phone") == "Show only one page first" && shell.PageWidth == 0);
            shell.Pick(c);
            engine.Ready(c);
            var calls = engine.Calls.Count;
            True(shell.Run("dev.phone") && shell.PageWidth == 390 && shell.ShowsWidthBar);
            Same(calls, engine.Calls.Count);
            shell.Run("view.settings");
            True(!shell.ShowsWidthBar && shell.WhyNot("dev.full") is not null);
            shell.Page();
            True(shell.ShowsWidthBar && shell.Run("dev.bar") && shell.PageWidth == 0 && !shell.ShowsWidthBar, "closing the bar gives the page its room back");
            shell.NewTab();
            Same("Open a page first", shell.WhyNot("dev.phone"));
        });

        yield return ("a slow change waits and is not said as failed", () =>
        {
            var (shell, _) = Shell();
            shell.Patience = TimeSpan.Zero;
            var (asked, drawn) = (0, 0);
            shell.WaitingChanged += () => drawn++;
            var answer = new TaskCompletionSource<string?>();
            Task<string?> Run() { asked++; return answer.Task; }
            var first = shell.Do("a", Run, "Done.");
            True(shell.Waiting("a") && !shell.Waiting("b") && !shell.Alert && drawn == 1 && shell.Status.StartsWith("Still working"), shell.Status);
            shell.Do("a", Run, "Done.").Wait();
            True(asked == 1 && shell.Waiting("a") && !shell.Alert, "a second press asks for nothing");
            shell.Do("b", () => Task.FromResult<string?>(null), "Other.").Wait();
            True(shell.Status == "Other." && shell.Waiting("a"), "another change does not wait for it");
            answer.SetResult(null);
            first.Wait();
            True(!shell.Waiting("a") && shell.Status == "Done." && !shell.Alert && drawn == 3);
        });

        yield return ("the stop works while pages close", () =>
        {
            var (profiles, older) = (new FakeProfiles { Abilities = ProfileAbility.Switch }, new OlderAssistants());
            var shell = new ShellModel(new Session(), new FakeEngine(), new SettingValues()) { Profiles = profiles, Assistants = older };
            shell.AskSwitch(profiles.All[1]);
            var going = shell.ConfirmSwitch();
            True(shell.Run("assistant.stop") && older.Stopped && shell.Overlay == Overlay.SwitchProfile && shell.Switching);
            profiles.Answer.SetResult(null);
            going.Wait();
            Same(Overlay.None, shell.Overlay);
        });

        yield return ("waiting does not take an undo away", () =>
        {
            var (shell, _) = Shell(Space("One", "a"), Space("Two", "b"));
            shell.Patience = TimeSpan.Zero;
            shell.AskDelete(shell.Session.Workspaces[1]);
            shell.ConfirmDelete();
            var answer = new TaskCompletionSource<string?>();
            var asked = shell.Do("a", () => answer.Task, "Done.");
            True(shell.Offer == "workspace.undo" && shell.Waiting("a"));
            answer.SetResult(null);
            asked.Wait();
            Same("Done.", shell.Status);
        });

        yield return ("a lost answer is neither done nor refused", () =>
        {
            var (shell, _) = Shell();
            foreach (var run in new Func<Task<string?>>[] { () => throw new IOException("x"), () => Task.FromException<string?>(new IOException("x")), () => Task.FromCanceled<string?>(new(true)) })
            {
                shell.Do("a", run, "Done.").Wait();
                True(shell.Alert && shell.Status.Contains("not known") && !shell.Waiting("a"), shell.Status);
            }
        });
    }

    private static IEnumerable<(string Name, Action Body)> Reviewed()
    {
        yield return ("a tab says its group and its pair", () =>
        {
            var (shell, _, one, two, _) = Pair();
            var group = shell.Session.Group(one, "Review")!;
            True(one.Spoken.Contains("in Review") && !two.Spoken.Contains("in Review"), one.Spoken);
            shell.Rename(group, "Later");
            True(one.Spoken.Contains("in Later"), one.Spoken);
            shell.Session.Ungroup(one);
            True(!one.Spoken.Contains("in Later"), one.Spoken);
            shell.Session.Select(one);
            shell.Beside(two);
            True(one.Paired && two.Paired && two.Spoken.Contains("one of two pages shown"), two.Spoken);
            shell.Run("split.swap");
            True(one.Paired && two.Paired);
            shell.Run("split.end");
            True(!one.Paired && !two.Paired);
        });

        yield return ("closing the others is announced", () =>
        {
            var (shell, _) = Shell();
            while (shell.Session.Current.Tabs.Count < 4) shell.Session.NewTab("https://more.example/");
            List<string> said = [];
            shell.Announced += said.Add;
            shell.CloseOthers(shell.Tab);
            True(shell.Session.Current.Tabs.Count(t => !t.Pinned) == 1 && said[^1].StartsWith("Closed "), string.Join("|", said));
        });

        yield return ("a group name that cannot be used is explained", () =>
        {
            var (shell, _) = Shell();
            var group = shell.Session.Group(shell.Tab, "Play")!;
            shell.Rename(group, "  ");
            True(group.Name == "Play" && shell.Status.Contains("still Play"), shell.Status);
        });

        yield return ("a title cannot name another site", () =>
        {
            const string own = "docs.example";
            foreach (var bad in new[]
            {
                "https://bank.example/", "Sign in - https://bank.example", "HTTPS://BANK.EXAMPLE", "www.bank.example", "bank.example/login", "ht\u200Btps://bank.example",
                "\uFF48ttps://bank.example", "https://docs.example@bank.example/", "https://docs.example.bank.example/", "https://docs.example/ https://bank.example/", "https://",
            }) Same(own, TextRules.TitleFor(own, bad));
            foreach (var good in new[] { "Handbook", "README.md", "Node.js", "docs/README.md", "https://docs.example/guides", "www.docs.example", "Ratio 3:2 and 10/12", "" })
                Same(good, TextRules.TitleFor(own, good));
            var (shell, engine) = Shell();
            shell.Go("docs.example");
            engine.Ready(shell.Tab, "https://bank.example/");
            True(shell.Tab.Title == own && shell.Session.History[0].Title == own, shell.Tab.Title);
        });

        yield return ("a page that is not there is named by its host", () =>
        {
            var (shell, engine) = Shell();
            shell.Go("docs.example");
            foreach (var gone in new Action<Tab, string>[] { engine.Blocked, engine.Failed, engine.Offline })
            {
                engine.Ready(shell.Tab, "Your bank");
                Same("Your bank", shell.Tab.Title);
                gone(shell.Tab, "Gone.");
                Same("docs.example", shell.Tab.Title);
            }
            engine.Ready(shell.Tab, "Your bank");
            engine.Refuse = "Refused.";
            shell.Go("docs.example/again");
            Same("Your bank", shell.Tab.Title);
            engine.Report(shell.Tab.Id, FakeEngine.About(shell.Tab, PageState.Blocked, "") with { Address = "", Origin = "" });
            Same("docs.example", shell.Tab.Title);
        });

        yield return ("a key held in a page is one press", () =>
        {
            const int t = 63, w = 66, control = 2;
            var key = new HeldKey();
            True(!key.Again(t, control, 0), "nothing was pressed yet");
            key.Press(t, control, 0);
            // The longest first delay, then the repeats, for longer than the quiet time in all.
            for (var now = 1000L; now < 5000; now += 33) True(key.Again(t, control, now), $"still held at {now}");
            True(!key.Again(w, control, 5000) && !key.Again(t, 0, 5000), "another key, or without Ctrl, is not it");
            key.Release(w);
            True(key.Again(t, control, 5010), "another key let go");
            key.Release(t);
            True(!key.Again(t, control, 5020), "let go: a quick second press counts");
            key.Press(t, control, 6000);
            True(!key.Again(t, control, 6001 + HeldKey.Quiet), "the release was lost");
            key.Press(t, control, 9000);
            key.Forget();
            True(!key.Again(t, control, 9010), "the window went away");
            key.Press(t, control, 10000);
            key.Press(w, control, 10010);
            True(key.Again(w, control, 10020) && !key.Again(t, control, 10020), "only the last one");
        });

        yield return ("a held key is one press wherever it is heard", () =>
        {
            const int t = 63, control = 2;
            var key = new HeldKey();
            key.Press(t, control, 0, isDown: true);
            // Making the tab kept the window busy for three seconds. The next unmarked press comes from outside the page.
            key.Look(true, 3000);
            True(key.Watched == t && key.Again(t, control, 3000), "still down, however long the window was busy");
            True(key.Again(t, control, 9000), "nobody looked meanwhile");
            // Up already, but presses from before are still arriving.
            key.Look(false, 9100);
            True(key.Again(t, control, 9200), "late, not new");
            key.Look(false, 9201 + HeldKey.Late);
            True(key.Watched is null && !key.Again(t, control, 9500), "no window heard the release, and the next press counts");
            key.Press(t, control, 9500, isDown: true);
            key.Release(t);
            True(!key.Again(t, control, 9510), "a quick second press counts");
            // It was up before the window came to it, so only the quiet time can tell.
            key.Press(t, control, 20000);
            key.Look(false, 20900);
            True(key.Again(t, control, 20950) && !key.Again(t, control, 20951 + HeldKey.Quiet));
            key.Press(t, control, 30000);
            key.Look(false, 30001 + HeldKey.Quiet);
            True(key.Watched is null, "nothing is watched for ever");
            // Two quick real presses, and no window heard the release between them.
            key.Press(t, control, 40000, isDown: true);
            key.Look(false, 40100);
            True(!key.Again(t, control, 40200, isDown: true), "up, then down again");
            key.Press(t, control, 50000);
            True(!key.Again(t, control, 50200, isDown: true), "it was up when the window came to the first one");
        });

        yield return ("zoom waits for the engine", () =>
        {
            var (shell, engine) = Shell();
            foreach (var id in new[] { "page.larger", "page.smaller", "page.normal", "page.find" }) True(shell.WhyNot(id) is not null, id);
            Same("page.normal", new KeyChoices().Find("Ctrl+D0"));
            engine.Abilities |= Ability.Zoom;
            var page = shell.Session.NewTab("https://size.example/")!;
            engine.Ready(page);
            True(shell.Run("page.larger") && shell.Run("page.normal"));
            Same("zoom 1,zoom 0", string.Join(",", engine.Calls.Where(c => c.StartsWith("zoom"))));
        });
    }

    private static IEnumerable<(string Name, Action Body)> Two()
    {
        yield return ("two places never overlap", () =>
        {
            foreach (var scale in new[] { 1, 1.15, 1.3 })
                foreach (var width in new double[] { 0, 5, 200, 647, 648, 900, 1366, 2560 })
                    foreach (var share in new[] { 0, 0.25, 0.5, 0.61, 1, double.PositiveInfinity })
                        foreach (var heads in new[] { true, false })
                        {
                            var at = PaneLayout.Two(width, 500, share, scale, heads);
                            var all = new[] { at.FirstHead, at.First, at.Gutter, at.SecondHead, at.Second };
                            for (var i = 0; i < all.Length; i++)
                                for (var j = i + 1; j < all.Length; j++) True(!all[i].Overlaps(all[j]), $"{width} {share} {scale}: {i} and {j}");
                            True(all.All(b => b.Width >= 0 && b.Height >= 0 && b.Right <= Math.Max(width, at.Gutter.Width) + 0.001), $"inside at {width}");
                            if (PaneLayout.Fits(width, scale)) True(at.First.Width >= PaneLayout.Least * scale - 1 && at.Second.Width >= PaneLayout.Least * scale - 1, $"room at {width}");
                        }
            Same(new Box(0, 0, 800, 600), PaneLayout.One(800, 600).First);
        });

        yield return ("two tabs side by side", () =>
        {
            var (shell, engine, a, b, _) = Pair();
            True(shell.Split && shell.First == a && shell.Second == b && shell.Other == b && shell.Tab == a);
            Same<(Guid?, Guid?)>((a.Id, b.Id), engine.Pairs[^1]);
            Same("https://b.example", b.Origin);
            True(shell.Run("split.other") && shell.Tab == b && shell.First == a, "the sides stay");
            engine.Enter(a);
            Same(a, shell.Tab);
            engine.Enter(a);
            Same(a, shell.Tab);
            True(shell.Run("split.swap") && shell.First == b && shell.Second == a && shell.Tab == a);
            Same<(Guid?, Guid?)>((b.Id, a.Id), engine.Pairs[^1]);
            foreach (var id in new[] { "view.palette", "view.settings", "workspace.edit" })
            {
                shell.Run(id);
                Same<(Guid?, Guid?)>((null, null), engine.Pairs[^1]);
                shell.Leave();
                Same<(Guid?, Guid?)>((b.Id, a.Id), engine.Pairs[^1]);
            }
            shell.Share = 7;
            Same(PaneLayout.MaxShare, shell.Share);
            True(shell.Run("split.end") && !shell.Split && shell.Second is null && shell.Tab == a);
            Same<(Guid?, Guid?)>((a.Id, null), engine.Pairs[^1]);
            Same(0, engine.Closed.Count);
            Same(2, engine.Opened.Count);
        });

        yield return ("a split view needs a reason to say no", () =>
        {
            var (shell, engine) = Shell(Space("One", "a"));
            Same("The page engine cannot do this", shell.WhyNot("split.open"));
            shell.Beside(shell.Tab);
            True(!shell.Split);
            engine.Abilities |= Ability.Split;
            Same("Open another page in this workspace first", shell.WhyNot("split.open"));
            shell.NewTab();
            Same("Open a page first", shell.WhyNot("split.open"));
            shell.Pick(shell.Session.Current.Tabs[0]);
            shell.Session.NewTab("https://b.example/");
            shell.Fits = false;
            Same("The window is too narrow for two pages", shell.WhyNot("split.open"));
            shell.Fits = true;
            True(shell.Run("split.open") && shell.Split && shell.Overlay == Overlay.None, "the only other tab needs no choice");
            Same("Two pages are already open", shell.WhyNot("split.open"));
            shell.Run("split.end");
            shell.Session.NewTab("https://c.example/");
            shell.Run("split.open");
            Same(Overlay.Beside, shell.Overlay);
            shell.Choose(Palette.Find("a", shell, tabsOnly: true).First(h => h.Title == "a"));
            True(shell.Split && shell.Second!.Title == "a" && shell.Overlay == Overlay.None);
        });

        yield return ("either side of a split view can close", () =>
        {
            foreach (var first in new[] { true, false })
                foreach (var active in new[] { true, false })
                {
                    var (shell, engine, a, b, _) = Pair();
                    var (gone, stays) = first ? (a, b) : (b, a);
                    shell.Enter(active ? gone : stays);
                    shell.Dismiss(gone);
                    True(!shell.Split && shell.Tab == stays && shell.Second is null, $"{first} {active}");
                    Same<(Guid?, Guid?)>((stays.Id, null), engine.Pairs[^1]);
                    Same(gone.Id, engine.Closed.Single());
                    Same(2, engine.Opened.Count);
                }
        });

        yield return ("another tab can be opened from a split view", () =>
        {
            var (shell, engine, a, b, c) = Pair();
            shell.Pick(c);
            engine.Ready(c);
            True(!shell.Split && shell.Second is null);
            Same<(Guid?, Guid?)>((c.Id, null), engine.Pairs[^1]);
            engine.Asleep(a);
            shell.Pick(b);
            True(shell.Split && a.State == PageState.Loading, "the sleeping page beside it wakes too");
            Same<(Guid?, Guid?)>((null, b.Id), engine.Pairs[^1]);
            shell.Session.Close(c);
            True(shell.Split);
        });

        yield return ("a split view ends with its workspace", () =>
        {
            var (shell, engine, a, b, _) = Pair();
            var (one, two) = (shell.Session.Workspaces[0], shell.Session.Workspaces[1]);
            shell.Switch(two);
            True(!shell.Split);
            shell.Switch(one);
            True(shell.Split, "back with its workspace");
            shell.Session.MoveTo(b, two);
            True(!shell.Split && shell.Tab == a, "tabs of two workspaces are not a pair");
            shell.Beside(shell.Session.Current.Tabs[1]);
            shell.AskDelete(one);
            shell.ConfirmDelete();
            True(!shell.Split && shell.Second is null && engine.Pairs[^1].Second is null);
        });

        yield return ("one page of two can stop", () =>
        {
            var (shell, engine, a, b, _) = Pair();
            engine.Failed(b, "It stopped.");
            Same<(Guid?, Guid?)>((a.Id, null), engine.Pairs[^1]);
            True(shell.ShowsPageOf(a) && shell.ShowsStateOf(b) && !shell.ShowsStateOf(a));
            var opened = engine.Opened.Count;
            shell.Enter(b);
            shell.Enter(a);
            Same(opened, engine.Opened.Count);
            shell.Retry(b);
            Same(b.Id, engine.OpenedIn[^1]);
            Same("", b.Origin);
            shell.Sleep(a);
            engine.Asleep(a);
            True(shell.ShowsStateOf(a) && !shell.ShowsPageOf(a));
        });

        yield return ("too narrow shows one page", () =>
        {
            var (shell, engine, a, b, _) = Pair();
            shell.Run("split.other");
            shell.Fits = false;
            True(!shell.Split && shell.First == b && shell.Second is null && shell.Status.Contains("narrow"));
            Same<(Guid?, Guid?)>((b.Id, null), engine.Pairs[^1]);
            shell.Fits = true;
            Same<(Guid?, Guid?)>((a.Id, b.Id), engine.Pairs[^1]);
        });

        yield return ("quick look is not a tab until it is kept", () =>
        {
            var (shell, engine, a, _, _) = Pair();
            shell.Run("split.end");
            var (tabs, visits) = (shell.Session.Current.Tabs.Count, shell.Session.History.Count);
            engine.Peek(a.Id, "https://x.example/");
            var peek = shell.Peek!;
            True(shell.Second == peek && shell.Tab == a && !shell.Split && shell.Session.Find(peek.Id) is null);
            Same<(Guid?, Guid?)>((a.Id, null), engine.Pairs[^1]);
            engine.Ready(peek, "X");
            Same<(Guid?, Guid?)>((a.Id, peek.Id), engine.Pairs[^1]);
            Same("https://x.example", peek.Origin);
            Same(visits, shell.Session.History.Count);
            var opened = engine.Opened.Count;
            True(shell.Run("peek.keep") && shell.Tab == peek && shell.Peek is null && shell.Session.Current.Tabs.Count == tabs + 1);
            Same(opened, engine.Opened.Count);
            True(!engine.Closed.Contains(peek.Id) && shell.Session.History.Count == visits + 1);
            Same<(Guid?, Guid?)>((peek.Id, null), engine.Pairs[^1]);
        });

        yield return ("quick look closes its view", () =>
        {
            var ends = new (string Name, Action<ShellModel, FakeEngine> End)[]
            {
                ("escape", (s, _) => True(s.Leave())), ("command", (s, _) => s.Run("peek.end")), ("button", (s, _) => s.Dismiss(s.Peek!)),
                ("another tab", (s, _) => s.Session.Cycle(1)), ("a workspace", (s, _) => s.Switch(s.Session.Workspaces[1])), ("its page closed", (s, _) => s.Close(s.Tab)),
                ("narrow", (s, _) => s.Fits = false), ("beside", (s, _) => s.Beside(s.Partners[0])), ("another link", (s, e) => e.Peek(s.Peek!.Id, "https://y.example/")),
            };
            foreach (var (name, end) in ends)
            {
                var (shell, engine, a, _, _) = Pair();
                shell.Run("split.end");
                engine.Peek(a.Id, "https://x.example/");
                var peek = shell.Peek!;
                engine.Ready(peek);
                end(shell, engine);
                Same(1, engine.Closed.Count(id => id == peek.Id));
                True(shell.Peek != peek && engine.Pairs[^1].First != peek.Id && engine.Pairs[^1].Second != peek.Id, name);
                engine.Ready(peek);
                True(engine.Pairs[^1].Second != peek.Id, $"late after {name}");
            }
        });

        yield return ("quick look opens only what it may", () =>
        {
            var (shell, engine, a, b, _) = Pair();
            engine.Peek(a.Id, "https://x.example/");
            True(shell.Peek is null && shell.Status.Contains("beside two pages"));
            shell.Run("split.end");
            engine.Peek(b.Id, "https://x.example/");
            True(shell.Peek is null, "a page that is not on screen");
            shell.Run("view.settings");
            engine.Peek(a.Id, "https://x.example/");
            True(shell.Peek is null, "under settings");
            shell.Leave();
            engine.Refuse = "No.";
            engine.Peek(a.Id, "https://x.example/");
            True(shell.Peek is null && shell.Status == "No." && shell.Alert);
            engine.Refuse = null;
            engine.Abilities &= ~Ability.Peek;
            engine.Peek(a.Id, "https://x.example/");
            True(shell.Peek is null, "an engine that does not promise it");
        });
    }

    private static IEnumerable<(string Name, Action Body)> Chrome()
    {
        yield return ("the page shows only when it is ready", () =>
        {
            var (shell, engine) = Shell(Space("One"), Space("Two"));
            True(shell.ShowsHome && !shell.ShowsPage);
            shell.Go("a.example");
            var tab = shell.Tab;
            void Hidden(string when) => True(!shell.ShowsPage && engine.Shown.LastOrDefault() is null, when);
            void Visible() { True(shell.ShowsPage, "shows"); Same<Guid?>(tab.Id, engine.Shown[^1]); }
            Hidden("loading");
            engine.Ready(tab);
            Visible();
            foreach (var id in new[] { "view.palette", "tab.search", "workspace.new", "workspace.edit", "workspace.delete", "view.settings", "view.shortcuts",
                         "view.bookmarks", "view.reading", "view.history", "view.downloads", "view.closed" })
            {
                True(shell.Run(id), id);
                Hidden(id);
                True(shell.Leave(), id);
                Visible();
            }
            foreach (var state in Enum.GetValues<PageState>().Where(s => s != PageState.Ready))
            {
                engine.Report(tab.Id, FakeEngine.About(tab, state));
                Hidden(state.ToString());
                True(shell.ShowsState && !shell.ShowsHome, state.ToString());
                engine.Ready(tab);
                Visible();
            }
            engine.Asleep(tab);
            Hidden("asleep");
            True(shell.ShowsState);
            engine.Ready(tab);
            shell.Run("tab.new");
            Hidden("home");
            engine.Ready(tab, "In the background");
            Hidden("a report for another tab");
        });

        yield return ("an engine with one view needs no more", () =>
        {
            var fake = new FakeEngine();
            IEngine engine = fake;
            var (one, two) = (Guid.NewGuid(), Guid.NewGuid());
            engine.Show(one, two);
            Same<Guid?>(one, fake.Shown.Single());
            True(engine.SleepsAfter is null && !engine.Abilities.HasFlag(Ability.Split) && !engine.Abilities.HasFlag(Ability.Peek));
            engine.Focused += _ => { };
            engine.PeekWanted += (_, _) => { };
        });

        yield return ("choosing a tab does not show the old one first", () =>
        {
            var (shell, engine) = Shell(Space("One", "a", "b"));
            var (a, b) = (shell.Session.Current.Tabs[0], shell.Session.Current.Tabs[1]);
            engine.Ready(b);
            engine.Ready(a);
            shell.Run("tab.search");
            var before = engine.Shown.Count;
            shell.Pick(b);
            Same<Guid?>(b.Id, engine.Shown[^1]);
            True(!engine.Shown.Skip(before).Contains(a.Id), "the old page came back for a moment");
        });

        yield return ("the origin comes only from reports", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Go("a.example");
            Same("", shell.Tab.Origin);
            engine.Report(shell.Tab.Id, new(PageState.Ready, "https://real.example", "https://a.example/", "https://bank.example"));
            Same("https://real.example", shell.Tab.Origin);
            shell.Go("b.example");
            Same("", shell.Tab.Origin);
        });

        yield return ("typed words stay out of the engine", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            True(!shell.Go("my private words") && !shell.Go("secret") && !shell.Go(" "));
            True(Palette.Find("my private words", shell).Count == 0);
            True(engine.Calls.Count == 0 && engine.Asked.Count == 0, "nothing was asked");
            True(shell.Tab.IsHome && shell.Alert);
        });

        yield return ("refused addresses stay out of the engine", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            foreach (var typed in new[] { "http://a.example/", "javascript:alert(1)", "https://1.2.3.4/", "https://u:p@a.example/" })
                True(!shell.Go(typed) && shell.Alert, typed);
            Same(0, engine.Asked.Count);
            engine.Refuse = "Not today.";
            True(!shell.Go("a.example"));
            Same("Not today.", shell.Status);
            shell.OpenIn("https://a.example/");
            shell.Choose(Palette.Find("a.example", shell)[0]);
            True(engine.Opened.Count == 0 && shell.Tab.IsHome && shell.Session.Current.Tabs.Count == 1);
        });

        yield return ("late reports are ignored", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Go("a.example");
            var gone = shell.Tab;
            shell.Run("tab.close");
            Same(gone.Id, engine.Closed.Single());
            engine.Ready(gone, "Late");
            engine.Failed(gone, "It stopped.");
            True(shell.Tab.IsHome && shell.ShowsHome && shell.Status == "" && gone.Title != "Late");
            True(shell.Session.History.Count == 0 && engine.Shown.All(id => id is null));
        });

        yield return ("a late refusal is not spoken", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Go("a.example");
            var gone = shell.Tab;
            engine.SayRefused(gone.Id, "A pop-up was blocked.");
            Same("A pop-up was blocked.", shell.Status);
            shell.Say("");
            shell.Run("tab.close");
            engine.SayRefused(gone.Id, "A pop-up was blocked.");
            Same("", shell.Status);
        });

        yield return ("a restored tab starts when it is first selected", () =>
        {
            var (shell, engine) = Shell(Space("One", "a", "b", "c"), Space("Two", "d"));
            Same(0, engine.Opened.Count);
            shell.Wake();
            shell.Run("tab.next");
            shell.Run("tab.previous");
            Same("https://a.example/ https://b.example/", string.Join(" ", engine.Opened));
            shell.Session.SelectNumber(2);
            shell.Run("tab.close");
            Same("https://c.example/", engine.Opened[^1]);
            shell.Run("workspace.next");
            Same("https://d.example/", engine.Opened[^1]);
            Same(4, engine.Opened.Count);
        });

        yield return ("each way of opening a tab opens it once", () =>
        {
            var (shell, engine) = Shell(Space("One", "a", "b"), Space("Two", "c"), Space("Three", "h"));
            void Once(string how, string name, Action act)
            {
                var before = engine.Opened.Count;
                act();
                Same($"{how}: 1", $"{how}: {engine.Opened.Count - before}");
                True(engine.Opened[^1] == $"https://{name}.example/" && engine.OpenedIn[^1] == shell.Tab.Id, $"{how} opens the active tab");
            }
            Once("starting", "a", shell.Wake);
            Once("closing onto a restored tab", "b", () => shell.Run("tab.close"));
            Once("reopening", "a", () => shell.Run("tab.reopen"));
            Once("duplicating", "a", () => shell.Run("tab.duplicate"));
            Once("switching workspace", "c", () => shell.Switch(shell.Session.Workspaces[1]));
            Once("the address field", "d", () => shell.Go("d.example"));
            Once("a palette address beside a page", "e", () => shell.Choose(Palette.Find("e.example", shell)[0]));
            shell.Run("tab.new");
            Once("a palette address in a new tab", "f", () => shell.Choose(Palette.Find("f.example", shell)[0]));
            shell.Session.Add(shell.Session.Bookmarks, "Zeta", "https://g.example/");
            Once("a palette bookmark", "g", () => shell.Choose(Palette.Find("zeta", shell)[0]));
            Once("a restored tab in another workspace", "h", () => shell.Pick(shell.Session.Workspaces[2].Tabs[0]));
        });

        yield return ("selecting a loaded tab opens nothing", () =>
        {
            var (shell, engine) = Shell(Space("One", "a", "b"), Space("Two", "c"));
            var (one, two) = (shell.Session.Workspaces[0], shell.Session.Workspaces[1]);
            var (a, b, c) = (one.Tabs[0], one.Tabs[1], two.Tabs[0]);
            foreach (var tab in new[] { a, b, c }) shell.Pick(tab);
            Same(3, engine.Opened.Count);
            void Around(string when)
            {
                shell.Pick(a);
                shell.Pick(a);
                shell.Run("tab.next");
                shell.Run("tab.previous");
                shell.Session.SelectNumber(9);
                shell.Switch(two);
                shell.Run("workspace.next");
                shell.Choose(Palette.Find("", shell, tabsOnly: true).First(h => h.Target == c));
                Same(c, shell.Tab);
                Same($"{when}: 3", $"{when}: {engine.Opened.Count}");
            }
            Around("loading");
            foreach (var tab in new[] { a, b, c }) engine.Ready(tab);
            Around("ready");
            foreach (var tab in new[] { a, b, c }) engine.Failed(tab, "It stopped.");
            Around("stopped");
            shell.Pick(a);
            shell.Run("tab.close");
            Same(b, shell.Tab);
            Same(3, engine.Opened.Count);
        });

        yield return ("a sleeping tab is woken once", () =>
        {
            var (shell, engine) = Shell(Space("One", "a"), Space("Two"));
            shell.Wake();
            var tab = shell.Tab;
            engine.Ready(tab);
            engine.Asleep(tab);
            shell.Switch(shell.Session.Workspaces[1]);
            shell.Pick(tab);
            Same(2, engine.Opened.Count);
        });

        yield return ("closing the others opens only the kept tab", () =>
        {
            var (shell, engine) = Shell(Space("One", "a", "b", "c", "d"));
            var kept = shell.Session.Current.Tabs[3];
            shell.Session.SetPinned(shell.Session.Current.Tabs[1], true);
            shell.Session.CloseOthers(kept);
            Same("b d", Titles(shell.Session.Current));
            Same(kept, shell.Tab);
            Same("https://d.example/", string.Join(" ", engine.Opened));
        });

        yield return ("a refusal while loading is spoken", () =>
        {
            var (shell, engine) = Shell(Space("One", "a"));
            var said = new List<string>();
            shell.Announced += said.Add;
            engine.Refuse = "Not today.";
            shell.Wake();
            True(shell.Tab.State == PageState.Blocked && shell.Tab.Notice == "Not today." && engine.Opened.Count == 0);
            True(said.Contains("Not today."), "a screen reader hears why");
        });

        yield return ("a repeated report is spoken once", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            var said = new List<string>();
            shell.Announced += said.Add;
            shell.Go("a.example");
            engine.Offline(shell.Tab, "It could not be reached.");
            engine.Offline(shell.Tab, "It could not be reached.");
            Same("It could not be reached.", string.Join(" ", said));
            engine.Blocked(shell.Tab, "It was blocked.");
            Same(2, said.Count);
        });

        yield return ("a new page drops the old title", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Go("a.example");
            engine.Ready(shell.Tab, "Your bank");
            engine.Report(shell.Tab.Id, new(PageState.Loading, "", "https://b.example/", ""));
            Same("b.example", shell.Tab.Title);
        });

        yield return ("history follows the setting", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Settings["privacy.history"] = "off";
            shell.Go("a.example");
            engine.Ready(shell.Tab);
            Same(0, shell.Session.History.Count);
            shell.Settings["privacy.history"] = "on";
            shell.Go("b.example");
            engine.Failed(shell.Tab, "It stopped.");
            Same(0, shell.Session.History.Count);
            engine.Ready(shell.Tab);
            Same("https://b.example/", shell.Session.History.Single().Address);
        });

        yield return ("a page is one visit", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Go("a.example");
            var first = shell.Tab;
            engine.Ready(first);
            shell.Run("tab.new");
            shell.Go("b.example");
            engine.Ready(shell.Tab);
            engine.Report(first.Id, FakeEngine.About(first, PageState.Ready) with { Audible = true });
            Same(2, shell.Session.History.Count);
        });

        yield return ("history takes the later title", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Go("a.example");
            engine.Ready(shell.Tab, "");
            engine.Ready(shell.Tab, "The real title");
            Same("The real title", shell.Session.History.Single().Title);
        });

        yield return ("a full list does not say already saved", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Go("a.example");
            engine.Ready(shell.Tab);
            True(shell.Run("save.bookmark") && shell.Status == "Bookmarked: Page.");
            shell.Run("save.bookmark");
            Same("Already bookmarked.", shell.Status);
            for (var i = 0; i < Session.MaxLinks; i++) shell.Session.Reading.Add(new Link("x", $"https://l{i}.example/"));
            shell.Run("save.reading");
            Same(Session.MaxLinks, shell.Session.Reading.Count);
            True(shell.Status.Length > 0 && !shell.Status.StartsWith("Already", StringComparison.Ordinal), shell.Status);
        });

        yield return ("a full workspace is announced", () =>
        {
            var full = Space("Full", [.. Enumerable.Range(0, Session.MaxTabs).Select(i => $"t{i}")]);
            full.Closed.Add(Page("closed"));
            var (shell, _) = Shell(full);
            foreach (var id in new[] { "tab.new", "tab.duplicate", "tab.reopen" })
            {
                shell.Say("");
                shell.Run(id);
                True(shell.Status.Length > 0, $"{id} says nothing");
            }
            shell.Say("");
            shell.OpenIn("https://a.example/");
            True(shell.Alert && full.Tabs.Count == Session.MaxTabs && full.Closed.Count == 1);
        });

        yield return ("escape leaves the top first", () =>
        {
            var (shell, _) = Shell(Space("One"));
            shell.Run("view.settings");
            shell.Run("view.palette");
            shell.Say("Something.");
            True(shell.Leave() && shell.Overlay == Overlay.None && shell.Surface == Surface.Settings);
            True(shell.Leave() && shell.Surface == Surface.Page && shell.Status == "Something.");
            True(shell.Leave() && shell.Status == "" && !shell.Leave());
        });

        yield return ("a covered tab is left alone", () =>
        {
            var (shell, engine) = Shell(Space("One", "a", "b"));
            shell.Wake();
            engine.Ready(shell.Tab);
            shell.Run("view.settings");
            var before = engine.Calls.Count;
            foreach (var id in new[] { "tab.pin", "tab.duplicate", "tab.others", "tab.group", "go.reload", "tab.sleep", "save.bookmark" })
                True(!shell.Run(id), $"{id} changed a tab that cannot be seen");
            True(shell.Run("tab.close") && shell.Surface == Surface.Page && shell.Session.Current.Tabs.Count == 2, "closing closes the settings");
            True(engine.Calls.Skip(before).All(c => c == "show") && !shell.Tab.Pinned);
            shell.Run("tab.close");
            Same(1, shell.Session.Current.Tabs.Count);
        });

        yield return ("a closed tab comes back where it was", () =>
        {
            var session = new Session([Space("One", "a", "b", "c", "d")]);
            var tabs = session.Current.Tabs.ToList();
            session.SetPinned(tabs[0], true);
            var group = session.Group(tabs[2], "Keep")!;
            session.Group(tabs[1], "Keep");
            session.Close(tabs[0]);
            True(session.Reopen()!.Pinned && session.Current.Tabs[0].Title == "a");
            session.Close(tabs[1]);
            Same<Guid?>(group.Id, session.Reopen()!.Group);
            session.Close(tabs[3]);
            session.Dissolve(group);
            True(!session.Reopen()!.Grouped);
            Ordered(session, "reopen");
        });

        yield return ("focus mode keeps the page", () =>
        {
            var (shell, engine) = Shell(Space("One", "a"));
            shell.Wake();
            engine.Ready(shell.Tab);
            shell.Run("view.focus");
            True(shell.Focus && shell.ShowsPage && shell.Session.Current.Tabs.Count == 1);
            True(shell.Leave() && shell.Focus && shell.Leave() && !shell.Focus && !shell.Leave(), "escape clears the message, then ends it");
        });

        yield return ("saving says what was cut", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Go("https://a.example/find?q=private");
            engine.Ready(shell.Tab);
            shell.Run("save.bookmark");
            True(shell.Status.Contains("without the part after ?", StringComparison.Ordinal), shell.Status);
            Same("https://a.example/find", shell.Session.Bookmarks.Single().Address);
        });

        yield return ("a form is not lost to a key", () =>
        {
            var (shell, _) = Shell(Space("One", "a"));
            shell.Run("workspace.new");
            foreach (var id in new[] { "tab.new", "view.palette", "view.sidebar", "tab.close" })
                True(!shell.Run(id) && shell.Overlay == Overlay.WorkspaceEditor, id);
            Same(1, shell.Session.Current.Tabs.Count);
            True(shell.Leave() && shell.Overlay == Overlay.None && shell.Run("tab.new"));
        });

        yield return ("a question is about one thing until it is answered", () =>
        {
            var (shell, _) = Shell(Space("One", "a", "b"), Space("Two", "c"), Space("Three", "d"));
            var session = shell.Session;
            var (one, two, three) = (session.Workspaces[0], session.Workspaces[1], session.Workspaces[2]);
            var tab = shell.Tab;
            shell.AskDelete(two);
            // Everything a covered screen or a screen reader could still reach.
            shell.AskDelete(three);
            shell.Edit(three);
            shell.Switch(three);
            shell.Pick(one.Tabs[1]);
            shell.Close(one.Tabs[1]);
            shell.NewTab();
            shell.Copy(tab);
            shell.OpenIn("https://x.example/");
            shell.ShowSettings("tabs");
            True(!shell.Go("https://x.example/"), "an address");
            True(shell.Overlay == Overlay.DeleteWorkspace && shell.Editing == two && shell.Tab == tab && one.Tabs.Count == 2 && session.Current == one, "nothing changed");
            shell.ConfirmDelete();
            True(!session.Workspaces.Contains(two) && session.Workspaces.Contains(three), "the one that was asked about");
            shell.Pick(one.Tabs[1]);
            Same(one.Tabs[1], shell.Tab);
        });

        yield return ("a message stays with its tab", () =>
        {
            var (shell, engine) = Shell(Space("One", "a", "b"));
            var said = new List<string>();
            shell.Announced += said.Add;
            shell.Wake();
            engine.Ready(shell.Tab);
            shell.Run("tab.up");
            True(shell.Status.Length > 0, "the edge of a section is explained");
            shell.Run("tab.next");
            Same("", shell.Status);
            shell.Run("tab.close");
            Same("Closed b. Page is open.", said[^1]);
        });

        yield return ("the workspace editor", () =>
        {
            var (shell, engine) = Shell(Space("One", "a"));
            shell.Run("workspace.new");
            True(shell.Editing is null && shell.SaveWorkspace("one", "code", "teal") is not null && shell.Overlay == Overlay.WorkspaceEditor, "it stays open");
            Same(null, shell.SaveWorkspace("Two", "code", "teal"));
            True(shell.Overlay == Overlay.None && shell.Session.Current.Name == "Two");
            var doomed = shell.Session.Current;
            shell.Run("workspace.delete");
            shell.Leave();
            shell.ConfirmDelete();
            Same(2, shell.Session.Workspaces.Count);
            shell.Run("workspace.delete");
            shell.ConfirmDelete();
            True(shell.Session.Workspaces.Single().Name == "One" && shell.Status == "Two was deleted.");
            Same(doomed.Tabs[0].Id, engine.Closed.Single());
            Same("https://a.example/", engine.Opened.Single());
        });
    }

    private static IEnumerable<(string Name, Action Body)> Search()
    {
        yield return ("the palette ranks titles", () =>
        {
            var one = Space("One", "a");
            foreach (var title in new[] { "my azeta", "the zeta", "zeta two", "zeta" }) one.Tabs.Add(new Tab { Address = "https://z.example/", Title = title });
            var two = Space("Two", "b");
            two.Tabs.Add(new Tab { Address = "https://z.example/", Title = "ZETA" });
            var (shell, _) = Shell(one, two);
            Same("zeta|ZETA|zeta two|the zeta|my azeta", string.Join("|", Palette.Find("zeta", shell).Select(h => h.Title)));
            Same("the zeta", Palette.Find("ZETA the", shell).Single().Title);
            True(Palette.Find("z", shell, tabsOnly: true).All(h => h.Kind == HitKind.Tab));
            Same(7, Palette.Find("", shell, tabsOnly: true).Count);
        });

        yield return ("the palette has a limit", () =>
        {
            var (shell, _) = Shell(Space("One"));
            for (var i = 0; i < 60; i++) shell.Session.Add(shell.Session.Reading, $"zeta z.example {i}", $"https://l{i}.example/");
            Same(Palette.Limit, Palette.Find("zeta", shell).Count);
            var hits = Palette.Find("z.example", shell);
            Same(HitKind.Open, hits[0].Kind);
            Same(Palette.Limit, hits.Count);
        });

        yield return ("the palette shows refused addresses", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            var hit = Palette.Find("https://1.2.3.4/", shell)[0];
            True(hit.Kind == HitKind.Open && hit.Off is not null, "refused by the address rules");
            shell.Choose(hit);
            True(shell.Alert && shell.Status == hit.Off && engine.Asked.Count == 0);
            engine.Refuse = "Not today.";
            Same("Not today.", Palette.Find("a.example", shell)[0].Off);
            engine.Refuse = null;
            shell.Choose(Palette.Find("a.example", shell)[0]);
            Same("https://a.example/", engine.Opened.Single());
        });

        yield return ("a refused row gives its reason once", () =>
        {
            var (shell, _) = Shell(Space("One"));
            var hit = Palette.Find("https://1.2.3.4/", shell)[0];
            Same(2, hit.Spoken.Split(hit.Off!).Length);
        });

        yield return ("the palette follows the history setting", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            shell.Go("a.example");
            engine.Ready(shell.Tab, "zeta");
            True(Palette.Find("zeta", shell).Any(h => h.Kind == HitKind.History));
            shell.Settings["search.history"] = "off";
            True(Palette.Find("zeta", shell).All(h => h.Kind != HitKind.History));
        });

        yield return ("the palette opens with the given text", () =>
        {
            var (shell, _) = Shell(Space("One"));
            var seeds = new List<string>();
            shell.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ShellModel.Overlay)) seeds.Add(shell.Seed); };
            shell.Search("words");
            shell.Leave();
            shell.Run("view.palette");
            Same("words||", string.Join("|", seeds));
        });

        yield return ("an empty palette offers what can be done", () =>
        {
            var (shell, _) = Shell(Space("One", "a", "b"), Space("Two", "c"));
            var hits = Palette.Find(" ", shell);
            Same("b", string.Join(" ", hits.Where(h => h.Kind == HitKind.Tab).Select(h => h.Title)));
            True(hits.All(h => h.Off is null) && hits.Any(h => h.Kind == HitKind.Command));
        });
    }

    private static Session Sample()
    {
        var session = new Session([Space("One", "a", "b", "c"), Space("Two", "d")]);
        var w = session.Current;
        session.SetPinned(w.Tabs[2], true);
        session.Group(w.Tabs[1], "Work")!.Collapsed = true;
        session.Select(w.Tabs[2]);
        w.Note = "line\nline";
        session.Add(w.Shortcuts, "Short", "https://s.example/");
        session.Add(session.Bookmarks, "Mark", "https://m.example/x");
        session.Add(session.Reading, "Read", "https://r.example/");
        session.Reading[0].Done = true;
        return session;
    }

    private static string Written()
    {
        var settings = new SettingValues();
        settings["appearance.density"] = "compact";
        return StateFile.Write(Sample(), settings);
    }

    private static string Edited(Action<JsonNode> change)
    {
        var node = JsonNode.Parse(Written())!;
        change(node);
        return node.ToJsonString();
    }

    private static IEnumerable<(string Name, Action Body)> Files()
    {
        yield return ("the session round trips", () =>
        {
            var text = Written();
            var (session, settings) = StateFile.Read(text)!.Value;
            Same(text, StateFile.Write(session, settings));
            Same("c a b", Titles(session.Current));
            Same("b", session.Active.Title);
            True(session.Current.Tabs[0].Pinned && session.Current.Groups.Single() is { Name: "Work", Collapsed: true, Count: 1 });
            True(session.Reading[0].Done && session.Current.Note == "line\nline" && settings["appearance.density"] == "compact");
            Ordered(session, "reading");
        });

        yield return ("private values are not written", () =>
        {
            var session = Sample();
            session.Active.Address = "https://a.example/page?token=hidden1#hidden2";
            session.Visit("hidden3", "https://hidden4.example/");
            session.Add(session.Bookmarks, "Kept", "https://k.example/p?hidden5");
            session.Close(session.NewTab("https://hidden6.example/")!);
            var text = StateFile.Write(session, new SettingValues());
            True(text.Contains("https://a.example/page\"") && text.Contains("https://k.example/p\"") && !text.Contains("hidden"), "only the trimmed address");
        });

        yield return ("a changed file is refused whole", () =>
        {
            True(StateFile.Read(Edited(_ => { })) is not null, "the unchanged text is read");
            static JsonNode Space(JsonNode n) => n["Workspaces"]![0]!;
            static JsonNode Tab(JsonNode n) => Space(n)["Tabs"]![0]!;
            foreach (var (what, change) in new (string, Action<JsonNode>)[]
            {
                ("unknown field", n => n["Extra"] = 1), ("unknown field in a tab", n => Tab(n)["Extra"] = 1),
                ("missing field", n => n.AsObject().Remove("Reading")), ("wrong version", n => n["Version"] = 2),
                ("null list", n => n["Bookmarks"] = null), ("null tabs", n => Space(n)["Tabs"] = null),
                ("no tabs", n => Space(n)["Tabs"] = new JsonArray()), ("no workspaces", n => n["Workspaces"] = new JsonArray()),
                ("bad icon", n => Space(n)["Icon"] = "skull"), ("bad colour", n => Space(n)["Colour"] = "red"),
                ("bad name", n => Space(n)["Name"] = " One"), ("same name", n => Space(n)["Name"] = "two"),
                ("same id", n => Space(n)["Id"] = n["Workspaces"]![1]!["Id"]!.GetValue<string>()),
                ("unknown group", n => Tab(n)["Group"] = Guid.NewGuid().ToString()), ("unknown current", n => n["Current"] = Guid.NewGuid().ToString()),
                ("http address", n => Tab(n)["Address"] = "http://a.example/"), ("address with a query", n => Tab(n)["Address"] = "https://a.example/?q"),
                ("numeric bookmark", n => n["Bookmarks"]![0]!["Address"] = "https://1.2.3.4/"), ("title with an override", n => Tab(n)["Title"] = "a\u202Eb"),
                ("active too high", n => Space(n)["Active"] = 3), ("active below zero", n => Space(n)["Active"] = -1),
                ("unknown setting", n => n["Settings"]!["nothing.here"] = "on"), ("setting not built", n => n["Settings"]!["tabs.sleep"] = "on"),
                ("null setting", n => n["Settings"]!["appearance.density"] = null),
            })
                True(StateFile.Read(Edited(change)) is null, what);
        });

        yield return ("broken text is refused", () =>
        {
            var text = Written();
            var twice = text.Replace("\"Version\": 1,", "\"Version\": 1, \"Version\": 1,");
            True(twice != text);
            foreach (var broken in new[] { twice, text[..(text.Length / 2)], text[..^1], text + "x", "", "null", "[]", "{}" })
                True(StateFile.Read(broken) is null, broken.Length < 9 ? broken : $"{broken.Length} characters");
        });

        yield return ("an empty entry in a list is refused", () =>
        {
            foreach (var (what, change) in new (string, Action<JsonNode>)[]
            {
                ("workspace", n => n["Workspaces"]!.AsArray().Insert(0, null)), ("tab", n => n["Workspaces"]![0]!["Tabs"]!.AsArray().Insert(0, null)),
                ("group", n => n["Workspaces"]![0]!["Groups"]!.AsArray().Insert(0, null)), ("bookmark", n => n["Bookmarks"]!.AsArray().Insert(0, null)),
            })
                True(StateFile.Read(Edited(change)) is null, what);
        });

        // Whatever is saved must be readable at the next start, or every tab, note and bookmark is set aside with it.
        yield return ("a long path can be read back", () =>
        {
            var (shell, _) = Shell(Space("One"));
            shell.Go("https://a.example/" + new string('\u00E9', 1000));
            True(StateFile.Read(StateFile.Write(shell.Session, shell.Settings)) is not null);
        });

        yield return ("a reported address can be read back", () =>
        {
            foreach (var address in new[] { "https://xn--80ak6aa92e.example/", "https://127.0.0.1:4443/index.html", "https://a.example/" + new string('a', TextRules.MaxAddress) })
            {
                var (shell, engine) = Shell(Space("One"));
                shell.Go("a.example");
                engine.Report(shell.Tab.Id, new(PageState.Ready, "https://a.example", address, "Page"));
                shell.Run("save.bookmark");
                True(StateFile.Read(StateFile.Write(shell.Session, shell.Settings)) is not null, address[..30]);
            }
        });

        yield return ("a long host can be read back", () =>
        {
            var (shell, engine) = Shell(Space("One"));
            True(shell.Go(string.Join(".", Enumerable.Repeat(new string('a', 60), 4))));
            engine.Ready(shell.Tab, "\u202E");
            True(StateFile.Read(StateFile.Write(shell.Session, shell.Settings)) is not null);
        });

        yield return ("a refused file is set aside", () => Scratch(folder =>
        {
            var path = Path.Combine(folder, "state", "session.json");
            True(StateFile.Load(path, out var refused) is null && !refused, "a first start");
            StateFile.Save(path, Written());
            True(StateFile.Load(path, out refused) is not null && !refused);
            foreach (var bad in new[] { "{", Written() + new string(' ', StateFile.MaxBytes) })
            {
                File.WriteAllText(path, bad);
                True(StateFile.Load(path, out refused) is null && refused);
                True(!File.Exists(path) && File.ReadAllText(path + ".refused") == bad, "kept as it was");
                StateFile.Save(path, Written());
                True(StateFile.Load(path, out refused) is not null && !refused);
                True(File.ReadAllText(path + ".refused") == bad, "still there after a save");
            }
        }));
    }
}
