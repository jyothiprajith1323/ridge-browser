using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ridge.Experience;
using Ridge.Presentation.Controls;

namespace Ridge.Presentation.Views;

/// <summary>Navigation, the address field, and the window's own buttons.</summary>
public partial class TopBar : UserControl
{
    private ShellModel? shell;
    private Tab? watched;
    private UIElement? opener;
    private bool tiny;

    public TopBar()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            shell = e.NewValue as ShellModel;
            if (shell is null) return;
            shell.PropertyChanged += OnShell;
            Watch();
        };
        // A column sized to its content would let a long site run out at its end. With a limit it is cut at its start.
        // The text field gives the limit: it scrolls, so its own width never depends on what is in it.
        Address.SizeChanged += (_, _) => Site.MaxWidth = Math.Max(0, Address.ActualWidth - 8);
        SizeChanged += (_, _) =>
        {
            var small = ActualWidth < 760;
            // The site matters more than the buttons: back, forward and reload go into the menu before it gets too narrow.
            tiny = ActualWidth < 480;
            Go.Visibility = tiny ? Visibility.Collapsed : Visibility.Visible;
            Tools.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
            MoreButton.Visibility = small ? Visibility.Visible : Visibility.Collapsed;
            OriginWord.Visibility = ActualWidth < 620 ? Visibility.Collapsed : Visibility.Visible;
            // The name of the site needs this room more than the button does. Saving is then in the More menu.
            foreach (var caption in Captions.Children.OfType<Button>()) caption.Width = tiny ? 40 : 46;
            OfferSave();
            Centre();
        };
        Side.SizeChanged += (_, _) => Centre();
        Captions.SizeChanged += (_, _) => Centre();
    }

    private void OfferSave() => SaveButton.Visibility = tiny ? Visibility.Collapsed : OriginButton.Visibility;

    /// <summary>There is more on the right of the field than on its left. In a wide window it still sits over the middle of the page.</summary>
    private void Centre()
    {
        var right = Side.ActualWidth + Side.Margin.Right + (Captions.Parent == Whole ? Captions.ActualWidth : 0);
        var extra = right - Go.ActualWidth - 8;
        var room = ActualWidth - right - Go.ActualWidth - 8 - Box.MaxWidth - 16;
        Box.Margin = new(8 + Math.Clamp(extra, 0, Math.Max(0, room)), 0, 8, 0);
    }

    /// <summary>Lend the window's own buttons to the row above, or take them back with null.</summary>
    internal void GiveCaptions(Decorator? to)
    {
        if (Captions.Parent == (to as object ?? Whole)) return;
        if (Captions.Parent is Decorator holder) holder.Child = null; else Whole.Children.Remove(Captions);
        if (to is not null) to.Child = Captions; else Whole.Children.Add(Captions);
        Centre();
    }

    private void OnShell(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellModel.Tab)) Watch();
        else if (e.PropertyName == nameof(ShellModel.Surface)) { Draw(); MarkLists(); }
    }

    private void Watch()
    {
        if (watched is not null) watched.PropertyChanged -= OnTab;
        watched = shell!.Tab;
        watched.PropertyChanged += OnTab;
        Refresh();
        Draw();
    }

    private void OnTab(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(Tab.Address) && !Address.IsKeyboardFocused) Refresh();
        Draw();
    }

    /// <summary>The word and picture for what the engine reported. A word as well, so colour is never the only sign.</summary>
    internal static (string Icon, string Word, bool Alert) Describe(Tab tab) => tab switch
    {
        { Suspended: true } => ("asleep", "Asleep", false),
        { State: PageState.Blocked } => ("blocked", "Blocked", true),
        { State: PageState.Failed } => ("warning", "Stopped", true),
        { State: PageState.Offline } => ("offline", "Not reachable", true),
        { State: PageState.Loading or PageState.NotStarted } => ("info", "Checking", false),
        { Trust: Trust.Local } => ("local", "Local page", false),
        { Trust: Trust.Secure } => ("lock", "Secure", false),
        _ => ("warning", "Not secure", true),
    };

    private void Draw()
    {
        if (watched is null) return;
        // Settings or a list covers the page, so the page's origin would describe something that is not on screen.
        if (shell!.Surface != Surface.Page)
        {
            OriginButton.Visibility = Visibility.Collapsed;
            OfferSave();
            Site.Text = shell.Surface switch { Surface.Reading => "Reading list", Surface.Closed => "Recently closed", var s => s.ToString() };
            Site.SetResourceReference(HostText.ForegroundProperty, "Ink");
            Rest.Text = ", part of Ridge";
            Resting.Visibility = Address.IsKeyboardFocused ? Visibility.Collapsed : Visibility.Visible;
            return;
        }
        var (icon, word, alert) = Describe(watched);
        OriginIcon.Kind = icon;
        OriginWord.Text = word;
        OriginButton.SetResourceReference(ForegroundProperty, alert ? "Alert" : "Ink");
        AutomationProperties.SetName(OriginButton, $"Site information: {word}{(watched.Origin.Length > 0 ? ", " + watched.Origin : "")}");
        OriginButton.ToolTip = watched.Origin.Length > 0 ? $"{word}: {watched.Origin}" : word;
        // The engine's origin when there is one. Before that, the address that was asked for: quieter while it is checked.
        var known = watched.Origin.Length > 0;
        Site.Text = known ? watched.Origin : watched.Host;
        Site.SetResourceReference(HostText.ForegroundProperty, known || watched.Troubled ? "Ink" : "Muted");
        Rest.Text = watched.Path == "/" ? "" : watched.Path;
        OriginButton.Visibility = watched.IsHome ? Visibility.Collapsed : Visibility.Visible;
        OfferSave();
        Resting.Visibility = watched.IsHome || Address.IsKeyboardFocused ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// False while a form or a question needs an answer. The origin keeps its full strength, and the window's
    /// own buttons keep working.
    /// </summary>
    internal bool Usable
    {
        get => Go.IsEnabled;
        set => Go.IsEnabled = Side.IsEnabled = Box.IsHitTestVisible = Address.Focusable = OriginButton.Focusable = SaveButton.Focusable = value;
    }

    private void Refresh() => Address.Text = watched?.Address ?? "";

    internal void FocusAddress()
    {
        Address.Focus();
        Address.SelectAll();
    }

    private void OnEdit(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Thicker as well: in a contrast theme both colours are the same.
        (Box.BorderThickness, Box.Padding) = (new(2), new(0));
        Box.SetResourceReference(Border.BorderBrushProperty, "Ink");
        Draw();
        Address.SelectAll();
    }

    private void OnDone(object sender, KeyboardFocusChangedEventArgs e)
    {
        (Box.BorderThickness, Box.Padding) = (new(1), new(1));
        Box.SetResourceReference(Border.BorderBrushProperty, "Edge");
        // Text that was refused stays only while it is being corrected.
        if (watched?.IsHome == false) Refresh();
        Draw();
    }

    /// <summary>The first click selects everything; the next ones place the caret.</summary>
    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        if (Address.IsKeyboardFocusWithin) return;
        e.Handled = true;
        Address.Focus();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (shell!.Go(Address.Text)) Keyboard.ClearFocus();
        }
    }

    internal bool Editing => Address.IsKeyboardFocused;

    /// <summary>Put the tab's address back. False when it was not changed, so that Escape leaves the field.</summary>
    internal bool Restore()
    {
        if (Address.Text == (watched?.Address ?? "")) return false;
        Refresh();
        Address.SelectAll();
        return true;
    }

    // Panels

    private void Open(FrameworkElement content, UIElement from)
    {
        // From the More menu the button itself is not on screen.
        opener = from.IsVisible ? from : MoreButton;
        content.DataContext = shell;
        content.LayoutTransform = Menus.Larger;
        Panel.Child = content;
        Panel.PlacementTarget = opener;
        Panel.IsOpen = true;
        content.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }

    internal bool PanelOpen => Panel.IsOpen;

    /// <summary>False when no panel was open.</summary>
    internal bool ClosePanel()
    {
        if (!Panel.IsOpen) return false;
        Panel.IsOpen = false;
        return true;
    }

    private void OnPanelClosed(object? sender, EventArgs e)
    {
        if (Panel.IsKeyboardFocusWithin || Keyboard.FocusedElement is null) opener?.Focus();
        Panel.Child = null;
    }

    private void OnSite(object sender, RoutedEventArgs e) => Open(new SitePanel(shell!, () => Panel.IsOpen = false), OriginButton);
    private void OnPermissions(object sender, RoutedEventArgs e) => Open(new SitePanel(shell!, () => Panel.IsOpen = false), PermissionsButton);
    private void OnSave(object sender, RoutedEventArgs e) => Menus.Open(Menus.ForSaving(shell!), SaveButton);
    private static readonly (string, string)[] Lists = [("view.closed", "closed"), ("view.bookmarks", "bookmark"), ("view.reading", "reading"), ("view.history", "history")];
    /// <summary>With tabs above the page this one button stands for every list.</summary>
    private void MarkLists() => Act.SetOn(ListsButton, shell!.Surface is Surface.Closed or Surface.Bookmarks or Surface.Reading or Surface.History);
    private void OnLists(object sender, RoutedEventArgs e) => Menus.Open(Menus.Of(shell!, Lists), ListsButton);

    private void OnMore(object sender, RoutedEventArgs e)
    {
        var menu = Menus.Of(shell!, [.. shell!.Across ? Lists : [], ("view.settings", "settings"), ("view.palette", "search")]);
        if (tiny)
        {
            if (OriginButton.Visibility == Visibility.Visible) menu.Items.Insert(0, Menus.Item("Save this page", "bookmark", () => Menus.Open(Menus.ForSaving(shell!), MoreButton)));
            var first = Menus.Of(shell!, ("go.back", "back"), ("go.forward", "forward"), ("go.reload", "reload"));
            for (var i = 0; first.Items.Count > 0; i++)
            {
                var item = first.Items[0];
                first.Items.RemoveAt(0);
                menu.Items.Insert(i, item);
            }
        }
        menu.Items.Insert(0, Menus.Item("Site permissions", "controls", () => OnPermissions(sender, e), enabled: true));
        Menus.Open(menu, MoreButton);
    }

    // Window

    private Window? Host => Window.GetWindow(this);
    private void OnMinimise(object sender, RoutedEventArgs e) { if (Host is { } w) w.WindowState = WindowState.Minimized; }
    private void OnMaximise(object sender, RoutedEventArgs e) { if (Host is { } w) w.WindowState = w.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; }
    private void OnCloseWindow(object sender, RoutedEventArgs e) => Host?.Close();
    internal void ShowMaximised(bool on) => MaximiseIcon.Kind = on ? "restore" : "maximise";
}

