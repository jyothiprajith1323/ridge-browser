using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Ridge.Experience;
using Ridge.Shell.Policy;

namespace Ridge.Shell;

/// <summary>
/// The page engine behind the chrome: one WebView2 for each tab that has been opened, each with every
/// rule applied before it loads anything. It alone shows and hides views. Interface thread only.
/// </summary>
internal sealed class WebEngine : IEngine
{
    private static readonly TimeSpan BrowserExitDeadline = TimeSpan.FromSeconds(10);
    /// <summary>Long, for a slow disk. After it the person is told, instead of a page that stays empty.</summary>
    private static readonly TimeSpan StartDeadline = TimeSpan.FromSeconds(90);
    private const string Restart = "The browser engine stopped. Close Ridge and start it again.";

    /// <summary>
    /// One tab's page and its view. A new view always gets a new one of these with a new gate, so nothing an
    /// old view was allowed carries over, and an old view that is still starting finds itself gone.
    /// </summary>
    private sealed class Page(Guid id, FixtureTab site, string address)
    {
        public Guid Id { get; } = id;
        public FixtureTab Site { get; } = site;
        public TabGate Gate { get; } = new(site);
        /// <summary>Where it should be, or where it was last seen.</summary>
        public string Address { get; set; } = address;
        public WebView2? View { get; set; }
        /// <summary>Set after every rule is applied, and never before. Until then it stays hidden.</summary>
        public CoreWebView2? Ruled { get; set; }
        public bool Gone { get; set; }
        public bool Asleep { get; set; }
        /// <summary>The engine has been asked to suspend it and has not answered.</summary>
        public bool Dozing { get; set; }
        /// <summary>The person stopped the load.</summary>
        public bool Stopped { get; set; }
        /// <summary>Why the last load was refused, in the host's own words.</summary>
        public string? Why { get; set; }
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly ShellSetup setup;
    private readonly Dictionary<Guid, Page> pages = [];
    private readonly TabSleep<Guid> sleep = new(TabSleep.Default);
    /// <summary>Runs only while a tab is waiting to sleep, and once per wait: an idle window stays idle.</summary>
    private readonly DispatcherTimer nap = new();
    private readonly Task<CoreWebView2Environment> starting;
    /// <summary>True once the engine has passed its checks, false if no page may ever start.</summary>
    private readonly TaskCompletionSource<bool> engineReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>
    /// Browser processes that run. Closing the last page ends one, and the next page starts another, so a
    /// single "it has exited" would be true too early.
    /// </summary>
    private readonly HashSet<uint> browsers = [];
    /// <summary>Views that asked for a browser and went before they could say which.</summary>
    private int unknown;
    private TaskCompletionSource? quiet;
    private CoreWebView2Environment? environment;
    private Guid? open, shown, beside;
    private bool stopped, closing, ready;

    public WebEngine(ShellSetup setup)
    {
        this.setup = setup;
        // First, so that it works while the window is built and laid out.
        starting = StartEngine();
        nap.Tick += (_, _) =>
        {
            foreach (var tab in sleep.Due(Now)) _ = Sleep(tab);
            PlanSleep();
        };
    }

    // What the window gives and hears.

    /// <summary>Puts a new view in the window, and takes it out. Set before anything is opened.</summary>
    public Action<Guid, FrameworkElement> Place { get; set; } = (_, _) => { };
    public Action<Guid> Unplace { get; set; } = _ => { };
    /// <summary>Something about the engine as a whole. The flag is true for a problem.</summary>
    public event Action<string, bool>? Said;
    /// <summary>The first page has its rules and has been asked to load.</summary>
    public event Action? Ready;
    /// <summary>Every refusal, for the live checks. Includes the ones that are not shown twice.</summary>
    public event Action<Guid, Denied>? Denied;
    /// <summary>A page has started in this browser process.</summary>
    public event Action<uint>? Running;
    public int ExitCode { get; private set; }

    public CoreWebView2Environment? Environment => environment;
    public IEnumerable<WebView2> Views => pages.Values.Select(p => p.View).OfType<WebView2>();
    public WebView2? View(Guid tab) => pages.GetValueOrDefault(tab)?.View;
    public TabGate? Gate(Guid tab) => pages.GetValueOrDefault(tab)?.Gate;
    /// <summary>Ends when the tab's view has been asked to load, could not start, or has gone. Never fails.</summary>
    public Task Started(Guid tab) => pages.GetValueOrDefault(tab)?.Started.Task ?? Task.CompletedTask;

    // IEngine

