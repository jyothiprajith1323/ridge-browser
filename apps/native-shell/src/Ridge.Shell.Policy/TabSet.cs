namespace Ridge.Shell.Policy;

public enum ProfileKind { Disposable, Persistent }

/// <summary>Which profile a tab belongs to. Never a path or a credential: the host looks those up by id.</summary>
public sealed record ProfileContext(Guid Id, string Name, ProfileKind Kind);

public enum LoadingState
{
    /// <summary>No page and no view: never selected, or discarded.</summary>
    NotStarted,
    Loading,
    /// <summary>Loaded and allowed. On screen only while the tab is also selected.</summary>
    Shown,
    /// <summary>The page ended up somewhere this tab may not be.</summary>
    Refused,
    /// <summary>The load failed or was stopped, or a process ended. Only a person's reload starts it again.</summary>
    Failed,
    Suspended,
}

public enum MemoryLifecycle { Active, Hidden, Suspended, Discarded }

/// <summary>What the host must do now.</summary>
public enum ViewWork
{
    None,
    /// <summary>Make a new view, apply every rule to it, then load the page.</summary>
    Create,
    /// <summary>Load the page in the view the tab already has, resuming it first if it is suspended.</summary>
    Load,
}

/// <summary>The answer to a request, and any work it leaves for the host. The default is a refusal.</summary>
/// <param name="View">The view the work is for. The host hands it back with every event of that view.</param>
/// <param name="Address">What to load. Null when there is no work.</param>
public readonly record struct TabAnswer(Verdict Reason, ViewWork Work = ViewWork.None, int View = 0, string? Address = null)
{
    public bool Allowed => Reason == Verdict.Allowed;
}

/// <summary>One tab as it is now. <paramref name="View"/> is 0 when it has none.</summary>
public sealed record TabState(
    Guid Id, ProfileContext Profile, string Name, LoadingState Loading, MemoryLifecycle Memory,
    string CurrentOrigin, bool OnScreen, int View);

/// <summary>
/// Every tab's state. It decides and the host performs: it holds no view, starts no process and waits
/// for nothing. Used from the interface thread only.
/// </summary>
/// <remarks>
/// A view can stop being current during any call here, or while the host waits for the engine. So the
/// host checks <see cref="IsCurrent"/> after both, and disposes any view that is no longer current.
/// Around its own suspend it also checks that the tab is still suspended, and resumes the view if not.
/// Events are raised last, when the state is final, so a handler may call back in.
/// </remarks>
public sealed class TabSet
{
    private sealed class Entry(Guid id, ProfileContext profile, FixtureTab page)
    {
        public Guid Id { get; } = id;
        public ProfileContext Profile { get; } = profile;
        public FixtureTab Page { get; } = page;
        public TabGate Gate { get; set; } = new(page);
        public LoadingState Loading { get; set; }
        public bool Discarded { get; set; }
        public int View { get; set; }
        /// <summary>The navigation being waited for. Null while loading means it has not begun yet.</summary>
        public ulong? Pending { get; set; }
    }

    private readonly List<Entry> tabs = [];
    private Guid? selected;
    private bool engineStopped;
    /// <summary>Never reused, because a new view may count its navigations from the start again.</summary>
    private int lastView;

    public event Action<Guid>? Changed;
    /// <summary>A fixed kind only, never an address or words from the page.</summary>
    public event Action<Guid, Denied>? Refused;

    public NavigationPolicy Policy { get; } = NavigationPolicy.PackagedOnly;
    public IReadOnlyList<Guid> Tabs => [.. tabs.Select(tab => tab.Id)];
    public Guid? Selected => selected;

    /// <summary>The only tab whose view may be on screen, or null when none may.</summary>
    public Guid? Visible => tabs.Find(OnScreen)?.Id;

    /// <returns>Null for a closed or unknown tab.</returns>
    public TabState? State(Guid id) => Find(id) is { } tab
        ? new TabState(tab.Id, tab.Profile, tab.Page.Name, tab.Loading, Memory(tab), Origin(tab), OnScreen(tab), tab.View)
        : null;

    /// <summary>From the view's own source only, and blocked whenever the content is not on screen.</summary>
    public string CurrentOrigin(Guid id) => Find(id) is { } tab ? Origin(tab) : TabGate.Blocked;

    /// <summary>Whether this is still the tab's view. Anything else is stale: ignore it and dispose it.</summary>
    public bool IsCurrent(Guid id, int view) => Current(id, view) is not null;

