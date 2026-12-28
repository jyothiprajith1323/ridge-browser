using System.Collections.ObjectModel;

namespace Ridge.Experience;

/// <summary>Every workspace and the rules for changing them. It has no engine and draws nothing.</summary>
public sealed class Session : Observable
{
    public const int MaxWorkspaces = 20, MaxTabs = 200, MaxLinks = 500, MaxHistory = 500;
    private Workspace current;

    /// <summary>Something that should be saved has changed.</summary>
    public event Action? Changed;
    public event Action<Tab>? TabClosed;
    public ObservableCollection<Workspace> Workspaces { get; }
    public ObservableCollection<Link> Bookmarks { get; } = [];
    public ObservableCollection<Link> Reading { get; } = [];
    /// <summary>Newest first. Kept in memory only, never written to disk.</summary>
    public ObservableCollection<Link> History { get; } = [];

    public Workspace Current
    {
        get => current;
        private set
        {
            foreach (var w in Workspaces) w.Current = ReferenceEquals(w, value);
            if (Set(ref current, value)) Raise(nameof(Active));
        }
    }
    public Tab Active => Current.Active!;

    public Session(IEnumerable<Workspace>? workspaces = null, Guid? selected = null)
    {
        Workspaces = [.. workspaces ?? Defaults()];
        if (Workspaces.Count == 0) throw new ArgumentException("a session needs a workspace");
        foreach (var w in Workspaces) Settle(w);
        current = Workspaces.FirstOrDefault(w => w.Id == selected) ?? Workspaces[0];
        Current = current;
        current.Current = true;
    }

    public static IEnumerable<Workspace> Defaults() =>
    [
        new("Personal", "home", "white"), new("Development", "code", "teal"), new("Research", "search", "amber"),
        new("Study", "book", "violet"), new("Projects", "grid", "blue"),
    ];

    private static void Settle(Workspace w)
    {
        if (w.Tabs.Count == 0) w.Tabs.Add(new Tab());
        w.Arrange();
        w.Active ??= w.Tabs[0];
    }

    public void Touch() => Changed?.Invoke();

    private void Done(Workspace w, bool active = false)
    {
        w.Arrange();
        foreach (var tab in w.Tabs) tab.GroupName = w.Groups.FirstOrDefault(g => g.Id == tab.Group)?.Name ?? "";
        // However a tab became the active one, it is not left hidden in a collapsed group.
        if (active && w.Groups.FirstOrDefault(g => g.Id == w.Active?.Group) is { } group) group.Collapsed = false;
        if (active) Raise(nameof(Active));
        Touch();
    }

    public Workspace? Home(Tab tab) => Workspaces.FirstOrDefault(w => w.Tabs.Contains(tab));
    public Tab? Find(Guid id) => Workspaces.SelectMany(w => w.Tabs).FirstOrDefault(t => t.Id == id);

    // Tabs

    public Tab? NewTab(string address = "", string? title = null, bool afterCurrent = false)
    {
        if (Current.Tabs.Count >= MaxTabs) return null;
        var tab = new Tab { Address = address };
        if (address.Length > 0) tab.Title = title ?? tab.Host;
        if (afterCurrent && !Active.Pinned) tab.Group = Active.Group;
        Current.Tabs.Insert(afterCurrent ? Current.Tabs.IndexOf(Active) + 1 : Current.Tabs.Count, tab);
        Current.Active = tab;
        Done(Current, active: true);
        return tab;
    }

    /// <summary>Put a tab that was in no list after the active one, and open it.</summary>
    public bool Adopt(Tab tab)
    {
        if (Current.Tabs.Count >= MaxTabs || Home(tab) is not null) return false;
        if (!Active.Pinned) tab.Group = Active.Group;
        Current.Tabs.Insert(Current.Tabs.IndexOf(Active) + 1, tab);
        Current.Active = tab;
        Done(Current, active: true);
        return true;
    }

    public void Select(Tab tab)
    {
        if (Home(tab) is not { } home) return;
        home.Active = tab;
        if (tab.Group is { } id && home.Groups.FirstOrDefault(g => g.Id == id) is { } group) group.Collapsed = false;
        Current = home;
        Raise(nameof(Active));
        Touch();
    }