    public bool Simulated => false;
    public Ability Abilities => Ability.Navigate | Ability.History | Ability.Reload | Ability.Mute | Ability.Suspend | Ability.Zoom | Ability.Split;
    /// <summary>The only one there is: a folder made for this run and removed on close.</summary>
    public Experience.ProfileContext Profile { get; } = new("temporary", "Temporary", true);
    public event Action<Guid, EngineReport>? Reported;
    public event Action<Guid, string>? Refused;
    public event Action<Guid>? Focused;

    public string? Refusal(string address) =>
        stopped ? Restart
        : Fixtures.Find(setup.Tabs, address) is null ? "Ordinary websites are off in this test version. Only its own local pages open."
        : null;

    public TimeSpan? SleepsAfter => sleep.After;

    public void Show(Guid? tab) => Show(tab, null);

    public void Show(Guid? first, Guid? second)
    {
        (shown, beside) = (first, second);
        ShowViews();
    }

    public void Open(Guid tab, string address)
    {
        if (closing) return;
        // Checked again here, whatever the chrome was told.
        if (stopped || Fixtures.Find(setup.Tabs, address) is not { } target)
        {
            Drop(tab);
            Reported?.Invoke(tab, new(PageState.Blocked, "", "", "", Notice: Refusal(address)));
            return;
        }
        if (pages.TryGetValue(tab, out var page) && page.Site == target.Site && page.Gate.State != GateState.Failed)
        {
            if (page.Asleep && page.Address == target.Page) { Wake(page); return; }
            if (page.Asleep) Try(page, core => { if (core.IsSuspended) core.Resume(); });
            page.Asleep = false;
            page.Address = target.Page;
            (page.Stopped, page.Why) = (false, null);
            if (page.Ruled is not null) Load(page);
            else Report(page); // its start goes on, to the new address
            return;
        }
        // Another site, or a page whose process ended: nothing of the old view is used again.
        Drop(tab);
        page = pages[tab] = new Page(tab, target.Site, target.Page);
        Report(page);
        _ = Start(page);
    }

    // The engine may refuse any of these: a history step is checked like every other navigation.
    public void Back(Guid tab) => Again(tab, core => core.GoBack());
    public void Forward(Guid tab) => Again(tab, core => core.GoForward());
    public void Reload(Guid tab)
    {
        if (!pages.TryGetValue(tab, out var page)) return;
        // A page that never showed has nothing to reload, or only the empty first page.
        if (page.Gate.State != GateState.Shown || page.Stopped || page.Asleep) Open(tab, page.Address);
        else Again(tab, core => core.Reload());
    }

    private void Again(Guid tab, Action<CoreWebView2> what)
    {
        if (pages.TryGetValue(tab, out var page)) (page.Stopped, page.Why) = (false, null);
        Ask(tab, what);
    }

    public void Stop(Guid tab)
    {
        if (!pages.TryGetValue(tab, out var page) || page.Gate.State != GateState.Loading) return;
        page.Stopped = true;
        Ask(tab, core => core.Stop());
        Report(page);
    }

    public void SetMuted(Guid tab, bool muted) => Ask(tab, core => core.IsMuted = muted);
    public void Suspend(Guid tab) => _ = Sleep(tab, asked: true);

    /// <summary>The engine keeps the size while the view lives. A new view starts at 100 %.</summary>
    public void Zoom(Guid tab, int step)
    {
        if (!pages.TryGetValue(tab, out var page) || page.View is not { } view || page.Asleep) return;
        Try(page, _ => view.ZoomFactor = step == 0 ? 1 : Math.Clamp(view.ZoomFactor * (step > 0 ? 1.1 : 1 / 1.1), 0.5, 3));
    }

    public void Close(Guid tab)
    {
        Drop(tab);
        PlanSleep();
    }

    /// <summary>
    /// Which tab the person is in, whether or not its page is showing: settings or a dialog may cover it. The
    /// open tab never sleeps by itself and is never unloaded.
    /// </summary>
    public void Opened(Guid tab)
    {
        if (open is { } before && before != tab && pages.TryGetValue(before, out var left) && !left.Asleep) sleep.Left(before, Now);
        open = tab;
        // Chosen while the engine is still suspending it: it stays awake, and Sleep resumes it.
        if (pages.TryGetValue(tab, out var page) && page.Dozing) page.Asleep = false;
        sleep.Settled(tab);
        PlanSleep();
    }

    // Starting

    private async Task<CoreWebView2Environment> StartEngine()
    {
        var options = new CoreWebView2EnvironmentOptions
        {
            AllowSingleSignOnUsingOSPrimaryAccount = false,
            AreBrowserExtensionsEnabled = false,
            ExclusiveUserDataFolderAccess = true,
        };
        return await CoreWebView2Environment.CreateAsync(null, setup.Session.UserData, options);
    }