/// <summary>What the engine says about the page, and what pages here may do. It grants nothing.</summary>
internal sealed class SitePanel : Border
{
    private static readonly (string Icon, string Name)[] Kinds =
        [("camera", "Camera and microphone"), ("globe", "Location"), ("info", "Notifications"), ("duplicate", "Clipboard reading"), ("tabs", "New windows"), ("download", "Downloads")];

    public SitePanel(ShellModel shell, Action close)
    {
        SetResourceReference(StyleProperty, "Flyout");
        Width = 320;
        Padding = new(16);
        var tab = shell.Tab;
        var rows = new StackPanel();
        Child = rows;
        if (!tab.IsHome)
        {
            var (icon, word, alert) = TopBar.Describe(tab);
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            var picture = new Icon { Kind = icon };
            var name = new TextBlock { Text = word, FontWeight = FontWeights.SemiBold, Margin = new(8, 0, 0, 0) };
            if (alert) { picture.SetResourceReference(Icon.ForegroundProperty, "Alert"); name.SetResourceReference(TextBlock.ForegroundProperty, "Alert"); }
            head.Children.Add(picture);
            head.Children.Add(name);
            rows.Children.Add(head);
            var host = new TextBlock { Text = tab.Origin.Length > 0 ? tab.Origin : tab.Host, TextWrapping = TextWrapping.Wrap, Margin = new(0, 8, 0, 4) };
            host.SetResourceReference(TextBlock.FontFamilyProperty, "Mono");
            rows.Children.Add(host);
            rows.Children.Add(Small(tab.Notice ?? tab.Trust switch
            {
                Trust.Local => "This page is part of Ridge and did not come from the internet.",
                Trust.Secure => "The connection to this site is encrypted. That does not mean the site is honest.",
                _ => "The page engine has not confirmed this page.",
            }));
            rows.Children.Add(Line());
        }
        rows.Children.Add(Label("SITE PERMISSIONS"));
        foreach (var (icon, name) in Kinds)
        {
            var row = new DockPanel { Margin = new(0, 6, 0, 0) };
            var state = new TextBlock { Text = "Refused", VerticalAlignment = VerticalAlignment.Center };
            state.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            DockPanel.SetDock(state, Dock.Right);
            row.Children.Add(state);
            row.Children.Add(new Icon { Kind = icon });
            row.Children.Add(new TextBlock { Text = name, Margin = new(10, 0, 0, 0) });
            rows.Children.Add(row);
        }
        rows.Children.Add(Small("Ridge refuses these for every site. They cannot be changed yet.", 10));
        var more = new Button { Content = "Security settings", HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 12, 0, 0) };
        more.SetResourceReference(StyleProperty, "Secondary");
        // The only thing here that takes the focus, so it also says what the panel shows.
        AutomationProperties.SetHelpText(more, string.Join(" ", rows.Children.OfType<TextBlock>().Select(t => t.Text)) + $" Refused: {string.Join(", ", Kinds.Select(k => k.Name))}.");
        more.Click += (_, _) => { close(); shell.ShowSettings("security"); };
        rows.Children.Add(more);
    }

    internal static TextBlock Small(string text, double above = 0)
    {
        var block = new TextBlock { Text = text, Margin = new(0, above, 0, 0) };
        block.SetResourceReference(StyleProperty, "Small");
        return block;
    }

    internal static TextBlock Label(string text)
    {
        var block = new TextBlock { Text = text };
        block.SetResourceReference(StyleProperty, "Section");
        return block;
    }

    internal static Border Line()
    {
        var line = new Border { Height = 1, Margin = new(0, 12, 0, 12) };
        line.SetResourceReference(BackgroundProperty, "Divider");
        return line;
    }
}
