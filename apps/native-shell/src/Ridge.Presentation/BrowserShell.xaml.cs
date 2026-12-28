using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ridge.Experience;
using Ridge.Presentation.Controls;

namespace Ridge.Presentation;

/// <summary>
/// The whole browser chrome. A host gives it a <see cref="ShellModel"/> and adds a web view for each tab to
/// <see cref="Stage"/>. The engine shows a view only when <see cref="IEngine.Show(Guid?)"/> and its own checks agree.
/// </summary>
public partial class BrowserShell : UserControl
{
    /// <summary>The narrowest window that has room for the open sidebar.</summary>
    private const double Wide = 900;
    /// <summary>The shortest time between two spoken refusals, so a page cannot flood a screen reader.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);

    private readonly DispatcherTimer quiet = new() { Interval = Pause };
    private IInputElement? before;
    private (Tab, Surface) place;
    private Tab? watched, looked;
    private string? waiting;
    private bool aside, settling;
    /// <summary>The page the focus went into last, until something of the chrome gets it.</summary>
    private Guid? inPage;
    private readonly HeldKey heldKey = new();
    /// <summary>Runs only while a command key is down.</summary>
    private readonly DispatcherTimer look = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };

    public ShellModel Shell { get; }
    /// <summary>Where the engine's web views go.</summary>
    public PageStage Stage => Pages;
    public Views.HomeView HomeScreen => HomePart;
    public Views.SettingsView SettingsScreen => SettingsPart;
    /// <summary>Asks the host for a picture for the home screen. Null when the host has no way to choose one.</summary>
    public Func<bool>? ChoosePicture { get; set { field = value; if (settings is not null) settings.ChoosePicture = value; } }

    // Built when they are first shown: a window that starts with a page needs none of them.
    private Views.HomeView? home;
    private Views.SettingsView? settings;
    private Views.LibraryView? library;
    private Views.Overlays? over;
    private Views.WidthBar? widths;
    private Views.HomeView HomePart => Late(ref home, nameof(ShellModel.ShowsHome), "Shown");
    private Views.SettingsView SettingsPart => Late(ref settings, nameof(ShellModel.Surface), "Is", "Settings");
    private Views.LibraryView LibraryPart => Late(ref library, nameof(ShellModel.Surface), "Is", "Bookmarks|Reading|History|Downloads|Closed");
    private Views.Overlays Over => Late(ref over);
    /// <summary>From back to front, which is also the order of Tab. The stage and the panes come before them.</summary>
    private static readonly Type[] Order = [typeof(Views.HomeView), typeof(Views.SettingsView), typeof(Views.LibraryView), typeof(Views.Overlays)];
    /// <summary>The interface size that is drawn now.</summary>
    private double? drawn;

    private T Late<T>(ref T? part, string shows = "", string converter = "", string? among = null) where T : FrameworkElement, new()
    {
        if (part is not null) return part;
        var made = part = new T();
        if (made is Views.SettingsView view) view.ChoosePicture = ChoosePicture;
        made.LayoutTransform = Menus.Larger;
        if (made is not Views.Overlays) made.IsEnabled = !Shell.Asking;
        // Given here and not only inherited, so that it is complete before it is on screen.
        Act.SetShell(made, Shell);
        made.DataContext = Shell;
        if (shows.Length > 0)
        {
            Motion.SetEnters(made, true);
            made.SetBinding(VisibilityProperty, new Binding(shows) { Converter = (IValueConverter)FindResource(converter), ConverterParameter = among });
        }
        var rank = Array.IndexOf(Order, typeof(T));
        Cell.Children.Insert(Cell.Children.Cast<UIElement>().Count(c => Array.IndexOf(Order, c.GetType()) < rank), made);
        return made;
    }

    /// <summary>Build what the model shows now, if it was never shown before.</summary>
    private void Build()
    {
        if (Shell.ShowsHome) _ = HomePart;
        else if (Shell.Surface == Surface.Settings) _ = SettingsPart;
        else if (Shell.Surface != Surface.Page) _ = LibraryPart;
        if (Shell.Overlay != Overlay.None) _ = Over;
    }

    /// <summary>The page widths, under the page. Built when they are first wanted.</summary>
    private void Widths()
    {
        if (widths is null)
        {
            if (!Shell.ShowsWidthBar) return;
            widths = new(Shell) { LayoutTransform = Menus.Larger };
            Act.SetShell(widths, Shell);
            Grid.SetRow(widths, 4);
            Main.Children.Add(widths);
        }
        widths.Show(PanesPart.For(new(Cell.ActualWidth, Cell.ActualHeight)).First);
    }

    public BrowserShell(ShellModel shell)
    {
        Shell = shell;
        InitializeComponent();
        Act.SetShell(this, shell);
        // First, so that the focus is noted before an overlay takes it.
        shell.PropertyChanged += OnShell;
        DataContext = shell;
        shell.Session.Changed += CommandManager.InvalidateRequerySuggested;
        shell.Settings.Changed += OnSetting;
        shell.Settings.Keys.Changed += CommandManager.InvalidateRequerySuggested;
        shell.Copier = text =>
        {
            // Another program can hold the clipboard.
            try { Clipboard.SetText(text); return true; }
            catch (System.Runtime.InteropServices.ExternalException) { return false; }
        };
        shell.AddressWanted += () => Dispatcher.BeginInvoke(DispatcherPriority.Input, Bar.FocusAddress);
        shell.Announced += Announce;
        quiet.Tick += (_, _) =>
        {
            quiet.Stop();
            if (waiting is { } text) { waiting = null; Speak(text); quiet.Start(); }
        };
        look.Tick += (_, _) =>
        {
            if (heldKey.Watched is { } key) heldKey.Look(IsDown((Key)key), Environment.TickCount64);
            if (heldKey.Watched is null) look.Stop();
        };
        shell.Session.Changed += Settle;
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) =>
        {
            aside = Side.IsKeyboardFocusWithin;
            if (e.NewFocus is not DependencyObject at || !IsPage(at)) inPage = null;
        }), handledEventsToo: true);
        shell.Engine.Focused += tab => (inPage, aside) = (tab, false);
        SizeChanged += (_, _) => shell.Narrow = ActualWidth / Scale < Wide;
        PanesPart.Connect(shell);
        Cell.SizeChanged += (_, _) => { Room(); Widths(); };
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is not { } window) return;
            window.StateChanged += (_, _) => Bar.ShowMaximised(window.WindowState == WindowState.Maximized);
            Bar.ShowMaximised(window.WindowState == WindowState.Maximized);
            // On the window, not on this control: with nothing focused the keys go to the window only.
            window.PreviewKeyDown -= OnKeys;
            window.PreviewKeyDown += OnKeys;
            window.PreviewKeyUp -= OnKeyUp;
            window.PreviewKeyUp += OnKeyUp;
            window.Deactivated -= OnAway;
            window.Deactivated += OnAway;
        };
        OnSetting("");
        Build();
        Arrange();
        Watch();
        Refresh();
    }

    private double Scale => double.Parse(Shell.Settings["accessibility.scale"], System.Globalization.CultureInfo.InvariantCulture) / 100;

    private void OnSetting(string key)
    {
        Theme.MotionWanted = Shell.Settings["accessibility.motion"] == "system";
        if (Application.Current is { } app) Theme.Density(app, Shell.Settings["appearance.density"] == "compact");
        // The page is a separate native window with its own zoom, so only the chrome is scaled.
        var scale = Scale;
        if (scale != drawn)
        {
            drawn = scale;
            var larger = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
            Menus.Larger = larger;
            // Tooltips have their own window too. Their style asks for this. Writing it makes WPF look up every style again.
            if (Application.Current is { } all) all.Resources["Larger"] = larger;
            foreach (var part in new FrameworkElement?[] { Side, Bar, home, settings, library, over, StatusLine, widths }) if (part is not null) part.LayoutTransform = larger;
            PanesPart.Scale = scale;
        }
        Room();
        if (ActualWidth > 0) Shell.Narrow = ActualWidth / scale < Wide;
    }

    /// <summary>
    /// Tabs beside the page or above it. The window's own buttons are always in the top row, so they move with
    /// it, also when focus mode takes the tabs away.
    /// </summary>
    private void Arrange()
    {
        var across = Shell.Across;
        Side.Visibility = Shell.Focus ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRowSpan(Side, across ? 1 : 2);
        Grid.SetColumnSpan(Side, across ? 2 : 1);
        Grid.SetRow(Main, across ? 1 : 0);
        Grid.SetRowSpan(Main, across ? 1 : 2);
        Grid.SetColumn(Main, across ? 0 : 1);
        Grid.SetColumnSpan(Main, across ? 2 : 1);
        Bar.GiveCaptions(across && !Shell.Focus ? Side.End : null);
    }

    private void OnShell(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellModel.Tab) or nameof(ShellModel.Surface) or nameof(ShellModel.ShowsPage) or nameof(ShellModel.ShowsState) or nameof(ShellModel.ShowsHome)
            or nameof(ShellModel.Focus) or nameof(ShellModel.Across) or nameof(ShellModel.Rail)) Settle();
        if (e.PropertyName is nameof(ShellModel.Tab) or nameof(ShellModel.Surface) or nameof(ShellModel.ShowsHome)) Build();
        switch (e.PropertyName)
        {
            case nameof(ShellModel.Tab): Watch(); break;
            case nameof(ShellModel.Second):
                Place();
                if (Shell.Peek is { } opened && opened != looked) Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusContent);
                looked = Shell.Peek;
                break;
            case nameof(ShellModel.PageWidth): Place(); Widths(); break;
            case nameof(ShellModel.ShowsWidthBar): Widths(); break;
            case nameof(ShellModel.ShowsPage) or nameof(ShellModel.ShowsState) or nameof(ShellModel.Surface): PanesPart.Refresh(); break;
            case nameof(ShellModel.Alert) or nameof(ShellModel.Status): Refresh(); break;
            case nameof(ShellModel.Overlay): OnOverlay(); break;
            // Only the tabs go: the toolbar holds the origin, which stays in view.
            case nameof(ShellModel.Focus) or nameof(ShellModel.Across): Arrange(); break;
        }
        CommandManager.InvalidateRequerySuggested();
    }

    private void Watch()
    {
        if (watched is not null) watched.PropertyChanged -= OnTab;
        watched = Shell.Tab;
        watched.PropertyChanged += OnTab;
        Place();
    }

    /// <summary>
    /// Give the open pages their places: before the engine is told to show them, and also while they load, because
    /// a view needs its place to start.
    /// </summary>
    private void Place()
    {
        PanesPart.Refresh();
        Pages.Place(Shell.First.Id, Shell.Second?.Id, PanesPart.For);
    }

    private void Room()
    {
        if (Cell.ActualWidth > 0) Shell.Fits = PaneLayout.Fits(Cell.ActualWidth, Scale);
    }

    private void OnTab(object? sender, PropertyChangedEventArgs e)
    {
        CommandManager.InvalidateRequerySuggested();
    }

    private void Refresh()
    {
        Grid.SetRow(StatusLine, Shell.Alert ? 1 : 3);
        StatusIcon.Kind = Shell.Alert ? "blocked" : "info";
        // A refusal that waits to be spoken is out of date when its message is gone.
        if (!Shell.Alert) waiting = null;
        var ink = Shell.Alert ? "Alert" : "Muted";
        StatusIcon.SetResourceReference(Icon.ForegroundProperty, ink);
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, Shell.Alert ? "Alert" : "Ink");
    }

    /// <summary>An overlay takes the focus and gives it back to where it was.</summary>
    private void OnOverlay()
    {
        if (Shell.Overlay != Overlay.None && over?.IsKeyboardFocusWithin != true && before is null)
            (before, place) = (Keyboard.FocusedElement, (Shell.Tab, Shell.Surface));
        // A form or a question: what is behind it stays visible and does nothing. The window buttons keep working.
        foreach (var part in new UIElement?[] { home, PanesPart, settings, library, StatusLine, widths }) if (part is not null) part.IsEnabled = !Shell.Asking;
        Bar.Usable = Side.Usable = !Shell.Asking;
        if (Shell.Overlay != Overlay.None) { Over.FocusFirst(); return; }
        settings?.Again();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (Shell.Overlay != Overlay.None) return;
            var back = before;
            before = null;
            if (!Lost && Keyboard.FocusedElement is Visual now && over?.IsAncestorOf(now) != true) return;
            // Cancelled: back to where it was. Used to go somewhere: to what is there.
            if (place != (Shell.Tab, Shell.Surface)) FocusContent();
            else if (back is UIElement { IsVisible: true, IsEnabled: true } there) there.Focus();
            // Settings draws its rows again, so the same button is found by its name.
            else if (Shell.Surface == Surface.Settings && back is DependencyObject gone) SettingsPart.Refocus(AutomationProperties.GetName(gone));
            else FocusContent();
        });
    }

    /// <summary>True when what had the focus is gone, hidden or switched off.</summary>
    private bool Lost => !InPage && Keyboard.FocusedElement is null or Window or UIElement { IsVisible: false } or UIElement { IsEnabled: false };

    /// <summary>
    /// True while a page that is on screen has the focus. WPF may not know: it can say that nothing has it. Taking
    /// the focus then would pull it from under someone who is typing.
    /// </summary>
    private bool InPage => new[] { Shell.First, Shell.Second }.Any(tab => tab is not null && Shell.ShowsPageOf(tab) && (tab.Id == inPage || Pages.Holds(tab.Id)));

    private bool IsPage(DependencyObject at) => at is Visual visual && at != Pages && Pages.IsAncestorOf(visual);

    /// <summary>
    /// After any change: when what had the focus is gone, it goes to the nearest row in the sidebar or to what
    /// the page area shows now. It never takes the focus from something that still has it.
    /// </summary>
    private void Settle()
    {
        if (settling) return;
        settling = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            settling = false;
            if (Window.GetWindow(this) is not { IsActive: true } || Shell.Overlay != Overlay.None || !Lost) return;
            if (aside && Side.IsVisible) Side.FocusNear(); else FocusContent();
        });
    }

    private void FocusContent()
    {
        if (Shell.Overlay != Overlay.None) Over.FocusFirst();
        else if (Shell.Surface == Surface.Settings) SettingsPart.FocusFirst();
        else if (Shell.Surface != Surface.Page) LibraryPart.FocusFirst();
        else if (Shell.ShowsHome) HomePart.FocusFirst();
        else FocusPane(Shell.Peek ?? Shell.Tab);
    }

    private void FocusPane(Tab tab)
    {
        if (!Shell.ShowsPageOf(tab)) PanesPart.FocusState(tab);
        else if (Pages.FocusPage(tab.Id)) inPage = tab.Id;
    }

    private void OnKeys(object sender, KeyEventArgs e)
    {
        // The next press is the new key for a command.
        if (settings?.Recording == true) return;
        var (key, held) = (e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
        // Before asking where it comes from: the command can have moved the focus into a page or out of one, and a page
        // never says that a key repeats.
        var now = Environment.TickCount64;
        if (heldKey.Again((int)key, (int)held, now, IsDown(key))) { e.Handled = true; return; }
        // A key that is held down would close or open one tab after another. Only moving along goes on.
        if (e.IsRepeat && (key == Key.F6 || (Keys.Find(Shell.Settings.Keys, key, held) is { } again && !Repeats.Contains(again)))) { e.Handled = true; return; }
        var inside = e.OriginalSource is DependencyObject from && IsPage(from);
        if (inside && !Wants(key, held)) return;
        // Noted before the command runs, which can take long and move the focus.
        var command = Keys.Find(Shell.Settings.Keys, key, held);
        var once = command is null ? inside || key is Key.F6 or Key.Escape : !Repeats.Contains(command);
        if (once)
        {
            heldKey.Press((int)key, (int)held, now, IsDown(key));
            look.Start();
        }
        if (!inside)
        {
            e.Handled = Handle(key, held);
            // Escape that was for a text field is not ours.
            if (once && !e.Handled) heldKey.Forget();
            return;
        }
        // The view waits for this answer, and a command can close that very view. So: answer now, act after.
        e.Handled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Handle(key, held));
    }

    private void OnKeyUp(object sender, KeyEventArgs e) => heldKey.Release((int)(e.Key == Key.System ? e.SystemKey : e.Key));

    private void OnAway(object? sender, EventArgs e) => heldKey.Forget();

    /// <summary>The key itself, now. WPF only knows what its own windows heard, and a page is another program's window.</summary>
    private static bool IsDown(Key key) => GetAsyncKeyState(KeyInterop.VirtualKeyFromKey(key)) < 0;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    private static extern short GetAsyncKeyState(int key);

    private static readonly HashSet<string> Repeats = ["tab.next", "tab.previous", "tab.up", "tab.down", "workspace.next", "workspace.previous", "page.larger", "page.smaller"];

    /// <summary>
    /// Whether a key pressed inside a page is for the chrome. Escape is the page's own, for its dialogs and menus,
    /// unless something of the chrome is open over or beside it.
    /// </summary>
    private bool Wants(Key key, ModifierKeys held) =>
        key == Key.Escape && held == ModifierKeys.None ? Shell.Overlay != Overlay.None || Shell.Surface != Surface.Page || Shell.Peek is not null || Bar.PanelOpen
        : (key == Key.F6 && (held is ModifierKeys.None or ModifierKeys.Shift))
            || (held == ModifierKeys.Control && (key is (>= Key.D1 and <= Key.D9) or (>= Key.NumPad1 and <= Key.NumPad9)))
            || Keys.Find(Shell.Settings.Keys, key, held) is not null;

    /// <summary>One key press. The window's own handler is the only way in: a web view raises its keys there too.</summary>
    internal bool Handle(Key key, ModifierKeys held)
    {
        if (Shell.Asking && (key == Key.F6 || (held == ModifierKeys.Control && key is (>= Key.D1 and <= Key.D9) or (>= Key.NumPad1 and <= Key.NumPad9)))) return true;
        if (held == ModifierKeys.Control && key is >= Key.D1 and <= Key.D9) { Shell.Page(); Shell.Session.SelectNumber(key - Key.D0); return true; }
        if (held == ModifierKeys.Control && key is >= Key.NumPad1 and <= Key.NumPad9) { Shell.Page(); Shell.Session.SelectNumber(key - Key.NumPad0); return true; }
        if (key == Key.F6 && held is ModifierKeys.None or ModifierKeys.Shift && key == Key.F6) { NextRegion(held == ModifierKeys.Shift); return true; }
        if (key == Key.Escape && held == ModifierKeys.None)
        {
            // The address field and a group's name use Escape first, for their own text.
            if (Keyboard.FocusedElement is TextBox box && over?.IsAncestorOf(box) != true && Side.IsAncestorOf(box)) return false;
            if (Bar.ClosePanel()) return true;
            var (surface, peek) = (Shell.Surface, Shell.Peek);
            if (Shell.Overlay == Overlay.None && Bar.Editing) { if (!Bar.Restore()) FocusContent(); return true; }
            if (!Shell.Leave()) return false;
            if (surface != Shell.Surface || peek != Shell.Peek) FocusContent();
            return true;
        }
        if (Keys.Find(Shell.Settings.Keys, key, held) is not { } id) return false;
        var closing = id == "tab.close" && Side.IsKeyboardFocusWithin;
        Shell.Run(id);
        if (closing) Side.FocusTab();
        // What had the focus may be gone, so it goes to what is shown now. The address field asks for it itself.
        else if (id == "tab.close" || ((id.StartsWith("view.", StringComparison.Ordinal) || id.StartsWith("split.", StringComparison.Ordinal) || id.StartsWith("peek.", StringComparison.Ordinal)) && id is not ("view.sidebar" or "view.palette") && Shell.Overlay == Overlay.None))
            Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusContent);
        return true;
    }

    /// <summary>Sidebar, toolbar, page, the second page or the page widths when there are any, and round again.</summary>
    private void NextRegion(bool backwards)
    {
        var second = Shell.Surface == Surface.Page ? Shell.Second : null;
        var count = second is null ? 3 : 4;
        var inSecond = second is not null && (Shell.Split ? Shell.Tab == second : PanesPart.Holds(second) || Pages.Holds(second.Id));
        // The page widths stand under a single page, so they take the place of the second one.
        var under = second is null && widths is { IsVisible: true };
        if (under) count = 4;
        var at = Side.IsKeyboardFocusWithin ? 0 : Bar.IsKeyboardFocusWithin ? 1 : inSecond || (under && widths!.IsKeyboardFocusWithin) ? 3 : 2;
        var next = (at + (backwards ? count - 1 : 1)) % count;
        // Focus mode has no sidebar.
        if (next == 0 && !Side.IsVisible) next = backwards ? count - 1 : 1;
        switch (next)
        {
            case 0: Side.FocusTab(); break;
            case 1: Bar.FocusAddress(); break;
            case 2 when second is not null: Shell.Enter(Shell.First); FocusPane(Shell.First); break;
            case 3 when under: widths!.FocusFirst(); break;
            case 3: Shell.Enter(second!); FocusPane(second!); break;
            default: FocusContent(); break;
        }
    }

    private void OnOffer(object sender, RoutedEventArgs e) { Shell.Run(Shell.Offer); FocusContent(); }
    private void OnDismiss(object sender, RoutedEventArgs e) { Shell.Say(""); FocusContent(); }

    private void Announce(string text)
    {
        if (!Shell.Alert) { waiting = null; Speak(text); return; }
        if (quiet.IsEnabled) { waiting = text; return; }
        Speak(text);
        quiet.Start();
    }

    /// <summary>How often something was given to a screen reader. The live checks count it during a flood of refusals.</summary>
    public int Spoken { get; private set; }

    private void Speak(string text)
    {
        Spoken++;
        UIElementAutomationPeer.CreatePeerForElement(this)?.RaiseNotificationEvent(
            Shell.Alert ? AutomationNotificationKind.ActionAborted : AutomationNotificationKind.ActionCompleted,
            AutomationNotificationProcessing.ImportantMostRecent, text, "ridge.status");
    }
}