    /// <summary>Check the engine that loaded, and let the pages that wait for it start. Once, when the window is up.</summary>
    public async Task Begin()
    {
        try
        {
            var engine = await starting;
            StartupMarks.Mark("engine");
            // The floor was checked against what was installed; check it again against what loaded,
            // since policy can choose another runtime.
            if (!RuntimeFloor.Accepts(engine.BrowserVersionString))
                throw new InvalidOperationException("the loaded runtime is below the floor");
            // The engine reports either the folder it was given or its own subfolder of it.
            var folder = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(engine.UserDataFolder));
            var expected = System.IO.Path.GetFullPath(setup.Session.UserData);
            if (!new[] { expected, System.IO.Path.Combine(expected, "EBWebView") }
                    .Contains(folder, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("the engine chose another data folder");
            engine.NewBrowserVersionAvailable += (_, _) =>
                Said?.Invoke("A newer WebView2 Runtime is installed. Restart Ridge to use it.", false);
            engine.BrowserProcessExited += (_, e) =>
            {
                // An unknown process: it was started by a view that went before it could say so.
                if (!browsers.Remove(e.BrowserProcessId)) unknown = 0;
                if (browsers.Count == 0 && unknown == 0) quiet?.TrySetResult();
            };
            environment = engine;
        }
        catch (Exception error)
        {
            if (!closing) Refuse(error);
            return;
        }
        engineReady.TrySetResult(true);
    }

    private async Task Start(Page page)
    {
        var applying = false;
        var counted = false;
        try
        {
            if (!await engineReady.Task || closing || stopped || page.Gone) return;
            nap.Dispatcher.VerifyAccess();
            var view = new WebView2
            {
                DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x11, 0x11, 0x13),
                AllowExternalDrop = false,
                Visibility = Visibility.Hidden,
            };
            AutomationProperties.SetName(view, $"{page.Site.Name} page");
            view.GotFocus += (_, _) => { if (!page.Gone) Focused?.Invoke(page.Id); };
            page.View = view;
            Place(page.Id, view);
            // Before the wait, not after: a window closed during it still has a browser to wait for, or its
            // data could be written again after the folder was removed.
            unknown++;
            counted = true;
            await view.EnsureCoreWebView2Async(environment).WaitAsync(StartDeadline);
            StartupMarks.Mark("controller0");
            var core = view.CoreWebView2;
            unknown = Math.Max(0, unknown - 1);
            counted = false;
            browsers.Add(core.BrowserProcessId);
            if (closing || stopped || page.Gone) return; // the view is already disposed
            applying = true;
            Running?.Invoke(core.BrowserProcessId);
            BrowserRules.KeepOpenOnPageClose(view);
            BrowserRules.Apply(core, page.Gate, setup.FixtureRoot, setup.LoopbackForTests,
                kind => Deny(page, kind), kind => Denied?.Invoke(page.Id, kind), () => Report(page), kind => Fail(page, kind));
            core.DocumentTitleChanged += (_, _) => Report(page);
            core.HistoryChanged += (_, _) => Report(page);
            core.IsMutedChanged += (_, _) => Report(page);
            core.IsDocumentPlayingAudioChanged += (_, _) => Report(page);
            applying = false;
            page.Ruled = core;
            if (page.Stopped) Report(page);
            else Load(page);
            StartupMarks.Mark("navigate0");
            if (page.Id != open) sleep.Left(page.Id, Now); // opened behind another tab
            PlanSleep();
            if (ready) return;
            ready = true;
            StartupMarks.Mark("ready");
            Ready?.Invoke();
        }
        catch (Exception error)
        {
            // Closed while starting. Its browser may still be coming up, so it stays counted, unless one is
            // known already: every page shares it.
            if (counted && browsers.Count > 0) unknown = Math.Max(0, unknown - 1);
            if (closing || page.Gone) return;
            if (counted) unknown = Math.Max(0, unknown - 1);
            // Missing rules, or a first page that cannot start, stop everything. Otherwise only this page.
            if (applying || !ready) Refuse(error);
            else
            {
                ExitCode = Program.BrowserFailed;
                page.Gate.Fail();
                page.Why = $"{page.Site.Name} could not start ({error.GetType().Name}).";
                Report(page);
            }
        }
        finally { page.Started.TrySetResult(); }
    }

    private void Load(Page page) => Try(page, core => core.Navigate(page.Address));

