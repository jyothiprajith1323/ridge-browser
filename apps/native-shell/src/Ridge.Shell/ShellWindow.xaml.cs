using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Ridge.Shell.Policy;

namespace Ridge.Shell;

/// <summary>What the window is given. The application passes only its own packaged fixtures.</summary>
/// <remarks><paramref name="LoopbackForTests"/> lets the live harness's 127.0.0.1 servers answer their own
/// tabs. The application never sets it, so every request it makes is answered by the host.</remarks>
internal sealed record ShellSetup(
    Session Session, string Runtime, IReadOnlyList<FixtureTab> Tabs, string FixtureRoot, bool LoopbackForTests = false);

internal partial class ShellWindow : Window
{
    private static readonly TimeSpan BrowserExitDeadline = TimeSpan.FromSeconds(10);
    /// <summary>The shortest time between two spoken refusals.</summary>
    private static readonly TimeSpan AnnouncementPause = TimeSpan.FromSeconds(3);

    /// <summary>What a tab's view may show. A tab with no view, or whose start failed, is Hidden.</summary>
    private enum Stage
    {
        Hidden,
        /// <summary>Its engine is starting and has loaded nothing. Blank, and on screen only while selected.</summary>
        Blank,
        /// <summary>Every rule is applied, so the gate decides.</summary>
        Ruled,
    }

    private readonly ShellSetup setup;
    private readonly AnnouncementPace pace = new();
    private readonly DispatcherTimer pause = new() { Interval = AnnouncementPause };
    private readonly List<TabGate> gates = [];
    // One entry per tab. A view, and its start, are null until the tab is first selected.
    private readonly WebView2?[] views;
    private readonly Stage[] stages;
    private readonly TaskCompletionSource?[] starts;
    private readonly List<RadioButton> buttons = [];
    private readonly TabSleep sleep;
    /// <summary>Runs only while a tab is waiting to sleep, and once per wait: an idle window stays idle.</summary>
    private readonly DispatcherTimer nap = new();
    private CoreWebView2Environment? environment;
    private Task<CoreWebView2Environment>? starting;
    /// <summary>True once the engine has passed its checks, false if no tab may ever start.</summary>
    private readonly TaskCompletionSource<bool> engineReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource browserExited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>A view asked for its engine, so closing may have a browser process to wait for.</summary>
    private bool launched;
    /// <summary>The engine was refused or has gone. A new view would start it again, so none is made.</summary>
    private bool stopped;
    private bool ready;
    private int active;
    private bool closing;
    private bool closed;
    private string message;

    public int ExitCode { get; private set; }
    /// <summary>Set when the data folder could not be removed; the next start tries again.</summary>
    public Keep? LeftBehind { get; private set; }

    internal event Action<int, Denied>? Refused;
    internal event Action? Changed;
    internal event Action? Ready;
    /// <summary>How many times the status line was announced to screen readers.</summary>
    internal int Announcements { get; private set; }
    internal IReadOnlyList<TabGate> Gates => gates;
    /// <summary>Indexed by tab. Null until that tab has started.</summary>
    internal IReadOnlyList<WebView2?> Views => views;
    internal CoreWebView2Environment? Engine => environment;