    /// <summary>Close a tab. The last one is replaced by a new tab, so a workspace is never without one.</summary>
    public void Close(Tab tab)
    {
        if (Home(tab) is not { } home) return;
        var index = home.Tabs.IndexOf(tab);
        var wasActive = ReferenceEquals(home.Active, tab);
        home.Tabs.Remove(tab);
        if (!tab.IsHome)
        {
            tab.ClosedAt = index;
            home.Closed.Insert(0, tab);
            while (home.Closed.Count > Workspace.MaxClosed) home.Closed.RemoveAt(Workspace.MaxClosed);
        }
        if (home.Tabs.Count == 0) home.Tabs.Add(new Tab());
        if (wasActive) home.Active = home.Tabs[Math.Min(index, home.Tabs.Count - 1)];
        tab.Current = false;
        TabClosed?.Invoke(tab);
        Done(home, wasActive);
    }

    public void CloseOthers(Tab keep)
    {
        if (Home(keep) is not { } home) return;
        // First, so that no tab becomes active, and loads, on its way out.
        Select(keep);
        foreach (var tab in home.Tabs.Where(t => t != keep && !t.Pinned).ToList()) Close(tab);
    }

    public Tab? Reopen(Tab? which = null)
    {
        var tab = which ?? Current.Closed.FirstOrDefault();
        if (tab is null || Current.Tabs.Count >= MaxTabs || !Current.Closed.Remove(tab)) return null;
        // The engine's view is gone, so everything it said about the tab is too.
        var back = new Tab { Address = tab.Address, Pinned = tab.Pinned, Group = Current.Groups.Any(g => g.Id == tab.Group) ? tab.Group : null };
        back.Title = tab.Title;
        Current.Tabs.Insert(Math.Min(tab.ClosedAt, Current.Tabs.Count), back);
        Current.Active = back;
        Done(Current, active: true);
        return back;
    }

    public Tab? Duplicate(Tab tab)
    {
        if (Home(tab) is not { } home || home.Tabs.Count >= MaxTabs) return null;
        var copy = tab.Copy();
        home.Tabs.Insert(home.Tabs.IndexOf(tab) + 1, copy);
        home.Active = copy;
        Done(home, active: true);
        return copy;
    }

    public void SetPinned(Tab tab, bool pinned)
    {
        if (Home(tab) is not { } home) return;
        tab.Pinned = pinned;
        Done(home);
    }

    /// <summary>Put a tab beside another. It takes that tab's place in the list: pinned or not, and its group.</summary>
    public void Drop(Tab tab, Tab beside, bool after)
    {
        var home = Home(tab);
        if (home is null || tab == beside || Home(beside) != home) return;
        tab.Pinned = beside.Pinned;
        tab.Group = beside.Group;
        home.Tabs.Move(home.Tabs.IndexOf(tab), Place(home.Tabs.IndexOf(tab), home.Tabs.IndexOf(beside), after));
        Done(home);
    }

    private static int Place(int from, int target, bool after)
    {
        var to = after ? target + 1 : target;
        return from < to ? to - 1 : to;
    }

    /// <summary>Move one step within the tab's own section, for the keyboard.</summary>
    public bool Step(Tab tab, int by)
    {
        if (Home(tab) is not { } home) return false;
        var to = home.Tabs.IndexOf(tab) + by;
        if (to < 0 || to >= home.Tabs.Count || home.Tabs[to].Pinned != tab.Pinned || home.Tabs[to].Group != tab.Group) return false;
        home.Tabs.Move(to - by, to);
        Done(home);
        return true;
    }

    public TabGroup? Group(Tab tab, string name)
    {
        if (Home(tab) is not { } home || TextRules.Clean(name, TextRules.MaxName) is not { Length: > 0 } clean) return null;
        var group = home.Groups.FirstOrDefault(g => string.Equals(g.Name, clean, StringComparison.CurrentCultureIgnoreCase));
        if (group is null) home.Groups.Add(group = new TabGroup(clean));
        tab.Pinned = false;
        tab.Group = group.Id;
        Done(home);
        return group;
    }

    public void Ungroup(Tab tab)
    {
        if (Home(tab) is not { } home) return;
        tab.Group = null;
        Done(home);
    }

