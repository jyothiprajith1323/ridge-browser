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
    private double each = Most;

    public static readonly DependencyProperty RoomProperty = DependencyProperty.Register(nameof(Room), typeof(double), typeof(Strip),
        new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double Room { get => (double)GetValue(RoomProperty); set => SetValue(RoomProperty, value); }

    /// <summary>What is visible at once. A tab is never wider, so that the open one can always be seen whole.</summary>
    public static readonly DependencyProperty ViewProperty = DependencyProperty.Register(nameof(View), typeof(double), typeof(Strip),
        new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsMeasure));
    public double View { get => (double)GetValue(ViewProperty); set => SetValue(ViewProperty, value); }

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
        each = tabs == 0 || double.IsInfinity(Room) ? Most : Math.Floor(Math.Clamp((Room - used) / tabs, Math.Clamp(View, 92, Least), Most));
        foreach (UIElement child in InternalChildren)
        {
            if (!IsTab(child)) continue;
            child.Measure(new(each, available.Height));
            tall = Math.Max(tall, child.DesiredSize.Height);
        }
        return new(used + tabs * each, tall);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var x = 0d;
        foreach (UIElement child in InternalChildren)
        {
            var width = IsTab(child) ? each : child.DesiredSize.Width;
            child.Arrange(new(x, 0, width, final.Height));
            x += width;
        }
        return final;
    }
}
