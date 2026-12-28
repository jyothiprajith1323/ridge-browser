using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ridge.Experience;
using Ridge.Presentation.Controls;

namespace Ridge.Presentation.Views;

/// <summary>
/// Every setting in <see cref="SettingsSchema"/>. Only one that works gets a control. A fixed fact shows its
/// value, and something that does not exist yet is marked as not built.
/// </summary>
public partial class SettingsView : UserControl
{
    private ShellModel? shell;
    private bool changing;
    /// <summary>Something changed while the rows could not be drawn again.</summary>
    private bool stale;
    private bool Typing => Rows.IsKeyboardFocusWithin && Keyboard.FocusedElement is TextBox { Text.Length: > 0 };
    private PeoplePages? people;
    internal PeoplePages People => people!;

    /// <summary>Asks the host for a picture for the home screen. Null when the host has no way to choose one.</summary>
    public Func<bool>? ChoosePicture { get; set; }

    public SettingsView()
    {
        InitializeComponent();
        Nav.ItemContainerStyleSelector = new RowStyles((Style)Nav.Resources["SectionRow"], (Style)Nav.Resources["HeadingRow"]);
        Nav.ItemTemplateSelector = new RowWords((DataTemplate)Nav.Resources["SectionWords"], (DataTemplate)Nav.Resources["HeadingWords"]);
        Nav.ItemsSource = SettingsSchema.Sections.GroupBy(s => s.Heading).SelectMany(g => new object[] { g.Key.ToUpperInvariant() }.Concat(g)).ToList();
        // The list can be shorter than its sections: the current one stays in view.
        Nav.SizeChanged += (_, _) => { if (Nav.SelectedItem is { } at) Nav.ScrollIntoView(at); };
        DataContextChanged += (_, e) =>
        {
            shell = e.NewValue as ShellModel;
            if (shell is null) return;
            shell.PropertyChanged += OnShell;
            people = new(shell, focus => Redraw(focus));
            // Something else changed it: the page is drawn again where it was, and the focus stays on the same button.
            shell.Profiles.Changed += () => Later("profiles");
            shell.Assistants.Changed += () => Later("ai");
            shell.WaitingChanged += () => { Later("profiles"); Later("ai"); };
            Fill();
        };
        IsVisibleChanged += (_, _) => { if (IsVisible && stale) Fill(); else Watch(); };
        Rows.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => { if (stale && !Typing) Later(shell!.Section); }));
        Rows.LostKeyboardFocus += (_, e) => { if (stale && (e.NewFocus is not DependencyObject to || !Rows.IsAncestorOf(to))) Later(shell!.Section); };
        SizeChanged += (_, _) =>
        {
            var narrow = ActualWidth < 700;
            NavFrame.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            NavColumn.Width = new(narrow ? 0 : 232);
            NavButton.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;
            var (from, to) = narrow ? (WideQuery, NarrowQuery) : (NarrowQuery, WideQuery);
            if (from.Child is { } field) { from.Child = null; to.Child = field; }
            PlaceHeading();
            Body.Margin = narrow ? new(20, 16, 20, 24) : new(40, 20, 40, 40);
        };
    }

    private sealed class RowStyles(Style section, Style heading) : StyleSelector
    {
        public override Style SelectStyle(object item, DependencyObject container) => item is SettingsSection ? section : heading;
    }

    private sealed class RowWords(DataTemplate section, DataTemplate heading) : DataTemplateSelector
    {
        public override DataTemplate SelectTemplate(object item, DependencyObject container) => item is SettingsSection ? section : heading;
    }

    private void OnShell(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ShellModel.Section) or nameof(ShellModel.SettingsQuery)) Fill();
        if (e.PropertyName == nameof(ShellModel.SettingsQuery) && shell!.SettingsQuery.Length > 0) Tell(Query, Heading.Text);
    }

    /// <summary>Say how much a search found. Only the newest answer is spoken.</summary>
    internal static void Tell(UIElement field, string text) => System.Windows.Automation.Peers.UIElementAutomationPeer.FromElement(field)?.RaiseNotificationEvent(
        AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, "ridge.found");

    /// <summary>When narrow the section button already names the section, so the heading is only for search results.</summary>
    private void PlaceHeading()
    {
        var narrow = NavButton.Visibility == Visibility.Visible;
        Grid.SetRow(Heading, narrow ? 1 : 0);
        Heading.Margin = new(0, narrow ? 16 : 0, 0, 0);
        Heading.Visibility = narrow && shell?.SettingsQuery is not { Length: > 0 } ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Assistants are read only while their page is on screen.</summary>
    private void Watch()
    {
        if (shell is not null) shell.Assistants.Watched = IsVisible && shell.Section == "ai" && shell.SettingsQuery.Length == 0;
    }

    private void Later(string section) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
    {
        // Any other section, or a search, is drawn when it is opened.
        if (shell!.Section != section || shell.SettingsQuery.Length > 0) return;
        // Never while a number is being typed: drawing again would lose it. It is drawn when that is over.
        if (!IsVisible || Typing) { stale = true; return; }
        var name = Rows.IsKeyboardFocusWithin && Keyboard.FocusedElement is DependencyObject at ? AutomationProperties.GetName(at) : "";
        Redraw(name.Length > 0 ? [name] : []);
    });

    /// <summary>Draw the rows again at the same place, and focus the first of these buttons that is there.</summary>
    private void Redraw(string[] focus)
    {
        var place = Scroll.VerticalOffset;
        Fill();
        UpdateLayout();
        Scroll.ScrollToVerticalOffset(place);
        if (focus.Length > 0) Refocus(focus);
    }

    private void Fill()
    {
        stale = false;
        PlaceHeading();
        Watch();
        var section = SettingsSchema.Sections.First(s => s.Id == shell!.Section);
        var query = shell!.SettingsQuery;
        changing = true;
        Nav.SelectedItem = query.Length == 0 ? section : null;
        if (Nav.SelectedItem is not null) Nav.ScrollIntoView(section);
        if (Query.Text != query) Query.Text = query;
        changing = false;
        NavWord.Text = section.Title;
        AutomationProperties.SetName(NavButton, $"Section: {section.Title}. Choose another");
        Rows.Children.Clear();
        Scroll.ScrollToTop();
        if (query.Length > 0)
        {
            var found = SettingsSchema.Search(query, shell.SettingList).ToList();
            Heading.Text = found.Count switch { 0 => "No settings found", 1 => "1 setting", var n => $"{n} settings" };
            Summary.Text = found.Count == 0 ? $"Nothing matches “{query}”. Try a shorter word." : $"Matching “{query}”";
            foreach (var setting in found) Rows.Children.Add(Row(setting, SettingsSchema.Sections.First(s => s.Id == setting.Section).Title));
            return;
        }
        Heading.Text = section.Title;
        var listed = shell.SettingList.Where(s => s.Section == section.Id).ToList();
        var choices = section.Id == "welcome" || listed.Any(s => s.Kind is SettingKind.Toggle or SettingKind.Choice or SettingKind.Shortcuts);
        Summary.Text = section.Summary + (choices && !shell.Saves ? " Changes last until Ridge closes." : "");
        foreach (var setting in listed) Rows.Children.Add(Row(setting));
        if (section.Id == "welcome")
        {
            foreach (var key in new[] { "tabs.layout", "accessibility.scale", "accessibility.motion" }) Rows.Children.Add(Row(shell.SettingList.First(s => s.Key == key)));
            foreach (var part in people!.Welcome()) Rows.Children.Add(part);
        }
        if (section.Id == "workspaces") Rows.Children.Add(Workspaces());
        if (section.Id == "profiles") foreach (var part in people!.Profiles()) Rows.Children.Add(part);
        if (section.Id == "ai") foreach (var part in people!.Assistants()) Rows.Children.Add(part);
    }

    private static TextBlock Text(string text, string? style = null)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (style is not null) block.SetResourceReference(StyleProperty, style);
        return block;
    }

    private FrameworkElement Row(Setting setting, string? section = null)
    {
        if (setting.Kind == SettingKind.Shortcuts) return Shortcuts();
        var row = new Grid { Margin = new(0, 14, 0, 14) };
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 24, 0) };
        if (section is not null) words.Children.Add(Text(section.ToUpperInvariant(), "Label"));
        words.Children.Add(Text(setting.Title));
        words.Children.Add(Text(setting.Description, "Small"));
        row.Children.Add(words);
        var control = Control(setting);
        control.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(control, setting.Kind == SettingKind.Info ? $"{setting.Title}: {(control as TextBlock)?.Text}" : setting.Title);
        AutomationProperties.SetHelpText(control, setting.Description);
        Grid.SetColumn(control, 1);
        row.Children.Add(control);

        // Several choices do not fit beside their description in a narrow window, so they go under it.
        if (setting.Kind == SettingKind.Choice)
        {
            row.RowDefinitions.Add(new() { Height = GridLength.Auto });
            row.RowDefinitions.Add(new() { Height = GridLength.Auto });
            void Place()
            {
                var under = row.ActualWidth is > 0 and < 560;
                Grid.SetRow(control, under ? 1 : 0);
                Grid.SetColumn(control, under ? 0 : 1);
                Grid.SetColumnSpan(control, under ? 2 : 1);
                control.Margin = new(0, under ? 10 : 0, 0, 0);
            }
            row.SizeChanged += (_, _) => Place();
        }
        var frame = new Border { BorderThickness = new(0, 1, 0, 0), Child = row };
        frame.SetResourceReference(Border.BorderBrushProperty, "Divider");
        return frame;
    }

    private FrameworkElement Control(Setting setting)
    {
        if (setting.Standing == Standing.NotBuilt) return Text("NOT BUILT", "Label");
        switch (setting.Kind)
        {
            case SettingKind.Toggle:
                var toggle = new CheckBox { IsChecked = shell!.Settings.On(setting.Key) };
                toggle.SetResourceReference(StyleProperty, "Switch");
                toggle.Click += (_, _) => { shell.Settings[setting.Key] = toggle.IsChecked == true ? "on" : "off"; shell.Session.Touch(); };
                return toggle;
            case SettingKind.Choice:
                // A picture has its own button: arrow keys move through these choices and must not open a dialog.
                var options = setting.Options!.Where(o => o.Value != "image").ToList();
                var choice = new ListBox { ItemsSource = options.Select(o => o.Label).ToList() };
                choice.SetResourceReference(StyleProperty, "Segments");
                choice.SelectedIndex = options.FindIndex(o => o.Value == shell!.Settings[setting.Key]);
                choice.SelectionChanged += (_, _) =>
                {
                    if (choice.SelectedIndex < 0) return;
                    shell!.Settings[setting.Key] = options[choice.SelectedIndex].Value;
                    shell.Session.Touch();
                };
                if (ChoosePicture is null || setting.Options!.All(o => o.Value != "image")) return choice;
                AutomationProperties.SetName(choice, setting.Title);
                var pick = new Button { Content = "Choose picture", Margin = new(8, 0, 0, 0) };
                pick.SetResourceReference(StyleProperty, "Secondary");
                pick.Click += (_, _) =>
                {
                    if (!ChoosePicture()) return;
                    choice.SelectedIndex = -1;
                    shell!.Settings[setting.Key] = "image";
                    shell.Session.Touch();
                };
                return new StackPanel { Orientation = Orientation.Horizontal, Children = { choice, pick } };
            case SettingKind.Action:
                var button = new Button { Content = setting.Target == "workspace.delete" ? $"Delete {shell!.Session.Current.Name}" : setting.Title };
                button.SetResourceReference(StyleProperty, setting.Target == "workspace.delete" ? "Danger" : "Secondary");
                Act.SetId(button, setting.Target);
                return button;
            default:
                return Text(setting.Target);
        }
    }

    /// <summary>The workspaces with their order, the one place where all of them can be managed at once.</summary>
    private FrameworkElement Workspaces()
    {
        var list = new StackPanel { Margin = new(0, 16, 0, 0) };
        list.Children.Add(Text("ORDER", "Section"));
        var session = shell!.Session;
        for (var i = 0; i < session.Workspaces.Count; i++)
        {
            var (w, at) = (session.Workspaces[i], i);
            var row = new DockPanel { Height = 40 };
            Button Tool(string icon, string name, Action run, bool on)
            {
                var button = new Button { Content = new Icon { Kind = icon }, ToolTip = name, IsEnabled = on };
                button.SetResourceReference(StyleProperty, "IconButton");
                AutomationProperties.SetName(button, $"{name}: {w.Name}");
                button.Click += (_, _) => run();
                DockPanel.SetDock(button, Dock.Right);
                return button;
            }
            void Move(int to)
            {
                var way = to < at ? "Move up" : "Move down";
                session.MoveWorkspace(w, to);
                Fill();
                Refocus($"{way}: {w.Name}", $"Edit: {w.Name}");
                shell.Say($"{w.Name} is now {to + 1} of {session.Workspaces.Count}.");
            }
            row.Children.Add(Tool("trash", "Delete", () => shell.AskDelete(w), session.Workspaces.Count > 1));
            row.Children.Add(Tool("edit", "Edit", () => shell.Edit(w), true));
            row.Children.Add(Tool("down", "Move down", () => Move(at + 1), at < session.Workspaces.Count - 1));
            row.Children.Add(Tool("up", "Move up", () => Move(at - 1), at > 0));
            var glyph = new DotGlyph { Glyph = w.Icon, Width = 21, Height = 21 };
            glyph.SetResourceReference(DotGlyph.ForegroundProperty, $"Tint.{w.Colour}");
            row.Children.Add(glyph);
            row.Children.Add(new TextBlock { Text = w.Name, Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            list.Children.Add(row);
        }
        return list;
    }

    /// <summary>A command is waiting for its new key, so key presses belong to that and not to the window.</summary>
    internal bool Recording { get; private set; }

    private FrameworkElement Shortcuts()
    {
        var all = new StackPanel();
        var model = shell!;
        var keys = model.Settings.Keys;
        DockPanel Line(string title, UIElement right)
        {
            var row = new DockPanel { MinHeight = 36 };
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(right);
            var name = Text(title);
            name.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(name);
            all.Children.Add(row);
            return row;
        }
        void Head(string title)
        {
            var label = Text(title.ToUpperInvariant(), "Section");
            label.Margin = new(0, 20, 0, 6);
            all.Children.Add(label);
        }

        all.Children.Add(Text("Choose a key, then press the new one. Backspace removes it and Escape cancels.", "Small"));
        if (keys.Chosen.Count > 0)
        {
            var reset = new Button { Content = "Reset all to default", HorizontalAlignment = HorizontalAlignment.Left, Margin = new(0, 12, 0, 0) };
            reset.SetResourceReference(StyleProperty, "Secondary");
            reset.Click += (_, _) => { keys.Reset(); Kept("Every shortcut is back to its default."); };
            all.Children.Add(reset);
        }
        foreach (var group in Commands.All.GroupBy(c => c.Section))
        {
            Head(group.Key);
            foreach (var command in group) Line(command.Title, KeyButton(command));
        }
        Head("Fixed");
        foreach (var (fixedKeys, title) in Commands.Fixed)
        {
            var key = Text(fixedKeys, "Label");
            key.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            key.SetResourceReference(TextBlock.FontSizeProperty, "Size.Small");
            key.Margin = new(0, 0, 11, 0);
            Line(title, key);
        }
        return all;

        void Kept(string words, string? focus = null)
        {
            model.Session.Touch();
            var place = Scroll.VerticalOffset;
            Fill();
            UpdateLayout();
            Scroll.ScrollToVerticalOffset(place);
            if (focus is not null) Refocus(focus);
            model.Say(words);
        }

        Button KeyButton(Command command)
        {
            string Name() => $"{command.Title}: {(keys[command.Id].Length > 0 ? keys.Shown(command.Id) : "no key")}. Change";
            var words = new TextBlock();
            words.SetResourceReference(TextBlock.FontFamilyProperty, "Mono");
            words.SetResourceReference(TextBlock.FontSizeProperty, "Size.Small");
            var button = new Button { Content = words, MinWidth = 72, HorizontalContentAlignment = HorizontalAlignment.Right, Height = 28, MinHeight = 28, Padding = new(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            var waiting = false;
            void Show()
            {
                button.SetResourceReference(StyleProperty, waiting ? "Secondary" : "Quiet");
                words.Text = waiting ? "Press a key" : keys[command.Id].Length > 0 ? keys.Shown(command.Id) : "None";
                AutomationProperties.SetName(button, Name());
            }
            void Wait(bool on)
            {
                Recording = waiting = on;
                Show();
            }
            Show();
            button.Click += (_, _) => { Wait(true); model.Say($"Press the new key for {command.Title}. Escape cancels."); };
            button.LostKeyboardFocus += (_, _) => { if (waiting) { Wait(false); model.Say(""); } };
            button.PreviewKeyDown += (_, e) =>
            {
                if (!waiting) return;
                var key = e.Key == Key.System ? e.SystemKey : e.Key;
                var held = Keyboard.Modifiers;
                // Tab on its own leaves, as everywhere else.
                if (key == Key.Tab && held is ModifierKeys.None or ModifierKeys.Shift && key == Key.Tab) return;
                e.Handled = true;
                if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
                if (key == Key.Escape) { Wait(false); model.Say(""); return; }
                var wanted = key is Key.Back or Key.Delete && held == ModifierKeys.None ? "" : Keys.Write(key, held);
                if (keys.Problem(command.Id, wanted) is { } why) { model.Say(why, alert: true); return; }
                Wait(false);
                keys.Set(command.Id, wanted);
                Kept(wanted.Length > 0 ? $"{command.Title} is now {keys.Shown(command.Id)}." : $"{command.Title} has no key now.", Name());
            };
            return button;
        }
    }

    private void OnSection(object sender, SelectionChangedEventArgs e)
    {
        if (changing || Nav.SelectedItem is not SettingsSection section) return;
        shell!.SettingsQuery = "";
        shell.Section = section.Id;
    }

    private void OnQuery(object sender, TextChangedEventArgs e)
    {
        if (!changing) shell!.SettingsQuery = Query.Text;
    }

    private void OnClose(object sender, RoutedEventArgs e) => shell!.Leave();

    private void OnNavMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { LayoutTransform = Menus.Larger };
        var heading = SettingsSchema.Sections[0].Heading;
        foreach (var section in SettingsSchema.Sections)
        {
            if (section.Heading != heading) menu.Items.Add(new Separator());
            heading = section.Heading;
            menu.Items.Add(Menus.Item(section.Title, section.Icon, () => { shell!.SettingsQuery = ""; shell.Section = section.Id; }));
        }
        Menus.Open(menu, NavButton);
    }

    /// <summary>Refresh after the editor or the delete question has changed what is listed.</summary>
    internal void Again() { if (IsVisible) Fill(); }

    /// <summary>After the rows were drawn again: focus the first of these that can be used.</summary>
    internal void Refocus(params string[] names)
    {
        UpdateLayout();
        foreach (var name in names)
            if (name.Length > 0 && Find(Rows, name) is { } found) { found.Focus(); return; }
        FocusFirst();
    }

    private static Control? Find(DependencyObject from, string name)
    {
        if (from is Button { IsEnabled: true } or TextBox && AutomationProperties.GetName(from) == name) return (Control)from;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
            if (Find(VisualTreeHelper.GetChild(from, i), name) is { } inside) return inside;
        return null;
    }

    internal void FocusFirst()
    {
        if (NavFrame.IsVisible && Nav.ItemContainerGenerator.ContainerFromItem(Nav.SelectedItem) is ListBoxItem item) item.Focus();
        else if (NavButton.IsVisible) NavButton.Focus();
        else MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
    }
}