    /// <summary>An empty name, or one another group here has, changes nothing.</summary>
    public bool Rename(TabGroup group, string name)
    {
        if (Workspaces.FirstOrDefault(w => w.Groups.Contains(group)) is not { } home) return false;
        var clean = TextRules.Clean(name, TextRules.MaxName);
        if (clean.Length == 0 || home.Groups.Any(g => g != group && string.Equals(g.Name, clean, StringComparison.CurrentCultureIgnoreCase))) return false;
        group.Name = clean;
        Done(home);
        return true;
    }

    public void Dissolve(TabGroup group)
    {
        if (Workspaces.FirstOrDefault(w => w.Groups.Contains(group)) is not { } home) return;
        foreach (var tab in home.Tabs.Where(t => t.Group == group.Id)) tab.Group = null;
        Done(home);
    }

    public bool MoveTo(Tab tab, Workspace target)
    {
        if (Home(tab) is not { } home || home == target || target.Tabs.Count >= MaxTabs) return false;
        var wasActive = ReferenceEquals(home.Active, tab);
        var index = home.Tabs.IndexOf(tab);
        home.Tabs.Remove(tab);
        if (home.Tabs.Count == 0) home.Tabs.Add(new Tab());
        if (wasActive) home.Active = home.Tabs[Math.Min(index, home.Tabs.Count - 1)];
        tab.Group = null;
        tab.Current = false;
        target.Tabs.Add(tab);
        target.Arrange();
        Done(home, wasActive);
        return true;
    }

    /// <summary>The next or previous tab, going round. Tabs in a collapsed group are included and opened.</summary>
    public void Cycle(int by) =>
        Select(Current.Tabs[(Current.Tabs.IndexOf(Active) + by + Current.Tabs.Count) % Current.Tabs.Count]);

    /// <summary>One to eight are positions. Nine is always the last tab.</summary>
    public void SelectNumber(int number)
    {
        var index = number == 9 ? Current.Tabs.Count - 1 : number - 1;
        if (index >= 0 && index < Current.Tabs.Count) Select(Current.Tabs[index]);
    }

    // Workspaces

    /// <summary>Null when the name can be used, otherwise the sentence to show.</summary>
    public string? NameProblem(string? name, Workspace? except = null)
    {
        var clean = TextRules.Clean(name);
        if (clean.Length == 0) return "Give the workspace a name.";
        if (clean.Length > TextRules.MaxName) return $"Use {TextRules.MaxName} characters or fewer.";
        if (Workspaces.Any(w => w != except && string.Equals(w.Name, clean, StringComparison.CurrentCultureIgnoreCase)))
            return "Another workspace has that name.";
        return null;
    }

    public Workspace? Create(string name, string icon, string colour)
    {
        if (Workspaces.Count >= MaxWorkspaces || NameProblem(name) is not null || !Known(icon, colour)) return null;
        var made = new Workspace(TextRules.Clean(name, TextRules.MaxName), icon, colour);
        Settle(made);
        Workspaces.Add(made);
        Current = made;
        Touch();
        return made;
    }

    public bool Edit(Workspace w, string name, string icon, string colour)
    {
        if (!Workspaces.Contains(w) || NameProblem(name, w) is not null || !Known(icon, colour)) return false;
        w.Name = TextRules.Clean(name, TextRules.MaxName);
        w.Icon = icon;
        w.Colour = colour;
        Touch();
        return true;
    }

    private static bool Known(string icon, string colour) => Looks.Icons.Contains(icon) && Looks.Colours.Contains(colour);

    /// <summary>Delete a workspace with its tabs, shortcuts and note. The last one stays.</summary>
    public bool Delete(Workspace w)
    {
        if (Workspaces.Count < 2 || !Workspaces.Contains(w)) return false;
        var index = Workspaces.IndexOf(w);
        Workspaces.Remove(w);
        if (ReferenceEquals(Current, w)) Current = Workspaces[Math.Min(index, Workspaces.Count - 1)];
        foreach (var tab in w.Tabs) TabClosed?.Invoke(tab);
        Touch();
        return true;
    }

    /// <summary>The same workspace with tabs that were not started yet.</summary>
    private static Workspace Fresh(Workspace old, string name)
    {
        var back = new Workspace(name, old.Icon, old.Colour, old.Id) { Note = old.Note };
        foreach (var group in old.Groups) back.Groups.Add(group);
        foreach (var tab in old.Tabs) back.Tabs.Add(tab.Again());
        foreach (var link in old.Shortcuts) back.Shortcuts.Add(link);
        foreach (var tab in old.Closed) back.Closed.Add(tab);
        back.Active = back.Tabs[Math.Max(0, old.Tabs.IndexOf(old.Active!))];
        return back;
    }