    // Sleeping

    private static TimeSpan Now => TimeSpan.FromMilliseconds(System.Environment.TickCount64);

    private void PlanSleep()
    {
        nap.Stop();
        if (closing || stopped || sleep.Wait(Now) is not { } wait) return;
        nap.Interval = wait > TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromSeconds(1);
        nap.Start();
    }

    /// <summary>
    /// Put a tab to sleep: its page stops, its memory can be reused, and nothing in it is lost. By itself this
    /// happens only to a tab that is not open and is silent; a tab the engine will not suspend waits again.
    /// </summary>
    /// <param name="tab">The tab.</param>
    /// <param name="asked">The person asked for it, so the open tab may sleep too.</param>
    /// <returns>Whether it is asleep.</returns>
    public async Task<bool> Sleep(Guid tab, bool asked = false)
    {
        sleep.Again(tab, Now);
        if (closing || stopped || !pages.TryGetValue(tab, out var page) || page.Ruled is not { } core) return false;
        if (page.Asleep) return true;
        if (!page.Gate.Visible || (!asked && OnScreen(tab))) return false;
        try
        {
            if (!asked && core.IsDocumentPlayingAudio) return false;
            // First, because the engine suspends only a view that is hidden.
            page.Asleep = page.Dozing = true;
            ShowViews();
            var suspended = await core.TrySuspendAsync();
            page.Dozing = false;
            if (closing || stopped || page.Gone) return false;
            if (!page.Asleep)
            {
                // Chosen while the engine was suspending it: it must not stay asleep on screen.
                if (core.IsSuspended) core.Resume();
                ShowViews();
                Report(page);
                return false;
            }
            page.Asleep = suspended;
            if (suspended) sleep.Settled(tab);
        }
        catch (Exception error) when (error is InvalidOperationException or COMException)
        {
            page.Asleep = page.Dozing = false; // a tab that stays awake costs memory only
        }
        if (page.Gone) return false;
        ShowViews();
        Report(page);
        if (asked && !page.Asleep) Refused?.Invoke(tab, $"{page.Site.Name} could not be put to sleep now.");
        return page.Asleep;
    }

    /// <summary>Its page is as it was, so it is not loaded again. Its address is checked again.</summary>
    private void Wake(Page page)
    {
        page.Asleep = false;
        Try(page, core =>
        {
            if (core.IsSuspended) core.Resume();
            page.Gate.SourceChanged(core.Source);
        });
        Report(page);
    }

