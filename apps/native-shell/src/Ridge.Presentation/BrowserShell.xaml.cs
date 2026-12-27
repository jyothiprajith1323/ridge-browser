using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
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
    private Tab? watched;
    private string? waiting;
    private bool aside, settling;

    public ShellModel Shell { get; }
    /// <summary>Where the engine's web views go.</summary>
    public PageStage Stage => Pages;
    /// <summary>One element for every tab, visible while <see cref="ShellModel.ShowsPage"/> is true. The preview's sample page.</summary>
    public object? Page { get => PageHost.Content; set => PageHost.Content = value; }
    public Views.HomeView HomeScreen => HomePart;
    public Views.SettingsView SettingsScreen => SettingsPart;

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
        shell.Session.Changed += Settle;
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, _) => aside = Side.IsKeyboardFocusWithin), handledEventsToo: true);
        SizeChanged += (_, _) => shell.Narrow = ActualWidth / Scale < Wide;
        Loaded += (_, _) =>
        {
            if (Window.GetWindow(this) is not { } window) return;
            window.StateChanged += (_, _) => Bar.ShowMaximised(window.WindowState == WindowState.Maximized);
            Bar.ShowMaximised(window.WindowState == WindowState.Maximized);
            // On the window, not on this control: with nothing focused the keys go to the window only.
            window.PreviewKeyDown -= OnKeys;
            window.PreviewKeyDown += OnKeys;
        };
        OnSetting("");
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
        var larger = scale == 1 ? Transform.Identity : new ScaleTransform(scale, scale);
        Menus.Larger = larger;
        // Tooltips have their own window too. Their style asks for this.
        if (Application.Current is { } all) all.Resources["Larger"] = larger;
        foreach (var part in new FrameworkElement[] { Side, Bar, HomePart, StatePart, SettingsPart, LibraryPart, Over, StatusLine }) part.LayoutTransform = larger;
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
        if (e.PropertyName is nameof(ShellModel.Tab) or nameof(ShellModel.Surface) or nameof(ShellModel.ShowsPage) or nameof(ShellModel.ShowsState) or nameof(ShellModel.ShowsHome)) Settle();
        switch (e.PropertyName)
        {
            case nameof(ShellModel.Tab): Watch(); break;
            case nameof(ShellModel.ShowsPage): PageHost.Visibility = Shell.ShowsPage ? Visibility.Visible : Visibility.Hidden; break;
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
        // Before the engine is told to show it, and also while it loads: a view needs its place to start.
        Pages.Place(watched.Id);
        DrawState();
    }

    private void OnTab(object? sender, PropertyChangedEventArgs e)
    {
        DrawState();
        CommandManager.InvalidateRequerySuggested();
    }

    private void Refresh()
    {
        Grid.SetRow(StatusLine, Shell.Alert ? 1 : 3);
        StatusIcon.Kind = Shell.Alert ? "blocked" : "info";
        var ink = Shell.Alert ? "Alert" : "Muted";
        StatusIcon.SetResourceReference(Icon.ForegroundProperty, ink);
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, Shell.Alert ? "Alert" : "Ink");
    }

    private void DrawState()
    {
        var tab = Shell.Tab;
        if (tab.IsHome) return;
        var (glyph, title, text, retry) = tab switch
        {
            { Suspended: true } => ("asleep", "This tab is asleep", "It is using little memory. Waking it shows the page again, and some pages may have to load again.", "Wake tab"),
            { State: PageState.Blocked } => ("blocked", "This page is blocked", tab.Notice ?? "Ridge did not open it.", "Try again"),
            { State: PageState.Failed } => ("stopped", "This page stopped", tab.Notice ?? "Its process ended. Nothing is reloaded until you ask.", "Reload"),
            { State: PageState.Offline } => ("offline", "This page cannot be reached", tab.Notice ?? "The site did not answer.", "Try again"),
            _ => ("loading", "Loading", "Nothing is shown until the page has been checked.", ""),
        };
        StateGlyph.Glyph = glyph;
        StateGlyph.SetResourceReference(DotGlyph.ForegroundProperty, tab.Troubled && !tab.Suspended ? "Alert" : "Muted");
        StateTitle.Text = title;
        StateText.Text = text;
        StateHost.Text = tab.Host;
        StateRetry.Content = retry;
        StateClose.Margin = new(retry.Length > 0 ? 8 : 0, 0, 0, 0);
        StateRetry.Visibility = retry.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>An overlay takes the focus and gives it back to where it was.</summary>
    private void OnOverlay()
    {
        if (Shell.Overlay != Overlay.None && !Over.IsKeyboardFocusWithin && before is null)
            (before, place) = (Keyboard.FocusedElement, (Shell.Tab, Shell.Surface));
        // A form or a question: what is behind it stays visible and does nothing. The window buttons keep working.
        foreach (var part in new UIElement[] { HomePart, StatePart, SettingsPart, LibraryPart, StatusLine }) part.IsEnabled = !Shell.Asking;
        Bar.Usable = Side.Usable = !Shell.Asking;
        if (Shell.Overlay != Overlay.None) { Over.FocusFirst(); return; }
        SettingsPart.Again();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (Shell.Overlay != Overlay.None) return;
            var back = before;
            before = null;
            if (!Lost && Keyboard.FocusedElement is Visual now && !Over.IsAncestorOf(now)) return;
            // Cancelled: back to where it was. Used to go somewhere: to what is there.
            if (place != (Shell.Tab, Shell.Surface)) FocusContent();
            else if (back is UIElement { IsVisible: true, IsEnabled: true } there) there.Focus();
            // Settings draws its rows again, so the same button is found by its name.
            else if (Shell.Surface == Surface.Settings && back is DependencyObject gone) SettingsPart.Refocus(AutomationProperties.GetName(gone));
            else FocusContent();
        });
    }

    /// <summary>True when what had the focus is gone, hidden or switched off.</summary>
    private static bool Lost => Keyboard.FocusedElement is null or Window or UIElement { IsVisible: false } or UIElement { IsEnabled: false };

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
        else if (Shell.ShowsState && StateRetry.IsVisible) StateRetry.Focus();
        else if (Shell.ShowsPage && Pages.FocusPage()) { }
        else if (Shell.ShowsPage && PageHost.Content is UIElement page) page.Focus();
        else StateClose.Focus();
    }

    private void OnKeys(object sender, KeyEventArgs e)
    {
        if (e.IsRepeat && e.Key is Key.F6) return;
        // The next press is the new key for a command.
        if (SettingsPart.Recording) return;
        e.Handled = Handle(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
    }

    /// <summary>One key press. Also called for keys pressed inside the web view, which WPF does not see.</summary>
    public bool Handle(Key key, ModifierKeys held)
    {
        if (Shell.Asking && (key == Key.F6 || (held == ModifierKeys.Control && key is (>= Key.D1 and <= Key.D9) or (>= Key.NumPad1 and <= Key.NumPad9)))) return true;
        if (held == ModifierKeys.Control && key is >= Key.D1 and <= Key.D9) { Shell.Page(); Shell.Session.SelectNumber(key - Key.D0); return true; }
        if (held == ModifierKeys.Control && key is >= Key.NumPad1 and <= Key.NumPad9) { Shell.Page(); Shell.Session.SelectNumber(key - Key.NumPad0); return true; }
        if (key == Key.F6 && held is ModifierKeys.None or ModifierKeys.Shift && key == Key.F6) { NextRegion(held == ModifierKeys.Shift); return true; }
        if (key == Key.Escape && held == ModifierKeys.None)
        {
            // The address field and a group's name use Escape first, for their own text.
            if (Keyboard.FocusedElement is TextBox box && !Over.IsAncestorOf(box) && Side.IsAncestorOf(box)) return false;
            if (Bar.ClosePanel()) return true;
            var surface = Shell.Surface;
            if (Shell.Overlay == Overlay.None && Bar.Editing) { if (!Bar.Restore()) FocusContent(); return true; }
            if (!Shell.Leave()) return false;
            if (surface != Shell.Surface) FocusContent();
            return true;
        }
        if (Keys.Find(Shell.Settings.Keys, key, held) is not { } id) return false;
        var closing = id == "tab.close" && Side.IsKeyboardFocusWithin;
        Shell.Run(id);
        if (closing) Side.FocusTab();
        // What had the focus may be gone, so it goes to what is shown now. The address field asks for it itself.
        else if (id == "tab.close" || (id.StartsWith("view.", StringComparison.Ordinal) && id != "view.sidebar" && Shell.Overlay == Overlay.None))
            Dispatcher.BeginInvoke(DispatcherPriority.Input, FocusContent);
        return true;
    }

    /// <summary>Sidebar, toolbar, page, and round again.</summary>
    private void NextRegion(bool backwards)
    {
        var at = Side.IsKeyboardFocusWithin ? 0 : Bar.IsKeyboardFocusWithin ? 1 : 2;
        var next = (at + (backwards ? 2 : 1)) % 3;
        // Focus mode has no sidebar.
        if (next == 0 && !Side.IsVisible) next = backwards ? 2 : 1;
        switch (next)
        {
            case 0: Side.FocusTab(); break;
            case 1: Bar.FocusAddress(); break;
            default: FocusContent(); break;
        }
    }

    private void OnOffer(object sender, RoutedEventArgs e) { Shell.Run(Shell.Offer); FocusContent(); }
    private void OnDismiss(object sender, RoutedEventArgs e) { Shell.Say(""); FocusContent(); }

    private void Announce(string text)
    {
        if (!Shell.Alert) { Speak(text); return; }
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
