using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ridge.Experience;
using Ridge.Presentation.Controls;

namespace Ridge.Presentation.Views;

/// <summary>Workspace, tabs and lists. The same content as a 256-unit panel or a 56-unit rail.</summary>
public partial class Sidebar : UserControl
{
    private const string Dragged = "ridge.tab";
    private readonly ObservableCollection<object> rows = [];
    private readonly ObservableCollection<Tab> pins = [];
    private ShellModel? shell;
    private Point pressed;
    private bool armed;
    private object? near;
    private bool nearPins;
    private int nearAt;

    public static readonly DependencyProperty RailProperty = DependencyProperty.Register(nameof(Rail), typeof(bool), typeof(Sidebar),
        new PropertyMetadata(false, (d, _) => ((Sidebar)d).Shape()));
    /// <summary>One row above the page, not a column beside it.</summary>
    public static readonly DependencyProperty AcrossProperty = DependencyProperty.Register(nameof(Across), typeof(bool), typeof(Sidebar),
        new PropertyMetadata(false, (d, _) => ((Sidebar)d).Shape()));
    public bool Across { get => (bool)GetValue(AcrossProperty); set => SetValue(AcrossProperty, value); }
    public static readonly DependencyProperty ShowsHostsProperty = DependencyProperty.Register(nameof(ShowsHosts), typeof(bool), typeof(Sidebar));
    public bool Rail { get => (bool)GetValue(RailProperty); set => SetValue(RailProperty, value); }
    public bool ShowsHosts { get => (bool)GetValue(ShowsHostsProperty); set => SetValue(ShowsHostsProperty, value); }

    public Sidebar()
    {
        InitializeComponent();
        Rows.ItemTemplateSelector = new RowTemplates((DataTemplate)Resources["TabRow"], (DataTemplate)Resources["GroupRow"]);
        Rows.ItemsSource = rows;
        Pins.ItemsSource = pins;
        DataContextChanged += (_, e) => Connect(e.NewValue as ShellModel);
        SizeChanged += (_, _) => Shape();
        AddHandler(Keyboard.GotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler(OnNear), handledEventsToo: true);
        foreach (var part in new FrameworkElement[] { Head, WorkspaceButton, NewButton, End, Pins, FindButton }) part.SizeChanged += (_, _) => Fit();
        // A part that goes away does not report a new size.
        Pins.IsVisibleChanged += (_, _) => Fit();
        foreach (var list in new[] { Pins, Rows }) list.PreviewGotKeyboardFocus += OnEnter;
        Shape();
    }

    private sealed class RowTemplates(DataTemplate tab, DataTemplate group) : DataTemplateSelector
    {
        public override DataTemplate SelectTemplate(object item, DependencyObject container) => item is Tab ? tab : group;
    }

    private void Connect(ShellModel? model)
    {
        shell = model;
        if (model is null) return;
        SetBinding(RailProperty, new Binding(nameof(ShellModel.Rail)) { Mode = BindingMode.OneWay });
        SetBinding(AcrossProperty, new Binding(nameof(ShellModel.Across)) { Mode = BindingMode.OneWay });
        void Keys() => NewKeys.Text = model.Settings.Keys.Shown("tab.new");
        model.Settings.Keys.Changed += Keys;
        Keys();
        model.Session.Changed += Fill;
        model.Session.PropertyChanged += OnSession;
        model.Settings.Changed += _ => ShowsHosts = model.Settings.On("tabs.host");
        ShowsHosts = model.Settings.On("tabs.host");
        Fill();
    }

