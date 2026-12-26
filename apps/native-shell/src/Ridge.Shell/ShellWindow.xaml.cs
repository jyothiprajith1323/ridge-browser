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
    /// <summary>How long later tabs wait for the first to be shown before starting anyway.</summary>
    private static readonly TimeSpan FirstTabHeadStart = TimeSpan.FromSeconds(5);

    /// <summary>The shortest time between two spoken refusals.</summary>
    private static readonly TimeSpan AnnouncementPause = TimeSpan.FromSeconds(3);

    private readonly ShellSetup setup;
    private readonly AnnouncementPace pace = new();
    private readonly DispatcherTimer pause = new() { Interval = AnnouncementPause };
    private readonly List<TabGate> gates = [];
    private readonly List<WebView2> views = [];
    private readonly List<RadioButton> buttons = [];
    private CoreWebView2Environment? environment;
    private Task<CoreWebView2Environment>? starting;
    /// <summary>How many views have every rule applied. Only those are shown or hidden by a gate.</summary>
    private int ruled;
    private readonly TaskCompletionSource firstShown = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
    internal IReadOnlyList<WebView2> Views => views;
    internal CoreWebView2Environment? Engine => environment;

    public ShellWindow(ShellSetup setup)
    {
        this.setup = setup;
        message = $"WebView2 Runtime {setup.Runtime}. Temporary data is removed on close.";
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
        // A window without a system frame overhangs the screen edges when maximised.
        StateChanged += (_, _) => Frame.Margin = new Thickness(WindowState == WindowState.Maximized ? 7 : 0);
        PreviewKeyDown += Shortcuts;
        // The engine starts now, while the window is still being laid out. No view exists until
        // StartViews, and each view gets every rule before it loads anything.
        starting = StartEngine();
        StartupMarks.Mark("window");
        Loaded += async (_, _) => await StartViews();
        Closing += async (_, e) =>
        {
            if (closed) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            pause.Stop();
            await Shutdown();
            closed = true;
            // Close() may not be called from inside the Closing handler itself.
            _ = Dispatcher.BeginInvoke(Close);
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
        active = index;
        buttons[index].IsChecked = true;
        Update();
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

    private async Task StartViews()
    {
        try
        {
            environment = await starting!;
            StartupMarks.Mark("engine");
            // The floor was checked against what was installed; check it again against what loaded,
            // since policy can choose another runtime.
            if (!RuntimeFloor.Accepts(environment.BrowserVersionString))
                throw new InvalidOperationException("the loaded runtime is below the floor");
            // The engine reports either the folder it was given or its own subfolder of it.
            var folder = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(environment.UserDataFolder));
            var expected = System.IO.Path.GetFullPath(setup.Session.UserData);
            if (!new[] { expected, System.IO.Path.Combine(expected, "EBWebView") }
                    .Contains(folder, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException("the engine chose another data folder");
            environment.NewBrowserVersionAvailable += (_, _) =>
                Say("A newer WebView2 Runtime is installed. Restart Ridge to use it.");

            for (var i = 0; i < gates.Count; i++)
            {
                var index = i;
                var view = new WebView2
                {
                    DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x11, 0x11, 0x13),
                    AllowExternalDrop = false,
                };
                System.Windows.Automation.AutomationProperties.SetName(view, $"{setup.Tabs[i].Name} page");
                views.Add(view);
                ViewHost.Children.Add(view);
                // The control is shown, still blank, while its engine starts, then hidden until validated.
                await view.EnsureCoreWebView2Async(environment);
                StartupMarks.Mark($"controller{i}");
                view.Visibility = Visibility.Hidden;
                if (closing) return;
                BrowserRules.KeepOpenOnPageClose(view);
                BrowserRules.Apply(view.CoreWebView2, gates[i], setup.FixtureRoot, setup.LoopbackForTests,
                    kind => Deny(index, kind), kind => Refused?.Invoke(index, kind), Update, kind => Fail(index, kind));
                ruled = i + 1;
                view.CoreWebView2.Navigate(setup.Tabs[i].Page);
                StartupMarks.Mark($"navigate{i}");
                // The first tab is what the person sees. Later tabs wait, for a bounded time, so that
                // starting their engines does not compete with drawing it.
                if (i == 0 && gates.Count > 1)
                {
                    await Task.WhenAny(firstShown.Task, Task.Delay(FirstTabHeadStart));
                    if (closing) return;
                }
            }
            Update();
            StartupMarks.Mark("ready");
            Ready?.Invoke();
        }
        catch (Exception error)
        {
            if (closing) return; // closed while starting: the views are already disposed
            // The type only: a message could contain a path.
            ExitCode = Program.BrowserFailed;
            foreach (var gate in gates) gate.Fail();
            Say($"The browser engine could not start ({error.GetType().Name}). Close Ridge.", alert: true);
            Update();
        }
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
            foreach (var gate in gates) gate.Fail();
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

    private void Update()
    {
        if (Origin is null) return; // still building
        var gate = gates.Count > active ? gates[active] : null;
        // Every view whose rules are in place follows its gate. The engine object is not read here:
        // after the engine stops it may be gone, and the view must still be hidden.
        for (var i = 0; i < Math.Min(ruled, views.Count); i++)
            views[i].Visibility = i == active && gates[i].Visible ? Visibility.Visible : Visibility.Hidden;
        if (gates.Count > 0 && gates[0].Visible) { StartupMarks.Mark("shown0"); firstShown.TrySetResult(); }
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

    /// <summary>Close both views, wait a bounded time for the engine to exit, then remove its data.</summary>
    private async Task Shutdown()
    {
        var exited = new TaskCompletionSource();
        var waiting = environment is not null && views.Any(v => v.CoreWebView2 is not null);
        if (waiting) environment!.BrowserProcessExited += (_, _) => exited.TrySetResult();
        foreach (var view in views) view.Dispose();
        if (waiting) await Task.WhenAny(exited.Task, Task.Delay(BrowserExitDeadline));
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
