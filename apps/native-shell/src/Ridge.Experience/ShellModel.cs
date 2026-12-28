using System.Collections.ObjectModel;

namespace Ridge.Experience;

public enum Surface { Page, Settings, Bookmarks, Reading, History, Downloads, Closed }
/// <summary>What is open on top of the page. The web view is hidden while there is one.</summary>
public enum Overlay { None, Palette, TabSearch, Beside, WorkspaceEditor, DeleteWorkspace, ProfileName, SwitchProfile }

/// <summary>Everything the chrome shows, and every command. The WPF side only draws this and calls <see cref="Run"/>.</summary>
public sealed partial class ShellModel : Observable
{
    private readonly Dictionary<string, Action> handlers;
    private Surface surface;
    private Overlay overlay;
    private bool collapsed, narrow, focus, alert;
    private string status = "", section = "appearance", settingsQuery = "";
    private Workspace? editing;
    private (Guid? First, Guid? Second) visible;
    private int held;
    private Tab last;
    private string offer = "";
    /// <summary>Brings back what was deleted or tidied last. False when it could not, and may be tried again.</summary>
    private Func<(bool Done, string Words)>? undo;

    public Session Session { get; }
    public IEngine Engine { get; }
    public SettingValues Settings { get; }
    /// <summary>Whether the host keeps the session after Ridge closes. When not, nothing in the chrome says it does.</summary>
    public bool Saves { get; }
    /// <summary>The settings as they are true here.</summary>
    public IReadOnlyList<Setting> SettingList => [.. SettingsSchema.For(Saves, Engine).Where(s => s.Key switch
    {
        // Their pages show the real thing instead.
        "profiles.manage" => Profiles.Abilities == ProfileAbility.None,
        "ai.manage" => Assistants is NoAssistants,
        // Nothing is said about a guest session where none can be started.
        "profiles.guest" => Profiles.Abilities.HasFlag(ProfileAbility.Guest),
        _ => true,
    })];

    /// <summary>Ask the window to put the caret in the address field.</summary>
    public event Action? AddressWanted;
    /// <summary>Put text on the clipboard. The window sets it, and says whether it worked.</summary>
    public Func<string, bool>? Copier { get; set; }
    /// <summary>Something a screen reader should speak.</summary>
    public event Action<string>? Announced;

    public Surface Surface { get => surface; private set { if (Set(ref surface, value)) Shown(); } }
    public Overlay Overlay { get => overlay; private set { if (Set(ref overlay, value)) Shown(); } }
    /// <summary>The person's choice. A narrow window collapses the sidebar without changing it.</summary>
    public bool Collapsed { get => collapsed; set { if (Set(ref collapsed, value)) Raise(nameof(Rail)); } }
    public bool Narrow { get => narrow; set { if (Set(ref narrow, value)) Raise(nameof(Rail)); } }
    /// <summary>Tabs above the page, not beside it.</summary>
    public bool Across => Settings["tabs.layout"] == "horizontal";
    public bool Rail => !Across && (collapsed || narrow);
    public bool Focus { get => focus; private set => Set(ref focus, value); }
    public string Status { get => status; private set => Set(ref status, value); }
    public bool Alert { get => alert; private set => Set(ref alert, value); }
    /// <summary>The command of the button beside the message, or empty.</summary>
    public string Offer { get => offer; private set { if (Set(ref offer, value)) Raise(nameof(OfferWord)); } }
    public string OfferWord => offer switch { "workspace.undo" => "Undo", "tab.tidy" => "Close them", _ => "" };
    public string Section { get => section; set => Set(ref section, value); }
    public string SettingsQuery { get => settingsQuery; set => Set(ref settingsQuery, value); }
    /// <summary>The workspace in the editor, or null for a new one.</summary>
    public Workspace? Editing { get => editing; private set => Set(ref editing, value); }

    /// <summary>
    /// A form or a question is open. Until it is answered nothing else changes, or the answer could be given to
    /// something other than what was asked.
    /// </summary>
    public bool Asking => overlay is Overlay.WorkspaceEditor or Overlay.DeleteWorkspace or Overlay.ProfileName or Overlay.SwitchProfile;