    private void OnSession(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Session.Current)) Fill();
        if (e.PropertyName != nameof(Session.Active)) return;
        // The open tab is wider than the others.
        FindIn<Strip>(Rows)?.InvalidateMeasure();
        Reveal();
    }

    /// <summary>Bring the lists up to date without rebuilding rows, so focus and hover survive.</summary>
    private void Fill()
    {
        var w = shell!.Session.Current;
        Sync(pins, [.. w.Tabs.Where(t => t.Pinned)]);
        List<object> wanted = [];
        foreach (var group in w.Groups)
        {
            wanted.Add(group);
            // The open tab keeps its row in a collapsed group, so it is always clear which one is open.
            wanted.AddRange(w.Tabs.Where(t => t.Group == group.Id && (!group.Collapsed || t == w.Active)));
        }
        wanted.AddRange(w.Tabs.Where(t => !t.Pinned && !t.Grouped));
        Sync(rows, wanted);
        var sounds = rows.Count(Strip.NeedsMore);
        if (sounds != wide) FindIn<Strip>(Rows)?.InvalidateMeasure();
        wide = sounds;
        // Moved, pinned or grouped: it can be out of view now. The engine's reports come here too and move nothing.
        var open = shell.Tab;
        var now = (open, pins.IndexOf(open), rows.IndexOf(open));
        if (now == placed) return;
        placed = now;
        Reveal();
    }

    private (Tab, int, int) placed;
    /// <summary>How many tabs in the row need more room than the others.</summary>
    private int wide;

    /// <summary>Tab comes in at the open tab, not at the first row or the one that had the focus last.</summary>
    private void OnEnter(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!Keyboard.IsKeyDown(Key.Tab) || Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || e.NewFocus is not DependencyObject to) return;
        var list = (ItemsControl)sender;
        if ((e.OldFocus is Visual from && list.IsAncestorOf(from)) || shell is null || ButtonFor(shell.Tab) is not { IsVisible: true } open || open == to || !list.IsAncestorOf(open)) return;
        e.Handled = true;
        open.Focus();
    }

    private void OnScrolled(object sender, ScrollChangedEventArgs e) => MarkEnds();

    /// <summary>A line at the end of the row where more tabs are out of view.</summary>
    private void MarkEnds()
    {
        Visibility If(bool on) => !Across ? Visibility.Collapsed : on ? Visibility.Visible : Visibility.Hidden;
        MoreBefore.Visibility = If(Scroll.HorizontalOffset > 1);
        MoreAfter.Visibility = If(Scroll.HorizontalOffset < Scroll.ScrollableWidth - 1);
    }

    /// <summary>While a tab is dragged near the end of its list, the list moves on.</summary>
    private void OnRowOver(object sender, DragEventArgs e)
    {
        const double near = 28, by = 12;
        var at = e.GetPosition(Scroll);
        if (Across) Scroll.ScrollToHorizontalOffset(Scroll.HorizontalOffset + (at.X < near ? -by : at.X > Scroll.ActualWidth - near ? by : 0));
        else Scroll.ScrollToVerticalOffset(Scroll.VerticalOffset + (at.Y < near ? -by : at.Y > Scroll.ActualHeight - near ? by : 0));
    }

    internal static void Sync<T>(ObservableCollection<T> shown, List<T> wanted) where T : class
    {
        for (var i = shown.Count - 1; i >= 0; i--) if (!wanted.Contains(shown[i])) shown.RemoveAt(i);
        for (var i = 0; i < wanted.Count; i++)
        {
            var at = shown.IndexOf(wanted[i]);
            if (at < 0) shown.Insert(i, wanted[i]);
            else if (at != i) shown.Move(at, i);
        }
    }

    private void Reveal() => Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
    {
        if (shell is not null && ButtonFor(shell.Tab) is { } button) button.BringIntoView();
    });

    /// <summary>Off while a dialog waits. The window's own buttons can be in here too, and they keep working.</summary>
    internal bool Usable
    {
        get => Scroll.IsEnabled;
        set { foreach (var part in new UIElement[] { Head, WorkspaceButton, Pins, NewButton, FindButton, Scroll, FootFrame }) part.IsEnabled = value; }
    }

    /// <summary>What the tabs may use of the row: all of it but the other parts, and a piece to drag the window by.</summary>
    private void Fit()
    {
        if (!Across) return;
        double Taken(FrameworkElement part) => part.Visibility != Visibility.Collapsed ? part.ActualWidth + part.Margin.Left + part.Margin.Right : 0;
        var room = Math.Max(92, ActualWidth - Taken(Head) - Taken(WorkspaceButton) - Taken(NewButton) - Taken(FindButton) - Taken(MoreBefore) - Taken(MoreAfter) - Taken(End) - (ActualWidth < 420 ? 24 : 48));
        if (Scroll.MaxWidth != room) Reveal();
        Scroll.MaxWidth = room;
        if (FindIn<Strip>(Rows) is not { } strip) return;
        strip.View = room;
        strip.Room = Math.Max(0, room - Taken(Pins));
    }

    private void Shape()
    {
        static Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        // Above the page the tabs need the room more than the names of Ridge and of the workspace do.
        var small = ActualWidth > 0 && ActualWidth < (Across ? 1100 : 900);
        Panel.Width = Across ? double.NaN : Rail ? 56 : 256;
        Frame.BorderThickness = Across ? new(0, 0, 0, 1) : new(0, 0, 1, 0);
        foreach (var part in new UIElement[] { WorkspaceName, WorkspaceTurn }) part.Visibility = If(Across ? !small : !Rail);
        foreach (var part in new UIElement[] { BrandWord, NewWords, NewKeys }) part.Visibility = If(!Rail && !Across);
        Brand.Visibility = If(Across ? !small : !Rail);
        Brand.Margin = Across ? new(14, 0, 4, 0) : new(16, 0, 0, 0);
        Fold.Visibility = FootFrame.Visibility = If(!Across);
        foreach (var part in new UIElement[] { Head, WorkspaceButton, Pins, NewButton, Scroll }) DockPanel.SetDock(part, Across ? Dock.Left : Dock.Top);
        WorkspaceName.MaxWidth = Across ? 140 : double.PositiveInfinity;
        WorkspaceButton.Margin = Across ? new(8, 0, 4, 0) : new(8, 4, 8, 4);
        WorkspaceButton.Height = Across ? 36 : 40;
        NewButton.Margin = Across ? new(4, 0, 0, 0) : new(8, 4, 8, 0);
        NewButton.Padding = Across ? new(8, 0, 8, 0) : new(10, 0, 8, 0);
        // The new tab button is above a list and after a row, so it stays put when the row scrolls.
        // Places, the keyboard and a screen reader all follow this order. The window's own buttons are last in a row.
        UIElement[] line = Across ? [Head, WorkspaceButton, FootFrame, MoreBefore, Scroll, MoreAfter, NewButton, FindButton, End]
            : [End, Head, WorkspaceButton, MoreBefore, MoreAfter, FindButton, FootFrame, NewButton, Scroll];
        if (!Panel.Children.Cast<UIElement>().Where(c => c != Pins).SequenceEqual(line))
        {
            var fixedPins = Panel.Children.Contains(Pins);
            Panel.Children.Clear();
            foreach (var part in line)
            {
                if (part == NewButton && fixedPins) Panel.Children.Add(Pins);
                Panel.Children.Add(part);
            }
        }
        // The foot is docked before the list, and is still after it for the keyboard.
        var order = Across ? new UIElement[] { Head, WorkspaceButton, Scroll, NewButton, FindButton, End } : [Head, WorkspaceButton, Pins, NewButton, Scroll, FootFrame, End];
        for (var i = 0; i < order.Length; i++) KeyboardNavigation.SetTabIndex(order[i], i);
        FindButton.Visibility = If(Across && (ActualWidth is 0 or >= 420));
        MarkEnds();
        Panel.LastChildFill = !Across;
        Stack.Orientation = Across ? Orientation.Horizontal : Orientation.Vertical;
        var panel = (ItemsPanelTemplate)Resources[Across ? "Along" : "Down"];
        if (Rows.ItemsPanel != panel) Rows.ItemsPanel = panel;
        Fold.HorizontalAlignment = Rail ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        Fold.Margin = Rail ? new(0) : new(0, 0, 8, 0);
        WorkspaceButton.Padding = Rail || (Across && small) ? new(10, 0, Across ? 10 : 0, 0) : new(8, 0, 8, 0);
        Foot.Orientation = Rail ? Orientation.Vertical : Orientation.Horizontal;
        foreach (FrameworkElement child in Foot.Children) child.Margin = Rail ? new(0, 1, 0, 1) : new(4, 0, 4, 0);
        // A short rail has no room for every list, so they go into one menu.
        var folded = Rail && ActualHeight is > 0 and < 600;
        MoreButton.Visibility = folded ? Visibility.Visible : Visibility.Collapsed;
        foreach (var list in new[] { ClosedButton, BookmarksButton, ReadingButton, HistoryButton })
            list.Visibility = folded ? Visibility.Collapsed : Visibility.Visible;

        // In a short window fixed pins would leave no room for the tabs, so they scroll with them.
        var joined = Across || ActualHeight is > 0 and < 600;
        if (joined != Stack.Children.Contains(Pins))
        {
            if (joined) { Panel.Children.Remove(Pins); Stack.Children.Insert(0, Pins); }
            else { Stack.Children.Remove(Pins); Panel.Children.Insert(Panel.Children.IndexOf(NewButton), Pins); }
        }
        Pins.Margin = Across ? new(0, 4, 2, 0) : joined ? new(0, 2, 0, 4) : new(8, 8, 4, 4);
        // A rail is as wide as its rows. Its scroll bar would cover them; the wheel and the keyboard still scroll.
        Scroll.VerticalScrollBarVisibility = Across ? ScrollBarVisibility.Disabled : Rail ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;
        Scroll.HorizontalScrollBarVisibility = Across ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        Scroll.Margin = Across ? new(0) : Rail ? new(8, 2, 0, 4) : new(8, 2, 2, 4);
        Scroll.VerticalAlignment = Rows.VerticalAlignment = Across ? VerticalAlignment.Center : VerticalAlignment.Stretch;
        Rows.Margin = new(0, 0, Across ? 0 : Rail ? 8 : 6, 0);
        if (!Across) { Scroll.MaxWidth = double.PositiveInfinity; return; }
        // The row's panel exists only after the next layout.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Fit);
        Fit();
    }

    private static Tab Of(object sender) => (Tab)((FrameworkElement)sender).DataContext;

    internal TabButton? ButtonFor(Tab tab)
    {
        ItemsControl list = tab.Pinned ? Pins : Rows;
        return list.ItemContainerGenerator.ContainerFromItem(tab) is { } container ? FindIn<TabButton>(container) : null;
    }

    internal static T? FindIn<T>(DependencyObject from) where T : DependencyObject
    {
        if (from is T found) return found;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
            if (FindIn<T>(VisualTreeHelper.GetChild(from, i)) is { } inside) return inside;
        return null;
    }

    /// <summary>Focus the open tab's row, for F6 and after a tab closes.</summary>
    internal void FocusTab()
    {
        UpdateLayout();
        if (shell is not null && ButtonFor(shell.Tab) is { } button) button.Focus(); else WorkspaceButton.Focus();
    }

    /// <summary>Remember which row has the focus, and where it is, in case it goes away.</summary>
    private void OnNear(object sender, KeyboardFocusChangedEventArgs e)
    {
        var data = (e.NewFocus as FrameworkElement)?.DataContext;
        near = (data is Tab or TabGroup) ? data : null;
        if (near is null) return;
        nearPins = near is Tab { Pinned: true };
        nearAt = near is Tab tab && nearPins ? pins.IndexOf(tab) : rows.IndexOf(near);
    }

    /// <summary>Focus the row that had it, wherever it is now, or the one that took its place.</summary>
    internal void FocusNear()
    {
        UpdateLayout();
        if (near is Tab tab && ButtonFor(tab) is { } same) { same.Focus(); return; }
        var list = nearPins && pins.Count > 0 ? Pins : Rows;
        var count = list.Items.Count;
        if (near is not null && count > 0 && list.ItemContainerGenerator.ContainerFromIndex(Math.Clamp(nearAt, 0, count - 1)) is { } next
            && FindIn<Button>(next) is { } button) button.Focus();
        else FocusTab();
    }

    /// <summary>A wheel turns one way, so over a row it goes along the row.</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (!Across) return;
        e.Handled = true;
        Scroll.ScrollToHorizontalOffset(Scroll.HorizontalOffset - e.Delta);
    }

    private void OnTab(object sender, RoutedEventArgs e) => shell!.Pick(Of(sender));
    private void OnMute(object sender, RoutedEventArgs e) { e.Handled = true; shell!.Mute(Of(sender)); }
    private void OnClose(object sender, RoutedEventArgs e) { e.Handled = true; shell!.Close(Of(sender)); }
    private void OnWorkspacesMenu(object sender, ContextMenuEventArgs e) => WorkspaceButton.ContextMenu = Menus.ForWorkspaces(shell!);
    private void OnWorkspaces(object sender, RoutedEventArgs e) => Menus.Open(Menus.ForWorkspaces(shell!), WorkspaceButton);
    private void OnMore(object sender, RoutedEventArgs e) => Menus.Open(Menus.Of(shell!,
        ("view.closed", "closed"), ("view.bookmarks", "bookmark"), ("view.reading", "reading"), ("view.history", "history")), (UIElement)sender);

    private void OnTabMenu(object sender, ContextMenuEventArgs e) =>
        ((FrameworkElement)sender).ContextMenu = Menus.ForTab(shell!, Of(sender), Rename);

    private void OnTabKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key is Key.Home or Key.End)
        {
            var list = Of(sender).Pinned ? Pins : Rows;
            var tabs = list.Items.OfType<Tab>().ToList();
            e.Handled = true;
            ButtonFor(e.Key == Key.Home ? tabs[0] : tabs[^1])?.Focus();
            return;
        }
        if (e.Key != Key.Delete) return;
        e.Handled = true;
        // Held down, it would close one tab after another.
        if (e.IsRepeat) return;
        shell!.Close(Of(sender));
        FocusNear();
    }

    // Dragging. Ctrl+Shift+Page Up and Page Down, and the menu, do the same from the keyboard.

    private void OnTabDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; shell!.Close(Of(sender)); return; }
        pressed = e.GetPosition(this);
        armed = e.ChangedButton == MouseButton.Left;
    }

    private void OnTabDrag(object sender, MouseEventArgs e)
    {
        if (!armed || e.LeftButton != MouseButtonState.Pressed) return;
        var moved = e.GetPosition(this) - pressed;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        armed = false;
        // The id only: another program that receives the drop learns nothing about the tab.
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(Dragged, Of(sender).Id.ToString()), DragDropEffects.Move);
    }

    private Tab? Carried(DragEventArgs e) =>
        e.Data.GetDataPresent(Dragged) && Guid.TryParse(e.Data.GetData(Dragged) as string, out var id) ? shell!.Session.Find(id) : null;

    private bool After(TabButton target, DragEventArgs e) => Across || Of(target).Pinned
        ? e.GetPosition(target).X > target.ActualWidth / 2 : e.GetPosition(target).Y > target.ActualHeight / 2;

    private void OnTabOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var target = (TabButton)sender;
        var tab = Carried(e);
        e.Effects = tab is null ? DragDropEffects.None : DragDropEffects.Move;
        target.Landing = tab is null || tab == Of(target) ? "" : (After(target, e), Across && !Of(target).Pinned) switch
        {
            (true, true) => "behind", (false, true) => "before", (true, false) => "below", _ => "above",
        };
    }

    private void OnTabLeave(object sender, DragEventArgs e) => ((TabButton)sender).Landing = "";

    private void OnTabDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var target = (TabButton)sender;
        target.Landing = "";
        if (Carried(e) is { } tab) shell!.Session.Drop(tab, Of(target), After(target, e));
    }

    private static TabGroup GroupOf(object sender) => (TabGroup)((FrameworkElement)sender).DataContext;

    private void OnGroupOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        e.Effects = Carried(e) is null ? DragDropEffects.None : DragDropEffects.Move;
        if (e.Effects == DragDropEffects.Move) ((Button)sender).SetResourceReference(BorderBrushProperty, "Ink");
    }

    private void OnGroupLeave(object sender, DragEventArgs e) => ((Button)sender).ClearValue(BorderBrushProperty);

    private void OnGroupDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        OnGroupLeave(sender, e);
        if (Carried(e) is { } tab) shell!.Session.Group(tab, GroupOf(sender).Name);
    }

    // Groups

    private void OnGroup(object sender, RoutedEventArgs e)
    {
        var group = GroupOf(sender);
        group.Collapsed = !group.Collapsed;
        shell!.Session.Touch();
    }

    private void OnGroupMenu(object sender, ContextMenuEventArgs e) =>
        ((FrameworkElement)sender).ContextMenu = Menus.ForGroup(shell!, GroupOf(sender), Rename);

    private void OnGroupKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.F2) return;
        e.Handled = true;
        Rename(GroupOf(sender));
    }

    private void Rename(TabGroup group)
    {
        if (shell!.Narrow || Across) { RenameBeside(group); return; }
        shell.Collapsed = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            UpdateLayout();
            if (Rail || Rows.ItemContainerGenerator.ContainerFromItem(group) is not { } container || FindIn<TextBox>(container) is not { } box) return;
            box.Text = group.Name;
            box.Visibility = Visibility.Visible;
            box.Focus();
            box.SelectAll();
        });
    }

    /// <summary>A rail or a row has no room for a name being typed, so the field opens beside it.</summary>
    private void RenameBeside(TabGroup group) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        UpdateLayout();
        if (Rows.ItemContainerGenerator.ContainerFromItem(group) is not FrameworkElement row) return;
        var box = new TextBox { Text = group.Name, Width = 200, MaxLength = 40 };
        box.SetResourceReference(StyleProperty, "Field");
        AutomationProperties.SetName(box, "Group name");
        var frame = new Border { Child = box, Padding = new(8), LayoutTransform = Menus.Larger };
        frame.SetResourceReference(StyleProperty, "Flyout");
        var popup = new Popup { Child = frame, PlacementTarget = row, Placement = Across ? PlacementMode.Bottom : PlacementMode.Right, StaysOpen = false, AllowsTransparency = true };
        var keep = true;
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Escape)) return;
            e.Handled = true;
            keep = e.Key == Key.Enter;
            popup.IsOpen = false;
        };
        popup.Closed += (_, _) =>
        {
            if (keep) shell!.Rename(group, box.Text);
            FocusNear();
        };
        popup.IsOpen = true;
        box.Focus();
        box.SelectAll();
    });

    private void OnRenameKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        e.Handled = true;
        var box = (TextBox)sender;
        if (e.Key == Key.Escape) box.Text = GroupOf(sender).Name;
        // Moving focus is what saves, in OnRenamed.
        if (FindIn<Button>(VisualTreeHelper.GetParent(box)) is { } head) head.Focus(); else FocusTab();
    }

    private void OnRenamed(object sender, KeyboardFocusChangedEventArgs e)
    {
        var box = (TextBox)sender;
        if (box.Visibility != Visibility.Visible) return;
        box.Visibility = Visibility.Collapsed;
        if (box.DataContext is TabGroup group) shell!.Rename(group, box.Text);
    }
}