    /// <summary>
    /// Give up a tab's page to free its memory; it is loaded again when the tab is chosen. An experiment that
    /// nothing in the application calls. See <see cref="Unloading"/> for what is never given up.
    /// </summary>
    /// <returns>Null when it was unloaded, otherwise why not.</returns>
    public Kept? Unload(Guid tab)
    {
        if (!pages.TryGetValue(tab, out var page) || page.Ruled is not { } core) return Kept.NotLoaded;
        bool? audible = null;
        var moved = true;
        try { (audible, moved) = (core.IsDocumentPlayingAudio, core.CanGoBack || core.CanGoForward); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
        // A page that was moved through has a history, which loading the address again would lose. Downloads
        // and permissions are always refused, and restorable pages have no fields, so those three are known.
        var facts = new PageFacts(OnScreen(tab), page.Gate.Visible, page.Site.Restorable && !moved,
            audible, Downloading: false, Asking: false, Edited: page.Site.Restorable ? false : null);
        if (Unloading.Reason(facts) is { } kept) return kept;
        Drop(tab);
        Reported?.Invoke(tab, new(PageState.Ready, "", "", "", Suspended: true));
        return null;
    }

    // What the pages do

    private void Deny(Page page, Denied kind)
    {
        if (page.Gone) return;
        var words = Refusals.Describe(page.Site.Name, kind);
        if (!page.Gate.Visible) page.Why = words;
        Refused?.Invoke(page.Id, words);
        Denied?.Invoke(page.Id, kind);
        Report(page);
    }

    private void Fail(Page page, CoreWebView2ProcessFailedKind kind)
    {
        if (page.Gone) return;
        switch (kind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                StopAll(Restart);
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessExited or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive
                or CoreWebView2ProcessFailedKind.FrameRenderProcessExited:
                // Nothing is reloaded by itself. When the person asks, the tab gets a new view.
                page.Gate.Fail();
                page.Why = "Its process ended. Nothing is loaded again until you ask.";
                sleep.Settled(page.Id);
                Report(page);
                break;
            default:
                Said?.Invoke($"Part of the browser engine stopped ({kind}). If pages look wrong, close Ridge and start it again.", true);
                break;
        }
    }

    /// <summary>The engine cannot be used safely: hide every page, start no more, and say so.</summary>
    private void Refuse(Exception error)
    {
        ExitCode = Program.BrowserFailed;
        // The type only: a message could contain a path.
        StopAll($"The browser engine could not start ({error.GetType().Name}). Close Ridge.");
    }

    private void StopAll(string words)
    {
        if (stopped) return;
        stopped = true;
        engineReady.TrySetResult(false);
        nap.Stop();
        foreach (var page in pages.Values)
        {
            page.Gate.Fail();
            page.Why = words;
        }
        ShowViews();
        foreach (var page in pages.Values.ToList()) Report(page);
        Said?.Invoke(words, true);
    }

    /// <summary>Say what a tab is now. Everything here comes from the engine and the gate, except the title.</summary>
    private void Report(Page page)
    {
        if (closing || page.Gone) return;
        ShowViews();
        var visible = page.Gate.Visible;
        var (title, back, forward, audible, muted) = ("", false, false, false, false);
        Try(page, core =>
        {
            (audible, muted) = (core.IsDocumentPlayingAudio, core.IsMuted);
            if (!visible) return;
            page.Address = core.Source;
            (title, back, forward) = (core.DocumentTitle, core.CanGoBack, core.CanGoForward);
        });
        var (state, notice) = page.Gate.State switch
        {
            GateState.Shown => (PageState.Ready, null),
            GateState.Failed => (PageState.Failed, page.Why),
            _ when page.Stopped => (PageState.Failed, "You stopped this page before it had loaded."),
            GateState.Loading => (PageState.Loading, null),
            _ => (PageState.Blocked, page.Why ?? page.Gate.Notice),
        };
        Reported?.Invoke(page.Id, new(state, visible ? page.Site.Host : "", visible ? page.Address : "", title,
            visible ? Trust.Local : Trust.None, back, forward, audible, muted, page.Asleep, notice));
    }

    /// <summary>
    /// The one place that shows or hides a view: the chrome wants it on screen, every rule is applied, and its
    /// gate allows it. The engine object is not read here, because after the engine stops it may be gone.
    /// </summary>
    private void ShowViews()
    {
        // Hide first, so that a page never covers one that is no longer wanted.
        foreach (var page in pages.Values)
            if (!MayShow(page) && page.View is { } hidden) hidden.Visibility = Visibility.Hidden;
        foreach (var page in pages.Values.Where(MayShow))
        {
            page.View!.Visibility = Visibility.Visible;
            StartupMarks.Mark("shown0");
        }
    }

    private bool MayShow(Page page) => (page.Id == shown || page.Id == beside) && !stopped && !page.Asleep && page.Ruled is not null && page.Gate.Visible;

    private bool OnScreen(Guid tab) => tab == open || tab == shown || tab == beside;

    private void Ask(Guid tab, Action<CoreWebView2> what)
    {
        if (pages.TryGetValue(tab, out var page) && !page.Asleep) Try(page, what);
    }

    /// <summary>After a process has ended, any call into its view may throw. Its failure is reported by the engine.</summary>
    private void Try(Page page, Action<CoreWebView2> what)
    {
        if (closing || page.Gone || page.Ruled is not { } core || page.Gate.State == GateState.Failed) return;
        try { what(core); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
    }

    /// <summary>Take a tab's view away. An unknown tab is fine.</summary>
    private void Drop(Guid tab)
    {
        sleep.Settled(tab);
        if (!pages.Remove(tab, out var page)) return;
        page.Gone = true;
        page.Started.TrySetResult();
        if (page.View is not { } view) return;
        view.Visibility = Visibility.Hidden;
        Unplace(tab);
        view.Dispose();
    }

    /// <summary>Close every view and wait a bounded time for each browser process to exit.</summary>
    /// <returns>Whether they have all gone.</returns>
    public async Task<bool> Shutdown(Action<string> mark)
    {
        closing = true;
        nap.Stop();
        engineReady.TrySetResult(false); // a page still waiting for the engine gives up
        quiet = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // The views are not asked whether they have an engine: after a crash that question can throw,
        // and the window would never close.
        foreach (var page in pages.Values)
        {
            page.Gone = true;
            page.Started.TrySetResult();
            page.View?.Dispose();
        }
        pages.Clear();
        mark("views");
        if (browsers.Count == 0 && unknown == 0) return true;
        return await Task.WhenAny(quiet.Task, Task.Delay(BrowserExitDeadline)) == quiet.Task;
    }
}