    public ShellWindow(ShellSetup setup)
    {
        this.setup = setup;
        views = new WebView2?[setup.Tabs.Count];
        stages = new Stage[setup.Tabs.Count];
        starts = new TaskCompletionSource?[setup.Tabs.Count];
        message = $"WebView2 Runtime {setup.Runtime}. Temporary data is removed on close.";
        sleep = new TabSleep(setup.Tabs.Count, TabSleep.Default);
        // The engine starts first, so that it works while the window is built and laid out. No view
        // exists until its tab is selected, and each view gets every rule before it loads anything.
        starting = StartEngine();
        InitializeComponent();
        FitScreen();
        DrawWordmark();
        pause.Tick += (_, _) => { if (pace.PauseEnded()) Announce(); else pause.Stop(); };

        for (var i = 0; i < setup.Tabs.Count; i++)
        {
            var index = i;
            var button = new RadioButton
            {
                Content = setup.Tabs[i].Name, Style = (Style)FindResource("Tab"), GroupName = "tabs",
            };
            button.Checked += (_, _) => Select(index);
            buttons.Add(button);
            Tabs.Children.Add(button);
            gates.Add(new TabGate(setup.Tabs[i]));
        }

        Minimise.Click += (_, _) => WindowState = WindowState.Minimized;
        Maximise.Click += (_, _) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseWindow.Click += (_, _) => Close();
        SourceInitialized += (_, _) => System.Windows.Interop.HwndSource
            .FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)!.AddHook(WorkArea.Hook);
        PreviewKeyDown += Shortcuts;
        nap.Tick += (_, _) =>
        {
            foreach (var tab in sleep.Due(Now)) _ = Sleep(tab);
            PlanSleep();
        };
        StartupMarks.Mark("window");
        Loaded += async (_, _) => await StartViews();
        Closing += async (_, e) =>
        {
            if (closed) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            pause.Stop();
            nap.Stop();
            // The window goes at once and the cleanup follows, bounded as before. Neither Hide() nor Close()
            // may be called from inside the Closing handler itself.
            await Dispatcher.Yield(DispatcherPriority.Normal);
            try
            {
                Hide();
                await Shutdown();
            }
            finally
            {
                // Whatever went wrong, a window nobody can see must not keep the process alive.
                closed = true;
                _ = Dispatcher.BeginInvoke(Close);
            }
        };
        buttons[0].IsChecked = true;
        Update();
    }

    /// <summary>
    /// Start inside the screen's free area. On a small or scaled screen the preferred size would put the
    /// status line, which says what was blocked, below the edge.
    /// </summary>
    private void FitScreen()
    {
        var area = SystemParameters.WorkArea;
        MinWidth = Math.Min(MinWidth, area.Width);
        MinHeight = Math.Min(MinHeight, area.Height);
        Width = Math.Min(Width, area.Width);
        Height = Math.Min(Height, area.Height);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    internal void Select(int index)
    {
        if (active != index && starts[active] is not null) sleep.Left(active, Now);
        active = index;
        sleep.Settled(index);
        PlanSleep();
        buttons[index].IsChecked = true;
        Update(); // showing a sleeping view wakes it, with its page as it was
        // Until the engine is ready nothing starts here; StartViews starts whichever tab is selected then.
        if (environment is not null) _ = StartTab(index);
    }

    private static TimeSpan Now => TimeSpan.FromMilliseconds(Environment.TickCount64);

    private void PlanSleep()
    {
        nap.Stop();
        if (closing || stopped || sleep.Wait(Now) is not { } wait) return;
        nap.Interval = wait > TimeSpan.FromSeconds(1) ? wait : TimeSpan.FromSeconds(1);
        nap.Start();
    }

    /// <summary>
    /// Put a tab that is not on screen to sleep: its page stops, its memory can be reused, and nothing in it
    /// is lost. A page that is playing sound, or that the engine will not suspend, is tried again later.
    /// </summary>
    /// <returns>Whether it is asleep.</returns>
    internal async Task<bool> Sleep(int tab)
    {
        sleep.Again(tab, Now);
        if (closing || stopped || tab == active || stages[tab] != Stage.Ruled || !gates[tab].Visible) return false;
        try
        {
            if (views[tab]?.CoreWebView2 is not { } core || core.IsDocumentPlayingAudio) return false;
            if (!core.IsSuspended && !await core.TrySuspendAsync()) return false;
            if (closing || stopped) return false;
            // Chosen while the engine was suspending it: it must not stay asleep on screen.
            if (tab == active)
            {
                if (core.IsSuspended) core.Resume();
                return false;
            }
            sleep.Settled(tab);
            return true;
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false; // shown, closed or stopped meanwhile. A tab that stays awake costs memory only
        }
    }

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

    /// <summary>Check the engine that loaded, then start the selected tab. The others wait to be selected.</summary>
    private async Task StartViews()
    {
        try
        {
            var engine = await starting!;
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
                Say("A newer WebView2 Runtime is installed. Restart Ridge to use it.");
            engine.BrowserProcessExited += (_, _) => browserExited.TrySetResult();
            // Set only after the checks, because Select starts tabs as soon as it is there.
            environment = engine;
        }
        catch (Exception error)
        {
            if (!closing) Refuse(error);
            return;
        }
        engineReady.TrySetResult(true);
        await StartTab(active);
    }

    /// <summary>Start a tab's engine and load its page. Every call for one tab returns the same start.</summary>
    /// <remarks>The task never fails: a start that does is shown in the window. It ends early on close.</remarks>
    internal Task StartTab(int tab)
    {
        if (starts[tab] is { } begun) return begun.Task;
        // Recorded before anything runs, so a call made during the start cannot begin a second one.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        starts[tab] = start;
        _ = Start(tab, start);
        return start.Task;
    }

    private async Task Start(int tab, TaskCompletionSource done)
    {
        var applying = false;
        try
        {
            if (!await engineReady.Task || closing || stopped) return;
            var view = new WebView2
            {
                DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x11, 0x11, 0x13),
                AllowExternalDrop = false,
            };
            System.Windows.Automation.AutomationProperties.SetName(view, $"{setup.Tabs[tab].Name} page");
            views[tab] = view;
            // The control is shown, still blank, while its engine starts, then hidden until validated.
            // Visibility is settled before it joins the window: the earlier tab is hidden, and a tab that
            // is no longer selected never appears. ViewHost is the content cell, below the origin line.
            stages[tab] = Stage.Blank;
            ShowViews();
            ViewHost.Children.Add(view);
            // Before the wait, not after: a window closed during it still has a browser to wait for, or its
            // data could be written again after the folder was removed.
            launched = true;
            await view.EnsureCoreWebView2Async(environment);
            StartupMarks.Mark($"controller{tab}");
            if (closing) return; // the view is already disposed
            stages[tab] = Stage.Hidden;
            ShowViews();
            if (stopped) return;
            applying = true;
            BrowserRules.KeepOpenOnPageClose(view);
            BrowserRules.Apply(view.CoreWebView2, gates[tab], setup.FixtureRoot, setup.LoopbackForTests,
                kind => Deny(tab, kind), kind => Refused?.Invoke(tab, kind), Update, kind => Fail(tab, kind));
            applying = false;
            stages[tab] = Stage.Ruled;
            view.CoreWebView2.Navigate(setup.Tabs[tab].Page);
            StartupMarks.Mark($"navigate{tab}");
            Update();
            if (ready) return;
            ready = true;
            StartupMarks.Mark("ready");
            Ready?.Invoke();
        }
        catch (Exception error)
        {
            if (closing) return; // closed while starting: the views are already disposed
            stages[tab] = Stage.Hidden;
            // Missing rules, or a first tab that cannot start, stop everything. Otherwise only this tab
            // stops. Its view stays hidden, and is disposed with the others on close.
            if (applying || !ready) Refuse(error);
            else
            {
                ExitCode = Program.BrowserFailed;
                gates[tab].Fail();
                Say($"{setup.Tabs[tab].Name} could not start ({error.GetType().Name}). Close and start Ridge again.", alert: true);
                Update();
            }
        }
        finally { done.TrySetResult(); }
    }

    /// <summary>The engine cannot be used safely: hide every tab, start no more, and say so.</summary>
    private void Refuse(Exception error)
    {
        stopped = true;
        engineReady.TrySetResult(false);
        // The type only: a message could contain a path.
        ExitCode = Program.BrowserFailed;
        foreach (var gate in gates) gate.Fail();
        Say($"The browser engine could not start ({error.GetType().Name}). Close Ridge.", alert: true);
        Update();
    }

    private void Deny(int tab, Denied kind)
    {
        Show(Refusals.Describe(setup.Tabs[tab].Name, kind), alert: true);
        if (pace.Offer()) { Announce(); pause.Start(); }
        Refused?.Invoke(tab, kind);
    }

    private void Fail(int tab, CoreWebView2ProcessFailedKind kind)
    {
        if (kind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            stopped = true;
            foreach (var gate in gates) gate.Fail();
        }
        else if (kind is CoreWebView2ProcessFailedKind.RenderProcessExited
                 or CoreWebView2ProcessFailedKind.RenderProcessUnresponsive
                 or CoreWebView2ProcessFailedKind.FrameRenderProcessExited)
            gates[tab].Fail();
        // Nothing is reloaded. The person restarts the application.
        Say($"Part of the browser engine stopped ({kind}). Close and start Ridge again.", alert: true);
        Update();
    }

    /// <summary>Show and speak something the person must know now.</summary>
    private void Say(string text, bool alert = false)
    {
        Show(text, alert);
        Announce();
    }

    private void Show(string text, bool alert)
    {
        message = text;
        Status.Text = text;
        Status.Foreground = (Brush)FindResource(alert ? "Alert" : "Muted");
    }

    /// <summary>WPF marks a live region but never reports a change to it; the application has to.</summary>
    private void Announce()
    {
        if (closing) return;
        Announcements++;
        UIElementAutomationPeer.CreatePeerForElement(Status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>
    /// The one place that shows or hides a view. The engine object is not read here: after the engine
    /// stops it may be gone, and the view must still be hidden.
    /// </summary>
    private void ShowViews()
    {
        // Hide first, so that two views are never on screen together.
        for (var i = 0; i < views.Length; i++)
            if (!MayShow(i) && views[i] is { } view) view.Visibility = Visibility.Hidden;
        if (MayShow(active) && views[active] is { } shown) shown.Visibility = Visibility.Visible;
    }

    private bool MayShow(int tab) => tab == active && stages[tab] switch
    {
        Stage.Blank => !stopped, // a blank view must not cover the notice that everything stopped
        Stage.Ruled => gates[tab].Visible,
        _ => false,
    };

    private void Update()
    {
        // Still building, or closing: the window stays up while the engine exits, but its views are disposed.
        if (Origin is null || closing) return;
        var gate = gates.Count > active ? gates[active] : null;
        ShowViews();
        if (gates.Count > 0 && gates[0].Visible) StartupMarks.Mark("shown0");
        Origin.Text = gate?.Origin ?? TabGate.Blocked;
        Status.Text = message;
        Notice.Text = gate?.Notice ?? "";
        Changed?.Invoke();
    }

    private void Shortcuts(object sender, KeyEventArgs e)
    {
        if (gates.Count == 0) return;
        var back = Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift);
        if (!back && Keyboard.Modifiers != ModifierKeys.Control) return;
        int? wanted = e.Key switch
        {
            Key.Tab when back => (active + gates.Count - 1) % gates.Count,
            _ when back => null,
            Key.D1 or Key.NumPad1 => 0,
            Key.D2 or Key.NumPad2 => 1,
            Key.Tab => (active + 1) % gates.Count,
            _ => null,
        };
        if (wanted is null || wanted >= gates.Count) return;
        e.Handled = true;
        Select(wanted.Value);
    }

    /// <summary>Close every view, wait a bounded time for the engine to exit, then remove its data.</summary>
    private async Task Shutdown()
    {
        engineReady.TrySetResult(false); // a tab still waiting for the engine gives up
        // The views are not asked whether they have an engine: after a crash that question can throw,
        // and the window would never close.
        foreach (var view in views) view?.Dispose();
        if (launched) await Task.WhenAny(browserExited.Task, Task.Delay(BrowserExitDeadline));
        LeftBehind = setup.Session.Close();
    }

    private void DrawWordmark()
    {
        // The same 5 by 7 glyphs as the companion's wordmark.
        string[] letters =
        [
            "11110100011000111110101001001010001", // R
            "11111001000010000100001000010011111", // I
            "11110100011000110001100011000111110", // D
            "01110100011000010111100011000101110", // G
            "11111100001000011110100001000011111", // E
        ];
        const double pitch = 3.4;
        var ink = (Brush)FindResource("Ink");
        for (var letter = 0; letter < letters.Length; letter++)
            for (var cell = 0; cell < 35; cell++)
            {
                if (letters[letter][cell] != '1') continue;
                var dot = new Ellipse { Width = 2.8, Height = 2.8, Fill = ink };
                Canvas.SetLeft(dot, (letter * 6 + cell % 5) * pitch);
                Canvas.SetTop(dot, cell / 5 * pitch);
                Wordmark.Children.Add(dot);
            }
        var stop = new Ellipse { Width = 3.6, Height = 3.6, Fill = (Brush)FindResource("Red") };
        Canvas.SetLeft(stop, 30 * pitch);
        Canvas.SetTop(stop, 6 * pitch);
        Wordmark.Children.Add(stop);
        Wordmark.Width = 32 * pitch;
        Wordmark.Height = 7 * pitch;
    }
}
