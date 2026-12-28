using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Ridge.Experience;
using Ridge.Presentation;
using Ridge.Shell.Policy;

namespace Ridge.Shell;

/// <summary>What the window is given. The application passes only its own packaged fixtures.</summary>
/// <remarks><paramref name="LoopbackForTests"/> lets the live harness's 127.0.0.1 servers answer their own
/// tabs. The application never sets it, so every request it makes is answered by the host.</remarks>
internal sealed record ShellSetup(
    Policy.Session Session, string Runtime, IReadOnlyList<FixtureTab> Tabs, string FixtureRoot, bool LoopbackForTests = false);

/// <summary>
/// Ridge's window: the chrome, the engine behind it, and an orderly start and end. It decides nothing about
/// pages; <see cref="WebEngine"/> does.
/// </summary>
internal sealed class ShellWindow : Window
{
    private static bool themed;
    private readonly ShellSetup setup;
    private readonly List<Tab> first = [];
    private readonly TextBlock strip;
    private readonly WindowChrome frame = new()
    {
        CaptionHeight = 48, ResizeBorderThickness = new(6), GlassFrameThickness = new(0), CornerRadius = new(0), UseAeroCaptionButtons = false,
    };
    private readonly PopupGuard popups;
    private bool closing;
    private bool closed;

    public ShellModel Shell { get; }
    public BrowserShell Chrome { get; }
    public WebEngine Pages { get; }

    public int ExitCode => Pages.ExitCode;
    /// <summary>Set when the data folder could not be removed; the next start tries again.</summary>
    public Keep? LeftBehind { get; private set; }

