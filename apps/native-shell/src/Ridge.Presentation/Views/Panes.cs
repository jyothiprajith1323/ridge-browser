using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ridge.Experience;
using Ridge.Presentation.Controls;

namespace Ridge.Presentation.Views;

/// <summary>
/// Everything Ridge draws around one or two pages: the line that names each site, the divider, and the state of a
/// page that is not shown. Each part has its own place beside the web views, from <see cref="PaneLayout"/>.
/// </summary>
internal sealed class Panes : Panel
{
    private readonly PaneHead firstHead, secondHead;
    private readonly PaneState first, second;
    private readonly PaneDivider divider;
    private ShellModel? shell;
    private (bool Two, bool Split, double Share, int Width) placed;

    public PaneLayout Layout { get; private set; } = PaneLayout.One(0, 0);

    /// <summary>The interface size. The places grow with it, so the parts in them have room.</summary>
    public double Scale
    {
        get;
        set
        {
            field = value;
            foreach (FrameworkElement part in Children) part.LayoutTransform = value == 1 ? Transform.Identity : new ScaleTransform(value, value);
            InvalidateMeasure();
        }
    } = 1;

    public Panes()
    {
        (firstHead, secondHead, first, second, divider) = (new(), new(), new(), new(), new());
        // In reading order, which is also the order of Tab.
        foreach (var part in new UIElement[] { firstHead, first, divider, secondHead, second }) Children.Add(part);
        divider.Moved += by => { if (shell is not null && ActualWidth > Layout.Gutter.Width) shell.Share = (Layout.Gutter.X + by) / (ActualWidth - Layout.Gutter.Width); };
        divider.Stepped += by => { if (shell is not null) shell.Share = by == 0 ? 0.5 : shell.Share + by; };
    }

    public void Connect(ShellModel model) => shell = model;

    /// <summary>Take up what the model shows now.</summary>
    public void Refresh()
    {
        if (shell is null) return;
        // Settings or a list covers this, and what is covered must not take the focus.
        Visibility = shell.Surface == Surface.Page ? Visibility.Visible : Visibility.Collapsed;
        var other = shell.Second;
        first.Watch(shell, shell.First);
        firstHead.Watch(shell, shell.Split ? shell.First : null);
        second.Watch(shell, other);
        secondHead.Watch(shell, other);
        divider.Visibility = shell.Split ? Visibility.Visible : Visibility.Collapsed;
        divider.Share = shell.Share;
        // Every report of the engine comes here, and most of them move nothing.
        var now = (other is not null, shell.Split, shell.Share, shell.PageWidth);
        if (now == placed) return;
        placed = now;
        InvalidateMeasure();
        InvalidateArrange();
    }

    public PaneLayout For(Size size) => shell?.Second is null ? PaneLayout.One(size.Width, size.Height, shell?.PageWidth ?? 0)
        : PaneLayout.Two(size.Width, size.Height, shell.Share, Scale, heads: shell.Split);

    /// <summary>Focus what Ridge draws for this page. False when its page is shown, or it is not on screen.</summary>
    public bool FocusState(Tab tab) => (tab == shell?.First ? first : tab == shell?.Second ? second : null)?.FocusFirst() ?? false;

    /// <summary>Whether the focus is in what Ridge draws for this page.</summary>
    public bool Holds(Tab tab) => tab == shell?.First ? firstHead.IsKeyboardFocusWithin || first.IsKeyboardFocusWithin
        : tab == shell?.Second && (secondHead.IsKeyboardFocusWithin || second.IsKeyboardFocusWithin);

    private IEnumerable<(UIElement Part, Box Box)> Places(PaneLayout at) =>
        [(firstHead, at.FirstHead), (first, at.First), (divider, at.Gutter), (secondHead, at.SecondHead), (second, at.Second)];

    protected override Size MeasureOverride(Size available)
    {
        var size = new Size(double.IsInfinity(available.Width) ? 0 : available.Width, double.IsInfinity(available.Height) ? 0 : available.Height);
        foreach (var (part, box) in Places(For(size))) part.Measure(new(box.Width, box.Height));
        return default;
    }

