using System.Windows;
using System.Windows.Controls;
using Ridge.Experience;

namespace Ridge.Presentation.Controls;

/// <summary>
/// Tabs and group names in one row. Tabs share what is left of <see cref="Room"/>, between a least and a most
/// width. When even the least does not fit, the row is wider than its room and its list scrolls.
/// </summary>
public sealed class Strip : Panel
{
    private const double Least = 140, Most = 208;
    /// <summary>The open tab and one with sound have more buttons, and their site must stay readable beside them.</summary>
    private const double Open = 184;
    private double each = Most, open = Most;
    private int before;
    private bool held;

    public static readonly DependencyProperty RoomProperty = DependencyProperty.Register(nameof(Room), typeof(double), typeof(Strip),
        new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double Room { get => (double)GetValue(RoomProperty); set => SetValue(RoomProperty, value); }

    /// <summary>What is visible at once. A tab is never wider, so that the open one can always be seen whole.</summary>
    public static readonly DependencyProperty ViewProperty = DependencyProperty.Register(nameof(View), typeof(double), typeof(Strip),
        new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double View { get => (double)GetValue(ViewProperty); set => SetValue(ViewProperty, value); }

    internal static bool NeedsMore(object? data) => data is Tab tab && (tab.Current || tab.ShowsSound);
    private double Wide(UIElement child) => NeedsMore((child as FrameworkElement)?.DataContext) ? open : each;

    /// <summary>Tabs keep their width while the pointer is here, so that the next close button comes under it.</summary>
    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (held) { held = false; InvalidateMeasure(); }
    }

    private static bool IsTab(UIElement child) => (child as FrameworkElement)?.DataContext is Tab;

    protected override Size MeasureOverride(Size available)
    {
        var (used, tall, tabs) = (0d, 0d, 0);
        foreach (UIElement child in InternalChildren)
        {
            if (IsTab(child)) { tabs++; continue; }
            child.Measure(new(160, available.Height));
            used += child.DesiredSize.Width;
            tall = Math.Max(tall, child.DesiredSize.Height);
        }
        held = IsMouseOver && tabs > 0 && (tabs < before || (held && tabs == before));
        before = tabs;
        if (!held)
        {
            var least = Math.Clamp(View, 92, Least);
            double Share(double room, int among) => among == 0 || double.IsInfinity(room) ? Most : Math.Floor(Math.Clamp(room / among, least, Most));
            each = open = Share(Room - used, tabs);
            var wanted = Math.Clamp(View, 92, Open);
            var more = InternalChildren.OfType<FrameworkElement>().Count(c => NeedsMore(c.DataContext));
            if (each < wanted && more > 0) (open, each) = (wanted, Share(Room - used - (more * wanted), tabs - more));
        }
        var along = used;
        foreach (UIElement child in InternalChildren)
        {
            if (!IsTab(child)) continue;
            child.Measure(new(Wide(child), available.Height));
            along += Wide(child);
            tall = Math.Max(tall, child.DesiredSize.Height);
        }
        return new(along, tall);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var x = 0d;
        foreach (UIElement child in InternalChildren)
        {
            var width = IsTab(child) ? Wide(child) : child.DesiredSize.Width;
            child.Arrange(new(x, 0, width, final.Height));
            x += width;
        }
        return final;
    }
}