    public ShellWindow(ShellSetup setup)
    {
        this.setup = setup;
        // The engine starts first, so that it works while the window is built and laid out.
        Pages = new WebEngine(setup);
        if (!themed) Theme.Install(Application.Current);
        themed = true;

        Title = "Ridge test version";
        (Width, Height, MinWidth, MinHeight) = (1280, 800, 480, 360);
        FitScreen();
        WindowStyle = WindowStyle.None;
        (UseLayoutRounding, SnapsToDevicePixels) = (true, true);
        SetResourceReference(BackgroundProperty, "Bg");
        WindowChrome.SetWindowChrome(this, frame);
        SourceInitialized += (_, _) => System.Windows.Interop.HwndSource
            .FromHwnd(new System.Windows.Interop.WindowInteropHelper(this).Handle)!.AddHook(WorkArea.Hook);

        var workspaces = Experience.Session.Defaults().ToList();
        foreach (var site in setup.Tabs)
        {
            var tab = new Tab { Address = site.Page, Title = site.Name };
            first.Add(tab);
            workspaces[0].Tabs.Add(tab);
        }
        Shell = new ShellModel(new Experience.Session(workspaces), Pages, new SettingValues());
        Chrome = new BrowserShell(Shell);
        // The part to drag the window by is as tall as the top row, whatever the size of the interface.
        void Tall() => frame.CaptionHeight = 48 * double.Parse(Shell.Settings["accessibility.scale"], System.Globalization.CultureInfo.InvariantCulture) / 100;
        Shell.Settings.Changed += _ => Tall();
        Tall();
        Pages.Place = Chrome.Stage.Add;
        Pages.Unplace = Chrome.Stage.Remove;
        Pages.Said += (text, alert) => Shell.Say(text, alert);
        Pages.Denied += (tab, kind) => { if (first.FindIndex(t => t.Id == tab) is >= 0 and var index) Refused?.Invoke(index, kind); };
        Pages.Ready += () => Ready?.Invoke();
        popups = new PopupGuard(AbovePages);
        Pages.Running += popups.Watch;
        // Before the chrome opens the tab, so that the engine knows which one the person is in.
        Shell.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ShellModel.Tab)) Pages.Opened(Shell.Tab.Id); };

        strip = new TextBlock { Text = $"TEST VERSION: only its own local pages open, and nothing is saved when it closes. WebView2 {setup.Runtime}.", TextTrimming = TextTrimming.CharacterEllipsis };
        strip.SetResourceReference(StyleProperty, "Label");
        strip.SetResourceReference(TextBlock.ForegroundProperty, "Alert");
        var foot = new Border { Height = 24, BorderThickness = new(0, 1, 0, 0), Padding = new(16, 0, 16, 0), Child = strip };
        foot.SetResourceReference(Border.BackgroundProperty, "Bg");
        foot.SetResourceReference(Border.BorderBrushProperty, "Divider");
        DockPanel.SetDock(foot, Dock.Bottom);
        Content = new DockPanel { Children = { foot, Chrome } };

        StartupMarks.Mark("window");
        Pages.Opened(Shell.Tab.Id);
        // Not in this constructor: before the window runs there is no interface-thread context, so the page's start
        // would go on elsewhere. The first page waits for the engine; the others wait to be chosen.
        Loaded += (_, _) => _ = Dispatcher.BeginInvoke(async () =>
        {
            Shell.Wake();
            await Pages.Begin();
        });
        Closing += async (_, e) =>
        {
            if (closed) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            // The window goes at once and the cleanup follows, bounded. Neither Hide() nor Close() may be
            // called from inside the Closing handler itself.
            var close = new CloseMarks(() => ExitCode);
            await Dispatcher.Yield(DispatcherPriority.Normal);
            try
            {
                Hide();
                close.Mark("hidden");
                popups.Dispose();
                await Pages.Shutdown(close.Mark);
                close.Mark("browser");
                LeftBehind = setup.Session.Close();
                close.Mark("data");
            }
            finally
            {
                // Whatever went wrong, a window nobody can see must not keep the process alive.
                closed = true;
                close.Finished(programEnds: !setup.LoopbackForTests);
                _ = Dispatcher.BeginInvoke(Close);
            }
        };
    }

    /// <summary>The part of the window above the pages that are shown, in screen pixels. The origin is in it.</summary>
    private Policy.Box? AbovePages()
    {
        if (closing || !IsVisible || WindowState == WindowState.Minimized || !Chrome.IsLoaded) return null;
        var pages = Pages.Views.Where(view => view.IsVisible).Select(view => view.PointToScreen(new(0, 0)).Y).ToList();
        var bottom = pages.Count > 0 ? pages.Min() : Chrome.Stage.PointToScreen(new(0, 0)).Y;
        var (start, end) = (PointToScreen(new(0, 0)), PointToScreen(new(ActualWidth, 0)));
        return new Policy.Box((int)start.X, (int)start.Y, (int)end.X, (int)Math.Ceiling(bottom));
    }

    /// <summary>
    /// Start inside the screen's free area. On a small or scaled screen the preferred size would put the
    /// lowest line below the edge.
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

    // For the live checks and the benchmark, which name the tabs they gave by number.

    internal event Action<int, Denied>? Refused;
    internal event Action? Ready;
    internal IReadOnlyList<Tab> First => first;
    internal CoreWebView2Environment? Engine => Pages.Environment;
    /// <summary>Whether the engine's popups are kept off the origin.</summary>
    internal bool PopupsWatched => popups.Listening;
    /// <summary>The lowest line of the window.</summary>
    internal FrameworkElement Foot => strip;
    internal WebView2? View(int tab) => Pages.View(first[tab].Id);
    /// <summary>Whether a tab's gate is open. A tab that has not started has none.</summary>
    internal bool Passes(int tab) => Pages.Gate(first[tab].Id)?.Visible ?? false;
    internal void Select(int tab) => Shell.Pick(first[tab]);
    internal Task<bool> Sleep(int tab) => Pages.Sleep(first[tab].Id);
    internal Kept? Unload(int tab) => Pages.Unload(first[tab].Id);
    internal void CloseTab(int tab) => Shell.Close(first[tab]);

    /// <summary>Start a tab without choosing it.</summary>
    internal Task StartTab(int tab)
    {
        if (Pages.Gate(first[tab].Id) is null) Pages.Open(first[tab].Id, first[tab].Address);
        return Pages.Started(first[tab].Id);
    }
}