    protected override Size ArrangeOverride(Size final)
    {
        Layout = For(final);
        foreach (var (part, box) in Places(Layout)) part.Arrange(new(box.X, box.Y, box.Width, box.Height));
        return final;
    }
}

/// <summary>
/// The line above a page of two. The site's name is the engine's origin, never the page's title, and it stands
/// beside the web view, where no page can draw.
/// </summary>
internal sealed class PaneHead : Border
{
    private readonly Icon icon = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock kind = new() { Margin = new(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly HostText site = new() { Margin = new(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel tools = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private ShellModel? shell;
    private Tab? tab;
    private string made = "";

    public PaneHead()
    {
        SetResourceReference(BackgroundProperty, "Bg");
        SetResourceReference(BorderBrushProperty, "Divider");
        BorderThickness = new(0, 0, 0, 1);
        Padding = new(12, 0, 4, 0);
        Visibility = Visibility.Collapsed;
        kind.SetResourceReference(StyleProperty, "Label");
        kind.Text = "QUICK LOOK";
        site.SetResourceReference(HostText.FontFamilyProperty, "Mono");
        site.SetResourceReference(HostText.FontSizeProperty, "Size.Small");
        var row = new DockPanel();
        DockPanel.SetDock(tools, Dock.Right);
        DockPanel.SetDock(kind, Dock.Left);
        DockPanel.SetDock(icon, Dock.Left);
        foreach (var part in new UIElement[] { tools, kind, icon, site }) row.Children.Add(part);
        Child = row;
        // The name of the site needs the room more than the label does.
        SizeChanged += (_, _) => Label();
        MouseLeftButtonDown += (_, _) => { if (tab is not null) shell?.Enter(tab); };
        // A button here is about this page, so this page becomes the active one first.
        IsKeyboardFocusWithinChanged += (_, e) => { if ((bool)e.NewValue && tab is not null) shell?.Enter(tab); };
    }

    public void Watch(ShellModel model, Tab? next)
    {
        shell = model;
        if (tab != next)
        {
            if (tab is not null) tab.PropertyChanged -= OnTab;
            tab = next;
            if (tab is not null) tab.PropertyChanged += OnTab;
        }
        Visibility = tab is null ? Visibility.Collapsed : Visibility.Visible;
        if (tab is null) return;
        var peek = tab == model.Peek;
        Label();
        var wanted = peek ? "peek" : tab == model.Second ? "second" : "first";
        if (made != wanted)
        {
            made = wanted;
            tools.Children.Clear();
            if (peek) tools.Children.Add(Word("Open as tab", "peek.keep"));
            if (wanted == "second") { tools.Children.Add(Tool("swap", "split.swap")); tools.Children.Add(Tool("single", "split.end")); }
            tools.Children.Add(peek ? Tool("close", "peek.end") : Closer());
        }
        Draw();
    }

    private void Label() => kind.Visibility = tab is not null && tab == shell?.Peek && ActualWidth >= 440 ? Visibility.Visible : Visibility.Collapsed;

    private static Button Tool(string icon, string id)
    {
        var button = new Button { Content = new Icon { Kind = icon }, Width = 28, Height = 28, MinHeight = 28 };
        button.SetResourceReference(StyleProperty, "IconButton");
        Act.SetId(button, id);
        return button;
    }

    private static Button Word(string word, string id)
    {
        var button = new Button { Content = word, Height = 26, MinHeight = 26, Padding = new(10, 0, 10, 0), Margin = new(0, 0, 4, 0) };
        button.SetResourceReference(StyleProperty, "Secondary");
        button.SetResourceReference(Control.FontSizeProperty, "Size.Small");
        Act.SetId(button, id);
        return button;
    }

    private Button Closer()
    {
        var button = new Button { Content = new Icon { Kind = "close" }, Width = 28, Height = 28, MinHeight = 28, ToolTip = "Close this page" };
        button.SetResourceReference(StyleProperty, "IconButton");
        button.Click += (_, _) => { if (tab is not null) shell!.Dismiss(tab); };
        return button;
    }

    private void OnTab(object? sender, PropertyChangedEventArgs e) => Draw();

    private void Draw()
    {
        if (tab is null || shell is null) return;
        var (picture, word, alert) = TopBar.Describe(tab);
        icon.Kind = picture;
        icon.SetResourceReference(Icon.ForegroundProperty, alert ? "Alert" : "Ink");
        icon.ToolTip = word;
        var known = tab.Origin.Length > 0;
        site.Text = known ? tab.Origin : tab.Host;
        var active = tab == shell.Tab;
        site.SetResourceReference(HostText.ForegroundProperty, (known || tab.Troubled) && (active || tab == shell.Peek) ? "Ink" : "Muted");
        // The active page has a line in the text colour under its name, as an open list has. Never only a colour: it is thicker too.
        var marked = active && shell.Split;
        BorderThickness = new(0, 0, 0, marked ? 2 : 1);
        SetResourceReference(BorderBrushProperty, marked ? "Ink" : "Divider");
        var place = tab == shell.Peek ? "Quick Look" : tab == shell.First ? "Left page" : "Right page";
        AutomationProperties.SetName(this, $"{place}: {word}, {site.Text}{(marked ? ", active" : "")}");
        if (tools.Children.Count > 0 && tab != shell.Peek)
            AutomationProperties.SetName(tools.Children[^1], $"Close {place.ToLowerInvariant()}, {site.Text}");
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(PaneHead owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
        protected override string GetClassNameCore() => nameof(PaneHead);
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}

/// <summary>What stands where a page would be while it is loading, blocked, stopped, asleep or not reachable.</summary>
internal sealed class PaneState : Border
{
    private readonly DotGlyph glyph = new() { Width = 56, Height = 56, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock title = new() { Margin = new(0, 24, 0, 8), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock text = new() { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock site = new() { Margin = new(0, 12, 0, 0), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Button retry = new() { MinWidth = 104 }, close = new() { Margin = new(8, 0, 0, 0) };
    private ShellModel? shell;
    private Tab? tab;

    public PaneState()
    {
        SetResourceReference(BackgroundProperty, "Bg");
        Visibility = Visibility.Collapsed;
        title.SetResourceReference(StyleProperty, "Title");
        title.Focusable = true;
        title.SetResourceReference(FocusVisualStyleProperty, "FocusRing");
        text.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        site.SetResourceReference(TextBlock.FontFamilyProperty, "Mono");
        site.SetResourceReference(TextBlock.FontSizeProperty, "Size.Small");
        retry.SetResourceReference(StyleProperty, "Primary");
        close.SetResourceReference(StyleProperty, "Secondary");
        retry.Click += (_, _) => { if (tab is not null) shell!.Retry(tab); };
        close.Click += (_, _) => { if (tab is not null) shell!.Dismiss(tab); };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 24, 0, 0), Children = { retry, close } };
        Child = new ScrollViewer
        {
            Content = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 440, Margin = new(32),
                Children = { glyph, title, text, site, buttons },
            },
        };
        MouseLeftButtonDown += (_, _) => { if (tab is not null) shell?.Enter(tab); };
        IsKeyboardFocusWithinChanged += (_, e) => { if ((bool)e.NewValue && tab is not null) shell?.Enter(tab); };
    }

    public void Watch(ShellModel model, Tab? next)
    {
        shell = model;
        if (tab != next)
        {
            if (tab is not null) tab.PropertyChanged -= OnTab;
            tab = next;
            if (tab is not null) tab.PropertyChanged += OnTab;
        }
        Draw();
    }

    private void OnTab(object? sender, PropertyChangedEventArgs e) => Draw();

    /// <summary>Never the close button: a second Enter, or a space meant for the page, would close the tab.</summary>
    public bool FocusFirst() => IsVisible && (retry.IsVisible ? retry.Focus() : title.Focus());

    private void Draw()
    {
        Visibility = tab is not null && shell!.ShowsStateOf(tab) ? Visibility.Visible : Visibility.Collapsed;
        // Hidden: it is drawn again when it is shown.
        if (Visibility != Visibility.Visible || tab is null || tab.IsHome) return;
        var (picture, head, words, again) = tab switch
        {
            { Suspended: true } => ("asleep", "This tab is asleep", "It is using little memory. Waking it shows the page again, and some pages may have to load again.", "Wake tab"),
            { State: PageState.Blocked } => ("blocked", "This page is blocked", tab.Notice ?? "Ridge did not open it.", "Try again"),
            { State: PageState.Failed } => ("stopped", "This page stopped", tab.Notice ?? "Its process ended. Nothing is reloaded until you ask.", "Reload"),
            { State: PageState.Offline } => ("offline", "This page cannot be reached", tab.Notice ?? "The site did not answer.", "Try again"),
            _ => ("loading", "Loading", "Nothing is shown until the page has been checked.", ""),
        };
        glyph.Glyph = picture;
        glyph.SetResourceReference(DotGlyph.ForegroundProperty, tab.Troubled && !tab.Suspended ? "Alert" : "Muted");
        (title.Text, text.Text, site.Text) = (head, words, tab.Host);
        retry.Content = again;
        retry.Visibility = again.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        close.Content = tab == shell!.Peek ? "Close" : "Close tab";
        close.Margin = new(again.Length > 0 ? 8 : 0, 0, 0, 0);
    }
}

/// <summary>Moves the line between two pages, with the mouse or with the arrow keys. Enter puts it in the middle.</summary>
internal sealed class PaneDivider : Thumb
{
    /// <summary>How far the pointer went, in this element's units.</summary>
    public event Action<double>? Moved;
    /// <summary>A step of the share, or 0 for the middle.</summary>
    public event Action<double>? Stepped;

    public double Share
    {
        get;
        set
        {
            var old = field;
            field = value;
            if (old != value && UIElementAutomationPeer.FromElement(this) is { } peer)
                peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty, Math.Round(old * 100), Math.Round(value * 100));
        }
    } = 0.5;

    public PaneDivider()
    {
        SetResourceReference(StyleProperty, "PaneDivider");
        Visibility = Visibility.Collapsed;
        Focusable = true;
        Cursor = Cursors.SizeWE;
        ToolTip = "Drag to resize the pages. Double click for equal sizes.";
        AutomationProperties.SetName(this, "Divider between the pages");
        AutomationProperties.SetHelpText(this, "Left and Right move it. Enter makes the pages equal.");
        DragDelta += (_, e) => Moved?.Invoke(e.HorizontalChange * (LayoutTransform.Value.M11));
        MouseDoubleClick += (_, _) => Stepped?.Invoke(0);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        double? by = e.Key switch { Key.Left => -0.02, Key.Right => 0.02, Key.Enter => 0, _ => null };
        if (by is null) return;
        e.Handled = true;
        Stepped?.Invoke(by.Value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(PaneDivider owner) : ThumbAutomationPeer(owner), IRangeValueProvider
    {
        private PaneDivider Divider => (PaneDivider)Owner;
        public override object GetPattern(PatternInterface wanted) => wanted == PatternInterface.RangeValue ? this : base.GetPattern(wanted);
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public double Value => Math.Round(Divider.Share * 100);
        public double Minimum => PaneLayout.MinShare * 100;
        public double Maximum => PaneLayout.MaxShare * 100;
        public double SmallChange => 2;
        public double LargeChange => 10;
        public bool IsReadOnly => false;
        public void SetValue(double value)
        {
            // A step of nothing would mean the middle.
            if (Math.Round(value) != Value) Divider.Stepped?.Invoke((value / 100) - Divider.Share);
        }
    }
}