    public Tab Tab => Session.Active;
    public bool ShowsHome => surface == Surface.Page && Tab.IsHome;
    /// <summary>The only state in which the active tab's web view may be visible.</summary>
    public bool ShowsPage => ShowsPageOf(Tab);
    /// <summary>A page state drawn by Ridge: loading, blocked, stopped, asleep or not reachable.</summary>
    public bool ShowsState => ShowsStateOf(Tab);

    /// <param name="session">The workspaces and tabs.</param>
    /// <param name="engine">What opens pages.</param>
    /// <param name="settings">The chosen values.</param>
    /// <param name="saves">Pass true only when the host writes the session to disk and reads it back.</param>
    public ShellModel(Session session, IEngine engine, SettingValues settings, bool saves = false)
    {
        (Session, Engine, Settings, Saves) = (session, engine, settings, saves);
        last = session.Active;
        collapsed = settings.On("startup.sidebar");
        engine.Reported += Report;
        engine.Refused += (id, sentence) => { if (Known(id) is not null) Say(sentence, alert: true); };
        engine.Focused += id => { if (Other is { } other && other.Id == id) Enter(other); };
        engine.PeekWanted += OnPeek;
        session.TabClosed += tab => { engine.Close(tab.Id); if (InPair(tab)) Unpair(); };
        session.Changed += CheckPair;
        session.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not nameof(Session.Active)) return;
            // A message is about the tab it was said over, so it does not follow to another one.
            if (last != Tab) (last, Alert, Offer, Status) = (Tab, false, "", "");
            DropPeek();
            Raise(nameof(Tab));
            Shown();
            // However a tab became the active one, this is where it starts. Nothing else loads it.
            Wake();
        };
        settings.Changed += key =>
        {
            if (key == "tabs.layout") { Raise(nameof(Across)); Raise(nameof(Rail)); }
            if (key == "tabs.tidy") OfferTidy();
        };
        handlers = new()
        {
            ["tab.new"] = () => { NewTab(); AddressWanted?.Invoke(); },
            ["tab.close"] = () => { if (Surface == Surface.Page) Close(Tab); else Page(); },
            ["tab.group"] = () => NewGroup(Tab),
            ["tab.ungroup"] = () => Session.Ungroup(Tab),
            ["workspace.up"] = () => Session.MoveWorkspace(Session.Current, Session.Workspaces.IndexOf(Session.Current) - 1),
            ["workspace.down"] = () => Session.MoveWorkspace(Session.Current, Session.Workspaces.IndexOf(Session.Current) + 1),
            ["tab.reopen"] = () => Reopen(null),
            ["tab.duplicate"] = () => Copy(Tab),
            ["tab.next"] = () => { Page(); Session.Cycle(1); },
            ["tab.previous"] = () => { Page(); Session.Cycle(-1); },
            ["tab.search"] = () => Overlay = Overlay.TabSearch,
            ["tab.pin"] = () => { Session.SetPinned(Tab, !Tab.Pinned); Announced?.Invoke(Tab.Pinned ? "Pinned" : "Unpinned"); },
            ["tab.mute"] = () => Mute(Tab),
            ["tab.sleep"] = () => Sleep(Tab),
            ["tab.up"] = () => Step(-1),
            ["tab.down"] = () => Step(1),
            ["tab.others"] = () => CloseOthers(Tab),
            ["tab.tidy"] = Tidy,
            ["workspace.undo"] = () => { var (done, words) = undo!(); if (done) undo = null; Say(words); },
            ["view.tabs"] = () => { Settings["tabs.layout"] = Across ? "vertical" : "horizontal"; Session.Touch(); Say(Across ? "Tabs are above the page." : "Tabs are beside the page."); },
            ["go.back"] = () => Engine.Back(Tab.Id),
            ["go.forward"] = () => Engine.Forward(Tab.Id),
            ["go.reload"] = () => Reload(Tab),
            ["go.stop"] = () => Engine.Stop(Tab.Id),
            ["page.larger"] = () => Engine.Zoom(Tab.Id, 1),
            ["page.smaller"] = () => Engine.Zoom(Tab.Id, -1),
            ["page.normal"] = () => Engine.Zoom(Tab.Id, 0),
            ["go.address"] = () => { Overlay = Overlay.None; AddressWanted?.Invoke(); },
            ["go.home"] = () => { if (Tab.IsHome) Page(); else NewTab(); },
            ["workspace.new"] = () => Edit(null),
            ["workspace.edit"] = () => Edit(Session.Current),
            ["workspace.delete"] = () => AskDelete(Session.Current),
            ["workspace.next"] = () => NextWorkspace(1),
            ["workspace.previous"] = () => NextWorkspace(-1),
            ["view.palette"] = () => Overlay = Overlay == Overlay.Palette ? Overlay.None : Overlay.Palette,
            ["view.sidebar"] = () => Collapsed = !Collapsed,
            ["view.focus"] = () => { Focus = !Focus; Page(); Say(Focus ? $"Focus mode on. {(Settings.Keys["view.focus"].Length > 0 ? Settings.Keys.Shown("view.focus") : "Escape")} ends it." : "Focus mode off."); },
            ["view.settings"] = () => ShowSettings(Section),
            ["view.welcome"] = () => ShowSettings("welcome"),
            ["view.profiles"] = () => ShowSettings("profiles"),
            ["view.assistants"] = () => ShowSettings("ai"),
            ["assistant.stop"] = () => _ = Do("assistant.stop", Assistants.Stop, "Assistants that use Ridge on Windows are stopped. They stay off until you switch them on in a terminal."),
            ["view.shortcuts"] = () => ShowSettings("shortcuts"),
            ["view.bookmarks"] = () => Show(Surface.Bookmarks),
            ["view.reading"] = () => Show(Surface.Reading),
            ["view.history"] = () => Show(Surface.History),
            ["view.downloads"] = () => Show(Surface.Downloads),
            ["view.closed"] = () => Show(Surface.Closed),
            ["split.open"] = () => { if (Partners is [var only]) Beside(only); else Overlay = Overlay.Beside; },
            ["split.other"] = () => Session.Select(Other!),
            ["split.swap"] = Swap,
            ["split.end"] = () => { Unpair(); Announced?.Invoke($"Only {Tab.Title} is shown."); },
            ["dev.bar"] = () => { WidthBar = !WidthBar; if (!WidthBar) PageWidth = 0; },
            ["dev.phone"] = () => Widen(390),
            ["dev.tablet"] = () => Widen(820),
            ["dev.laptop"] = () => Widen(1280),
            ["dev.full"] = () => Widen(0),
            ["peek.keep"] = KeepPeek,
            ["peek.end"] = DropPeek,
            ["save.bookmark"] = () => Keep(Session.Bookmarks, "Bookmarked", "Already bookmarked."),
            ["save.reading"] = () => Keep(Session.Reading, "Added to the reading list", "Already in the reading list."),
            ["save.shortcut"] = () => Keep(Session.Current.Shortcuts, $"Added to {Session.Current.Name}", "Already a shortcut here."),
            ["save.clearhistory"] = () => { Session.History.Clear(); Say("History cleared."); },
            ["save.clearclosed"] = () => { Session.Current.Closed.Clear(); Say("Recently closed tabs forgotten."); },
        };
    }

    /// <summary>What the palette starts with. Set just before it opens, and cleared when it closes.</summary>
    public string Seed { get; private set; } = "";
    public void Search(string text)
    {
        Seed = text;
        Overlay = Overlay.Palette;
        Seed = "";
    }

    /// <summary>Commands that change the open tab. Closing is not one: over settings or a list it closes those.</summary>
    private static readonly HashSet<string> OnTab =
    [
        "tab.duplicate", "tab.pin", "tab.mute", "tab.sleep", "tab.up", "tab.down", "tab.others", "tab.group", "tab.ungroup",
        "go.back", "go.forward", "go.reload", "go.stop", "page.larger", "page.smaller", "page.normal", "split.open", "split.other", "split.swap", "split.end", "peek.keep", "peek.end", "dev.bar", "dev.phone", "dev.tablet", "dev.laptop", "dev.full", "save.bookmark", "save.reading", "save.shortcut",
    ];

    public bool Handles(string id) => handlers.ContainsKey(id);

    /// <summary>Null when the command can run now, otherwise a short reason.</summary>
    public string? WhyNot(string id)
    {
        var command = Commands.Get(id);
        if (command.Missing is { } missing) return missing;
        if (command.Needs != Ability.None && !Engine.Abilities.HasFlag(command.Needs)) return "The page engine cannot do this";
        // A key would otherwise throw away what was typed in the form.
        // The emergency stop never waits for a profile to close.
        if (Asking && !(Switching && id == "assistant.stop")) return Switching ? "The open pages are closing. Wait until that is done" : "Finish or cancel this first";
        // Settings or a list covers the tab, and nothing should happen to what cannot be seen.
        if (Surface != Surface.Page && OnTab.Contains(id)) return "Go back to the page first";
        return id switch
        {
            "go.back" when !Tab.CanGoBack => "Nothing to go back to",
            "go.forward" when !Tab.CanGoForward => "Nothing to go forward to",
            "go.stop" when !Tab.Loading => "Nothing is loading",
            "page.larger" or "page.smaller" or "page.normal" or "go.reload" or "tab.mute" or "tab.sleep" or "tab.duplicate" or "save.bookmark" or "save.reading" or "save.shortcut"
                or "dev.bar" or "dev.phone" or "dev.tablet" or "dev.laptop" or "dev.full" when Tab.IsHome => "Open a page first",
            "dev.bar" or "dev.phone" or "dev.tablet" or "dev.laptop" or "dev.full" when Second is not null => "Show only one page first",
            "tab.sleep" when Tab.Suspended => "Already asleep",
            "tab.ungroup" when !Tab.Grouped => "This tab is not in a group",
            "workspace.up" when Session.Workspaces.IndexOf(Session.Current) == 0 => "Already first",
            "workspace.down" when Session.Workspaces.IndexOf(Session.Current) == Session.Workspaces.Count - 1 => "Already last",
            "tab.tidy" when !Saves => "This version keeps no tabs after it closes",
            "tab.tidy" when Settings["tabs.tidy"] == "off" => "Choose after how many days in Tabs settings first",
            "tab.tidy" when Idle().Count == 0 => "No tab is that old",
            "workspace.undo" when undo is null => "Nothing was deleted since Ridge started",
            "assistant.stop" when !Assistants.CanStop => "No assistant is listed here",
            "assistant.stop" when Assistants.Off => "They are stopped already",
            "split.open" => WhyNotSplit(),
            "split.other" or "split.swap" when !Split => "Only one page is shown",
            "split.end" when !InPair(Tab) => "Only one page is shown",
            "peek.keep" or "peek.end" when peek is null => "Quick Look is not open",
            "view.sidebar" when Across => "The tabs are above the page",
            "tab.reopen" when Session.Current.Closed.Count == 0 => "No tab was closed here",
            "save.clearhistory" when Session.History.Count == 0 => "There is no history",
            "save.clearclosed" when Session.Current.Closed.Count == 0 => "No tab was closed here",
            "workspace.delete" when Session.Workspaces.Count < 2 => "The last workspace stays",
            "workspace.new" when Session.Workspaces.Count >= Session.MaxWorkspaces => $"{Session.MaxWorkspaces} workspaces is the most",
            _ => null,
        };
    }

    public bool Run(string id)
    {
        if (WhyNot(id) is { } why) { Say(why + "."); return false; }
        AsOne(() =>
        {
            if (Overlay != Overlay.None && !Switching && !id.StartsWith("view.palette", StringComparison.Ordinal)) Overlay = Overlay.None;
            handlers[id]();
        });
        return true;
    }

    /// <summary>Run a palette row.</summary>
    public void Choose(Hit hit)
    {
        if (hit.Off is { } why) { Say(why, alert: hit.Kind == HitKind.Open); return; }
        if (Overlay == Overlay.Beside && hit.Target is Tab other) { Beside(other); return; }
        AsOne(() =>
        {
            Overlay = Overlay.None;
            switch (hit.Target)
            {
                case Tab tab: Pick(tab); break;
                case Command command: Run(command.Id); break;
                case Workspace workspace: Switch(workspace); break;
                case Link link: OpenIn(link.Address, link.Title); break;
                case Setting setting: ShowSettings(setting.Section); break;
                case Sum sum: Say(Copier?.Invoke(sum.Answer) == true ? $"Copied {sum.Answer}." : "The clipboard is not available. Nothing was copied.", alert: false); break;
                case string address: OpenIn(address); break;
            }
        });
    }

    // Pages

    /// <summary>Enter in the address field. Returns whether something was opened.</summary>
    public bool Go(string typed)
    {
        if (Asking) return false;
        var entry = Entry.Read(typed);
        switch (entry.Kind)
        {
            case EntryKind.Empty: return false;
            case EntryKind.Refused: Say(entry.Text, alert: true); return false;
            case EntryKind.Words: Say("That is not an address. No search engine is connected, so nothing was sent.", alert: true); return false;
        }
        if (Engine.Refusal(entry.Text) is { } why) { Say(why, alert: true); return false; }
        AsOne(() =>
        {
            Page();
            Tab.Address = entry.Text;
            Tab.Title = Tab.Host;
            Load(Tab);
        });
        Session.Touch();
        return true;
    }

    /// <summary>Open in this tab if it is a new tab, otherwise in another one.</summary>
    public void OpenIn(string address, string? title = null)
    {
        if (Asking) return;
        if (Engine.Refusal(address) is { } why) { Say(why, alert: true); return; }
        AsOne(() =>
        {
            Page();
            if (Tab.IsHome) { Tab.Address = address; Tab.Title = title ?? Tab.Host; Session.Touch(); Load(Tab); }
            else if (Session.NewTab(address, title, Settings["tabs.position"] == "after") is null) TooMany();
        });
    }

    private void Load(Tab tab)
    {
        Say("");
        if (tab.IsHome) return;
        if (Engine.Refusal(tab.Address) is { } why)
        {
            (tab.State, tab.Origin, tab.Trust, tab.Notice) = (PageState.Blocked, "", Trust.None, why);
            tab.Title = tab.Host;
            tab.Suspended = false;
            Shown();
            Speak(why);
            return;
        }
        (tab.State, tab.Origin, tab.Trust, tab.Notice) = (PageState.Loading, "", Trust.None, null);
        tab.Suspended = false;
        Shown();
        Engine.Open(tab.Id, tab.Address);
    }

    /// <summary>Load the active tab, and the one beside it, if it is asleep or was never opened. Also called once at the start.</summary>
    public void Wake()
    {
        foreach (var tab in new[] { Tab, Other })
            if (tab is { IsHome: false } && (tab.Suspended || tab.State == PageState.NotStarted)) Load(tab);
    }

    private void Reload(Tab tab)
    {
        if (tab.State == PageState.Ready && !tab.Suspended) Engine.Reload(tab.Id); else Load(tab);
    }

    public void Pick(Tab tab) => Free(() =>
    {
        Page();
        Session.Select(tab);
    });

    public void NewTab() => Free(() =>
    {
        Page();
        if (Session.NewTab(afterCurrent: Settings["tabs.position"] == "after") is null) TooMany();
    });

    public void Copy(Tab tab) => Free(() =>
    {
        Page();
        if (Session.Duplicate(tab) is null) TooMany();
    });

    private void TooMany() => Say($"{Session.MaxTabs} tabs is the most for one workspace.", alert: true);

    public void Reopen(Tab? which) => Free(() =>
    {
        Page();
        if (Session.Reopen(which) is null && Session.Current.Tabs.Count >= Session.MaxTabs) TooMany();
    });

    /// <summary>Close a tab and tell a screen reader which one, and where it is now.</summary>
    public void Close(Tab tab)
    {
        if (Asking) return;
        // The other page of a split view is next, not the neighbour in the list.
        if (tab == Tab && Other is { } stays) Session.Select(stays);
        Session.Close(tab);
        Announced?.Invoke($"Closed {tab.Title}. {Tab.Title} is open.");
    }

    public void CloseOthers(Tab keep)
    {
        if (Asking) return;
        var before = Session.Home(keep)?.Tabs.Count ?? 0;
        Session.CloseOthers(keep);
        Announced?.Invoke($"Closed {before - (Session.Home(keep)?.Tabs.Count ?? 0)} tabs. {Tab.Title} is open.");
    }

    /// <summary>Give a group another name, or say why not.</summary>
    public void Rename(TabGroup group, string name)
    {
        if (!Session.Rename(group, name)) Say($"A group needs a name that no other group here has. It is still {group.Name}.");
    }

    private void Step(int by)
    {
        if (Session.Step(Tab, by)) Announced?.Invoke($"Moved to {Session.Current.Tabs.IndexOf(Tab) + 1} of {Session.Current.Tabs.Count}");
        else Say(by < 0 ? "It is already first in its section." : "It is already last in its section.");
    }

    private List<Tab> Idle() => Saves && Settings["tabs.tidy"] is var days && days != "off" ? [.. Session.Idle(TimeSpan.FromDays(int.Parse(days))).Where(t => !InPair(t))] : [];

    /// <summary>Called once at the start, after <see cref="Wake"/>, and when the setting changes. It only asks.</summary>
    public void OfferTidy()
    {
        if (Idle().Count is > 0 and var count)
            Say($"{(count == 1 ? "1 tab was" : $"{count} tabs were")} not used for {Settings["tabs.tidy"]} days.", offer: "tab.tidy");
    }

    private void Tidy()
    {
        var closed = Idle().Select(t =>
        {
            var home = Session.Home(t)!;
            var group = home.Groups.FirstOrDefault(g => g.Id == t.Group);
            return (Home: home, Tab: t, Group: group, At: group is null ? 0 : home.Groups.IndexOf(group));
        }).ToList();
        foreach (var (_, tab, _, _) in closed) Session.Close(tab);
        var words = closed.Count == 1 ? "1 tab" : $"{closed.Count} tabs";
        undo = () => Session.PutBack(closed) is var back && back == closed.Count ? (true, $"{words} put back.") : (true, $"{back} of {words} put back. A workspace is full or gone.");
        Say($"Closed {words}.", offer: "workspace.undo");
    }

    /// <summary>Put a tab in a new group with the first free number as its name.</summary>
    public TabGroup? NewGroup(Tab tab)
    {
        var number = 1;
        while (Session.Current.Groups.Any(g => g.Name == $"Group {number}")) number++;
        var made = Session.Group(tab, $"Group {number}");
        if (made is not null) Say($"Moved to {made.Name}. Its menu renames it.");
        return made;
    }

    public void Mute(Tab tab)
    {
        if (Engine.Abilities.HasFlag(Ability.Mute)) Engine.SetMuted(tab.Id, !tab.Muted);
    }

    public void Sleep(Tab tab)
    {
        if (Engine.Abilities.HasFlag(Ability.Suspend) && !tab.IsHome) Engine.Suspend(tab.Id);
    }

    private void Report(Guid id, EngineReport report)
    {
        if (Known(id) is not { } tab) return; // closed meanwhile
        var moved = report.Address.Length > 0 && report.Address != tab.Address;
        var opened = moved || tab.State != PageState.Ready;
        var news = tab.State != report.State || tab.Notice != report.Notice;
        if (moved) tab.Address = report.Address;
        // Another page never keeps the last one's title, which could name a different site.
        // One that is refused, stopped or not reachable is named by its host: its title came from a page that is not there.
        if (report.State is PageState.Blocked or PageState.Failed or PageState.Offline) tab.Title = tab.Host;
        else if (moved || report.Title.Length > 0) tab.Title = TextRules.TitleFor(tab.Host, report.Title);
        (tab.State, tab.Origin, tab.Trust, tab.Notice) = (report.State, report.Origin, report.Trust, report.Notice);
        (tab.CanGoBack, tab.CanGoForward, tab.Audible, tab.Muted) = (report.CanGoBack, report.CanGoForward, report.Audible, report.Muted);
        tab.Suspended = report.Suspended;
        if (report.State == PageState.Ready && !report.Suspended && tab != peek && Settings.On("privacy.history")) Session.Visit(tab.Title, tab.Address, opened);
        if (OnScreen(tab) && tab.Troubled && news && report.Notice is { } notice) Speak(tab == Tab ? notice : $"{tab.Host}: {notice}");
        if (OnScreen(tab)) Shown();
        Session.Touch();
    }

    private void Keep(ObservableCollection<Link> list, string done, string already)
    {
        var address = Entry.ForDisk(Tab.Address);
        // Two pages can differ only after the ?, so say when that part was left out.
        if (address.Length > 0 && address != Tab.Address)
        {
            done += " without the part after ? or #";
            already = already.TrimEnd('.') + ", without the part after ? or #.";
        }
        Say(address.Length == 0 ? "This address cannot be saved."
            : list.Any(l => l.Address == address) ? already
            : Session.Add(list, Tab.Title, address) ? $"{done}: {Tab.Title}.{(Saves ? "" : " Ridge forgets it when it closes.")}"
            : $"That list is full. It holds {Session.MaxLinks}.");
    }

    // Surfaces

    /// <summary>
    /// Several changes that are one step for the person. The engine is told once, at the end, so a page behind
    /// the palette does not come back for a moment on the way to another tab.
    /// </summary>
    private void AsOne(Action change)
    {
        held++;
        try { change(); }
        finally { held--; Shown(); }
    }

    private void Free(Action change) { if (!Asking) AsOne(change); }

    private void Shown()
    {
        if (held > 0) return;
        Raise(nameof(ShowsHome)); Raise(nameof(ShowsPage)); Raise(nameof(ShowsState)); Raise(nameof(ShowsWidthBar));
        Guid? Ready(Tab? tab) => tab is not null && ShowsPageOf(tab) ? tab.Id : null;
        var wanted = (Ready(First), Ready(Second));
        if (wanted == visible) return;
        visible = wanted;
        if (Second is null) Engine.Show(visible.First); else Engine.Show(visible.First, visible.Second);
    }

    public void Page() { Surface = Surface.Page; Overlay = Overlay.None; }
    private void Show(Surface wanted) => Surface = Surface == wanted ? Surface.Page : wanted;
    public void ShowSettings(string wanted) { if (Asking) return; SettingsQuery = ""; Section = wanted; Surface = Surface.Settings; }

    /// <summary>Escape: the overlay first, then settings or a list. False when there was nothing to leave.</summary>
    public bool Leave()
    {
        // The old pages are closing already, so there is nothing to go back to.
        if (Switching) return true;
        if (Overlay != Overlay.None) { Overlay = Overlay.None; return true; }
        if (Surface != Surface.Page) { Surface = Surface.Page; return true; }
        if (peek is not null) { AsOne(DropPeek); return true; }
        if (Status.Length > 0) { Say(""); return true; }
        if (Focus) { Focus = false; return true; }
        return false;
    }

    // Workspaces

    private void NextWorkspace(int by)
    {
        var all = Session.Workspaces;
        Session.Switch(all[(all.IndexOf(Session.Current) + by + all.Count) % all.Count]);
        Page();
        Announced?.Invoke($"{Session.Current.Name} workspace");
    }

    public void Switch(Workspace w) => Free(() => { Page(); Session.Switch(w); });
    public void Edit(Workspace? w) { if (Asking) return; Editing = w; Overlay = Overlay.WorkspaceEditor; }
    public void AskDelete(Workspace w)
    {
        if (Asking) return;
        if (Session.Workspaces.Count < 2) { Say("The last workspace stays."); return; }
        Editing = w;
        Overlay = Overlay.DeleteWorkspace;
    }

    /// <returns>Null when saved, otherwise what to fix.</returns>
    public string? SaveWorkspace(string name, string icon, string colour)
    {
        if (Session.NameProblem(name, Editing) is { } problem) return problem;
        if (Editing is { } old ? !Session.Edit(old, name, icon, colour) : Session.Create(name, icon, colour) is null)
            return "That could not be saved.";
        Overlay = Overlay.None;
        return null;
    }

    public void ConfirmDelete()
    {
        if (Overlay != Overlay.DeleteWorkspace || Editing is not { } doomed) return;
        Overlay = Overlay.None;
        var (index, open) = (Session.Workspaces.IndexOf(doomed), doomed == Session.Current);
        if (!Session.Delete(doomed)) return;
        undo = () => Session.Restore(doomed, index, open) is { } back ? (true, $"{back.Name} is back.")
            : (false, $"{doomed.Name} cannot come back yet: {Session.MaxWorkspaces} workspaces is the most.");
        Say($"{doomed.Name} was deleted.", offer: "workspace.undo");
    }

    /// <summary>For a screen reader only: the page area already shows this, so the status line does not repeat it.</summary>
    private void Speak(string text)
    {
        Alert = true;
        Offer = "";
        Status = "";
        Announced?.Invoke(text);
    }

    public void Say(string text, bool alert = false, string offer = "")
    {
        Alert = alert;
        Offer = offer;
        Status = text;
        if (text.Length > 0) Announced?.Invoke(text);
    }
}
