using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ridge.Presentation.Controls;

/// <summary>
/// A site's name. When there is too little room its start is cut, never its end: the end says who it belongs to.
/// </summary>
public sealed class HostText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(HostText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(HostText),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(typeof(HostText),
        new FrameworkPropertyMetadata(SystemFonts.MessageFontSize, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));
    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(typeof(HostText),
        new FrameworkPropertyMetadata(SystemFonts.MessageFontFamily, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure));

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public Brush? Foreground { get => (Brush?)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double FontSize { get => (double)GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    public FontFamily FontFamily { get => (FontFamily)GetValue(FontFamilyProperty); set => SetValue(FontFamilyProperty, value); }

    /// <summary>What there was room for.</summary>
    public string Drawn { get; private set; } = "";

    private FormattedText Lay(string text) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
        new Typeface(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), FontSize, Foreground ?? Brushes.Transparent,
        VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override Size MeasureOverride(Size available)
    {
        var text = Lay(Text ?? "");
        return new(Math.Min(Math.Ceiling(text.Width), available.Width), Math.Ceiling(text.Height));
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var whole = Text ?? "";
        var text = Lay(whole);
        for (var cut = 1; text.Width > ActualWidth + 0.5 && cut < whole.Length; cut++) text = Lay("…" + whole[cut..]);
        Drawn = text.Text;
        drawing.DrawText(text, new(0, Math.Max(0, (ActualHeight - text.Height) / 2)));
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(HostText owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetNameCore() => ((HostText)Owner).Text;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetClassNameCore() => nameof(HostText);
    }
}

/// <summary>Eight dots that step round while something loads. It has a timer only while it is on screen.</summary>
public sealed class Spinner : FrameworkElement
{
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(120) };
    private int step;

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Spinner),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public Brush? Foreground { get => (Brush?)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public Spinner()
    {
        (Width, Height, IsHitTestVisible) = (16, 16, false);
        timer.Tick += (_, _) => { step = (step + 1) % 8; InvalidateVisual(); };
        IsVisibleChanged += (_, _) => { if (IsVisible && Theme.Moves) timer.Start(); else timer.Stop(); };
        Unloaded += (_, _) => timer.Stop();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        var radius = Math.Min(ActualWidth, ActualHeight) / 2 - 2;
        for (var i = 0; i < 8; i++)
        {
            var turn = (i + step) * Math.PI / 4;
            drawing.PushOpacity(0.2 + 0.8 * i / 7);
            drawing.DrawEllipse(Foreground, null, new(middle.X + radius * Math.Cos(turn), middle.Y + radius * Math.Sin(turn)), 1.2, 1.2);
            drawing.Pop();
        }
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

/// <summary>A tab in the sidebar. It is a button that tells a screen reader it is a tab and whether it is the open one.</summary>
public sealed class TabButton : Button
{
    public static readonly DependencyProperty IsCurrentProperty = DependencyProperty.Register(nameof(IsCurrent), typeof(bool), typeof(TabButton),
        new PropertyMetadata(false, (d, e) =>
        {
            if ((bool)e.NewValue && UIElementAutomationPeer.FromElement((TabButton)d) is { } peer)
                peer.RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }));
    /// <summary>Where a dragged tab would land: "above", "below", "before", "behind" or empty.</summary>
    public static readonly DependencyProperty LandingProperty = DependencyProperty.Register(nameof(Landing), typeof(string), typeof(TabButton), new PropertyMetadata(""));

    public bool IsCurrent { get => (bool)GetValue(IsCurrentProperty); set => SetValue(IsCurrentProperty, value); }
    public string Landing { get => (string)GetValue(LandingProperty); set => SetValue(LandingProperty, value); }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(TabButton owner) : ButtonAutomationPeer(owner), ISelectionItemProvider
    {
        private TabButton Tab => (TabButton)Owner;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TabItem;
        protected override string GetClassNameCore() => nameof(TabButton);
        public override object GetPattern(PatternInterface pattern) => pattern == PatternInterface.SelectionItem ? this : base.GetPattern(pattern);
        // "3 of 12": where it is among the tabs of its list, without the names of groups.
        private (int At, int Of) Where()
        {
            DependencyObject? at = Tab;
            while (at is not null and not ItemsControl) at = VisualTreeHelper.GetParent(at);
            var tabs = (at as ItemsControl)?.Items.OfType<Ridge.Experience.Tab>().ToList() ?? [];
            return (tabs.FindIndex(t => t == Tab.DataContext) + 1, tabs.Count);
        }
        protected override int GetPositionInSetCore() => Where() is { At: > 0 and var at } ? at : base.GetPositionInSetCore();
        protected override int GetSizeOfSetCore() => Where() is { At: > 0, Of: var all } ? all : base.GetSizeOfSetCore();
        public bool IsSelected => Tab.IsCurrent;
        public IRawElementProviderSimple? SelectionContainer => null;
        public void Select()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            Tab.Dispatcher.BeginInvoke(Tab.OnClick);
        }
        public void AddToSelection() => Select();
        public void RemoveFromSelection() => throw new InvalidOperationException();
    }
}

/// <summary>A panel that tells a screen reader it is a dialog, and which one.</summary>
public sealed class DialogFrame : Border
{
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);
    private sealed class Peer(DialogFrame owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;
        protected override string GetClassNameCore() => nameof(DialogFrame);
        protected override bool IsDialogCore() => true;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}

public sealed class Shown : IValueConverter
{
    /// <summary>Visible when true, not empty or not null. "not" as the parameter turns it round.</summary>
    public object Convert(object? value, Type type, object? parameter, CultureInfo culture)
    {
        var yes = value switch { bool b => b, string s => s.Length > 0, int n => n > 0, null => false, _ => true };
        return yes ^ parameter is "not" ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Visible when the value's name is one of the parameter's, separated by a bar.</summary>
public sealed class Is : IValueConverter
{
    public object Convert(object? value, Type type, object? parameter, CultureInfo culture)
    {
        var yes = (parameter as string)?.Split('|').Contains(value?.ToString()) == true;
        return type == typeof(Visibility) ? yes ? Visibility.Visible : Visibility.Collapsed : yes;
    }
    public object ConvertBack(object value, Type type, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>A workspace colour by name. A resource reference, so it follows a contrast theme that is turned on later.</summary>
public static class Tint
{
    public static readonly DependencyProperty NameProperty = DependencyProperty.RegisterAttached("Name", typeof(string), typeof(Tint),
        new PropertyMetadata(null, (d, e) =>
        {
            if (e.NewValue is string name)
                ((FrameworkElement)d).SetResourceReference(d is System.Windows.Shapes.Shape ? System.Windows.Shapes.Shape.FillProperty : DotGlyph.ForegroundProperty, $"Tint.{name}");
        }));
    public static string? GetName(DependencyObject d) => (string?)d.GetValue(NameProperty);
    public static void SetName(DependencyObject d, string? value) => d.SetValue(NameProperty, value);
}

/// <summary>Equal columns, as many as fit at the least width, and rows of equal height.</summary>
public sealed class Tiles : Panel
{
    public double Least { get; set; } = 160;
    public double Gap { get; set; } = 8;

    private (int Columns, double Width) Fit(double width)
    {
        var columns = double.IsInfinity(width) ? InternalChildren.Count
            : Math.Clamp((int)((width + Gap) / (Least + Gap)), 1, Math.Max(1, InternalChildren.Count));
        return (Math.Max(1, columns), double.IsInfinity(width) ? Least : (width - Gap * (Math.Max(1, columns) - 1)) / Math.Max(1, columns));
    }

    protected override Size MeasureOverride(Size available)
    {
        var (columns, width) = Fit(available.Width);
        var tall = 0d;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new(width, double.PositiveInfinity));
            tall = Math.Max(tall, child.DesiredSize.Height);
        }
        var rows = (InternalChildren.Count + columns - 1) / columns;
        return new(columns * (width + Gap) - Gap, Math.Max(0, rows * (tall + Gap) - Gap));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var (columns, width) = Fit(final.Width);
        var tall = InternalChildren.Cast<UIElement>().Select(c => c.DesiredSize.Height).DefaultIfEmpty().Max();
        for (var i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new(i % columns * (width + Gap), i / columns * (tall + Gap), width, tall));
        return final;
    }
}