    /// <summary>State only. The view starts when the tab is first selected.</summary>
    /// <param name="profile">The profile it belongs to.</param>
    /// <param name="page">Its packaged page; the first one when not given.</param>
    public Guid CreateTab(ProfileContext profile, FixtureTab? page = null)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var tab = new Entry(Guid.NewGuid(), profile, page ?? Fixtures.Tabs[0]);
        tabs.Add(tab);
        Changed?.Invoke(tab.Id);
        return tab.Id;
    }

    /// <summary>Closing the selected tab selects no other, since that could start a view nobody asked for.</summary>
    /// <returns>Whether it was open. Closing it again does nothing.</returns>
    public bool CloseTab(Guid id)
    {
        if (Find(id) is not { } tab) return false;
        tabs.Remove(tab);
        if (selected == id) selected = null;
        Changed?.Invoke(id);
        return true;
    }

    /// <summary>
    /// Selects a tab, and starts it if it has no loaded page. A failed or refused tab is selected but
    /// not started: that takes a person's reload.
    /// </summary>
    public TabAnswer SelectTab(Guid id)
    {
        if (Find(id) is not { } tab) return new(Verdict.NoTab);
        var previous = selected;
        selected = id;
        var answer = new TabAnswer(Verdict.Allowed);
        var starts = tab.Loading is LoadingState.NotStarted or LoadingState.Suspended;
        if (starts)
        {
            var verdict = Decide(tab, tab.Page.Page);
            if (verdict == Verdict.Allowed) answer = Begin(tab);
            else
            {
                answer = new(verdict);
                tab.Loading = verdict == Verdict.EngineStopped ? LoadingState.Failed : LoadingState.Refused;
            }
        }
        if (previous == id && !starts) return answer;
        if (previous is { } old && old != id) Changed?.Invoke(old);
        Changed?.Invoke(id);
        if (IsPolicyRefusal(answer.Reason)) Refused?.Invoke(id, Denied.Navigation);
        return answer;
    }

    /// <summary>A refusal leaves the page as it is.</summary>
    public TabAnswer Navigate(Guid id, string address) => Go(id, _ => address);

    public TabAnswer Reload(Guid id) => Go(id, tab => tab.Page.Page);

    // A tab has one page, so there is never an entry to go to. The engine can still try a history step
    // of its own; that arrives at Starting and gets the same decision.
    public TabAnswer GoBack(Guid id) => Go(id, _ => null);

    public TabAnswer GoForward(Guid id) => Go(id, _ => null);

    /// <summary>
    /// Stops a load. What arrived so far stays hidden. A view that had not begun its load is given up,
    /// because it may still be starting.
    /// </summary>
    /// <returns>Whether a load was stopped, so the host must stop the view, or dispose it if it is no longer current.</returns>
    public bool Stop(Guid id)
    {
        if (Find(id) is not { Loading: LoadingState.Loading } tab) return false;
        if (tab.Pending is null) tab.View = 0;
        tab.Pending = null;
        tab.Loading = LoadingState.Failed;
        Changed?.Invoke(id);
        return true;
    }

    /// <summary>
    /// Only a hidden, idle tab that is not loading may be suspended. The gate is replaced at once, so a
    /// tab selected before the host finishes suspending it still passes every rule again.
    /// </summary>
    /// <param name="id">The tab.</param>
    /// <param name="idle">The host saw no edited field, playing media or open dialog.</param>
    /// <returns>Whether the host may suspend the view.</returns>
    public bool Suspend(Guid id, bool idle)
    {
        if (Find(id) is not { Loading: LoadingState.Shown } tab || selected == id || !idle) return false;
        tab.Gate = new TabGate(tab.Page);
        tab.Loading = LoadingState.Suspended;
        Changed?.Invoke(id);
        return true;
    }

    /// <summary>The same rule as <see cref="Suspend"/>, for giving up the view altogether.</summary>
    /// <returns>Whether the host must dispose the view.</returns>
    public bool Discard(Guid id, bool idle)
    {
        // A failed tab is not discarded: starting afresh on selection would be a reload by itself.
        if (Find(id) is not { Loading: LoadingState.Shown or LoadingState.Suspended } tab) return false;
        if (selected == id || !idle) return false;
        tab.Gate = new TabGate(tab.Page);
        tab.Loading = LoadingState.NotStarted;
        tab.Discarded = true;
        tab.View = 0;
        Changed?.Invoke(id);
        return true;
    }

    /// <summary>The view is about to navigate, whoever asked: the host, the page, a redirect or history.</summary>
    /// <returns>Whether to let it. The host cancels it otherwise.</returns>
    public bool Starting(Guid id, int view, ulong navigation, string uri)
    {
        if (Current(id, view) is not { } tab) return false;
        // A failed, refused or suspended page may not bring itself back.
        if (tab.Loading is LoadingState.Loading or LoadingState.Shown
            && Decide(tab, uri) == Verdict.Allowed && tab.Gate.Starting(navigation, uri))
        {
            tab.Pending = navigation;
            tab.Loading = LoadingState.Loading;
            Changed?.Invoke(id);
            return true;
        }
        // A redirect keeps its navigation's number, so refusing one ends the load being waited for.
        if (tab.Pending == navigation)
        {
            tab.Pending = null;
            tab.Loading = LoadingState.Refused;
            Changed?.Invoke(id);
        }
        Refused?.Invoke(id, Denied.Navigation);
        return false;
    }

    public void Completed(Guid id, int view, ulong navigation, bool success, string source)
    {
        // The gate ignores a stale completion too, but does not say so, and the state must not move.
        if (Current(id, view) is not { } tab || tab.Pending != navigation) return;
        tab.Pending = null;
        tab.Gate.Completed(navigation, success, source);
        tab.Loading = tab.Gate.Visible ? LoadingState.Shown : success ? LoadingState.Refused : LoadingState.Failed;
        var refused = tab.Loading == LoadingState.Refused;
        Changed?.Invoke(id);
        if (refused) Refused?.Invoke(id, Denied.Navigation);
    }

    public void SourceChanged(Guid id, int view, string source)
    {
        if (Current(id, view) is not { } tab || !tab.Gate.Visible) return;
        tab.Gate.SourceChanged(source);
        if (tab.Gate.Visible) return;
        tab.Loading = LoadingState.Refused;
        Changed?.Invoke(id);
        Refused?.Invoke(id, Denied.Navigation);
    }

    /// <summary>A rule refused something else the page tried, such as a new window.</summary>
    public void Deny(Guid id, int view, Denied kind)
    {
        if (IsCurrent(id, view)) Refused?.Invoke(id, kind);
    }

    /// <summary>The tab's process ended, hung, or its view could not be made. Nothing is reloaded.</summary>
    public void ProcessFailed(Guid id, int view)
    {
        if (Current(id, view) is not { } tab) return;
        Fail(tab);
        Changed?.Invoke(id);
    }

    /// <summary>The browser process ended and took every view with it. No tab starts again in this run.</summary>
    public void EngineStopped()
    {
        if (engineStopped) return;
        engineStopped = true;
        foreach (var tab in tabs) Fail(tab);
        foreach (var id in Tabs) Changed?.Invoke(id);
    }

    private TabAnswer Go(Guid id, Func<Entry, string?> target)
    {
        if (Find(id) is not { } tab) return new(Verdict.NoTab);
        var verdict = Decide(tab, target(tab));
        if (verdict != Verdict.Allowed)
        {
            if (IsPolicyRefusal(verdict)) Refused?.Invoke(id, Denied.Navigation);
            return new(verdict);
        }
        // Already on its way, or it will load when selected: an unselected tab costs no process.
        var onItsWay = tab.Loading == LoadingState.Loading && tab.Pending is null;
        var waits = selected != id && tab.Loading is LoadingState.NotStarted or LoadingState.Suspended;
        if (onItsWay || waits) return new(Verdict.Allowed);
        var answer = Begin(tab);
        Changed?.Invoke(id);
        return answer;
    }

    /// <summary>
    /// The only way into a load. A new gate hides the old content now and has to be passed from the
    /// start. It also forgets a failure, so only a selection or a person's request may come here.
    /// </summary>
    private TabAnswer Begin(Entry tab)
    {
        var work = tab.View == 0 ? ViewWork.Create : ViewWork.Load;
        if (tab.View == 0) tab.View = ++lastView;
        tab.Gate = new TabGate(tab.Page);
        tab.Pending = null;
        tab.Discarded = false;
        tab.Loading = LoadingState.Loading;
        return new(Verdict.Allowed, work, tab.View, tab.Page.Page);
    }

    private static void Fail(Entry tab)
    {
        tab.Gate.Fail();
        tab.Pending = null;
        tab.View = 0;
        tab.Loading = LoadingState.Failed;
    }

    private Verdict Decide(Entry tab, string? address) =>
        engineStopped ? Verdict.EngineStopped : Policy.Decide(tab.Page, address);

    /// <summary>A missing history entry or a stopped engine is not something the page was refused.</summary>
    private static bool IsPolicyRefusal(Verdict verdict) => verdict is Verdict.OutsideTab or Verdict.NotPackaged;

    private Entry? Find(Guid id) => tabs.Find(tab => tab.Id == id);

    private Entry? Current(Guid id, int view) => Find(id) is { } tab && view != 0 && tab.View == view ? tab : null;

    private bool OnScreen(Entry tab) => tab.Id == selected && tab.Gate.Visible;

    private string Origin(Entry tab) => OnScreen(tab) ? tab.Gate.Origin : TabGate.Blocked;

    private MemoryLifecycle Memory(Entry tab) =>
        tab.Id == selected ? MemoryLifecycle.Active
        : tab.Loading == LoadingState.Suspended ? MemoryLifecycle.Suspended
        : tab.Loading == LoadingState.NotStarted && tab.Discarded ? MemoryLifecycle.Discarded
        : MemoryLifecycle.Hidden;
}