    /// <summary>
    /// Everything here for a new engine, after the views of the old one were closed. No page is started: each loads
    /// when it is opened. Only for the same profile.
    /// </summary>
    public Session Again()
    {
        var next = new Session(Workspaces.Select(w => Fresh(w, w.Name)).ToList(), Current.Id);
        foreach (var (from, to) in new[] { (Bookmarks, next.Bookmarks), (Reading, next.Reading), (History, next.History) })
            foreach (var link in from) to.Add(link);
        return next;
    }

    /// <summary>Bring a deleted workspace back where it was. Its pages load again when they are opened.</summary>
    public Workspace? Restore(Workspace lost, int index, bool open)
    {
        if (Workspaces.Count >= MaxWorkspaces || Workspaces.Any(w => w.Id == lost.Id)) return null;
        // Its name may have been given to another one since.
        var name = lost.Name;
        for (var n = 2; NameProblem(name) is not null; n++) name = $"{TextRules.Clean(lost.Name, TextRules.MaxName - 4)} {n}";
        var back = Fresh(lost, name);
        Settle(back);
        Workspaces.Insert(Math.Clamp(index, 0, Workspaces.Count), back);
        if (open) Current = back;
        Touch();
        return back;
    }

    /// <summary>Tabs nobody opened for this long. Never a pinned tab, a new tab or the one open in its workspace.</summary>
    public List<Tab> Idle(TimeSpan age) =>
        [.. Workspaces.SelectMany(w => w.Tabs.Where(t => t != w.Active && !t.Pinned && !t.IsHome && Tab.Clock() - t.Used >= age))];

    /// <summary>Put closed tabs back where they were, without opening them. Returns how many fitted.</summary>
    public int PutBack(IReadOnlyList<(Workspace Home, Tab Tab, TabGroup? Group, int GroupAt)> closed)
    {
        var count = 0;
        // Last closed first: each one then finds the list as it was when it left.
        foreach (var (home, tab, group, groupAt) in closed.Reverse())
        {
            if (!Workspaces.Contains(home) || home.Tabs.Count >= MaxTabs) continue;
            home.Closed.Remove(tab);
            // Closing the last tab of a group removed the group too.
            if (group is not null && !home.Groups.Contains(group)) home.Groups.Insert(Math.Min(groupAt, home.Groups.Count), group);
            home.Tabs.Insert(Math.Min(tab.ClosedAt, home.Tabs.Count), tab.Again());
            home.Arrange();
            count++;
        }
        Touch();
        return count;
    }

    public bool MoveWorkspace(Workspace w, int to)
    {
        var from = Workspaces.IndexOf(w);
        if (from < 0 || to < 0 || to >= Workspaces.Count || from == to) return false;
        Workspaces.Move(from, to);
        Touch();
        return true;
    }

    public void Switch(Workspace w)
    {
        if (!Workspaces.Contains(w) || ReferenceEquals(w, Current)) return;
        Current = w;
        Touch();
    }

    // Saved addresses

    public bool Add(ObservableCollection<Link> list, string title, string address)
    {
        var kept = Entry.ForDisk(address);
        if (kept.Length == 0 || list.Count >= MaxLinks || list.Any(l => l.Address == kept)) return false;
        list.Insert(0, new Link(title, kept));
        Touch();
        return true;
    }

    public void Remove(ObservableCollection<Link> list, Link link)
    {
        if (list.Remove(link)) Touch();
    }

    /// <summary>A page was opened, or, when <paramref name="opened"/> is false, an open one has a later title.</summary>
    public void Visit(string title, string address, bool opened = true)
    {
        var last = History.FirstOrDefault(l => l.Address == address);
        if (last is not null && (!opened || last == History[0]))
        {
            if (last.Title != title) History[History.IndexOf(last)] = new Link(title, address, last.Added);
            return;
        }
        if (!opened) return;
        History.Insert(0, new Link(title, address));
        while (History.Count > MaxHistory) History.RemoveAt(MaxHistory);
    }
}
