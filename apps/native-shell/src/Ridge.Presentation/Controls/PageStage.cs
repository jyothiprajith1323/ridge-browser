using System.Windows;
using System.Windows.Controls;

namespace Ridge.Presentation.Controls;

/// <summary>
/// Holds the engine's web views, one for each tab, and only gives them a place. It never changes a view's
/// Visibility and never moves one to another parent: the engine alone shows and hides. It stays visible itself,
/// because a view under a hidden parent may never finish starting.
/// </summary>
/// <remarks>
/// A web view is a separate native window that covers anything WPF draws in the same place. So a view without a
/// place is laid out far outside the window: even if it is visible it covers nothing. It keeps its last size,
/// so its page is not laid out again each time another tab is opened.
/// </remarks>
public sealed class PageStage : Panel
{
    private const double Outside = -10000;
    private readonly Dictionary<Guid, FrameworkElement> views = [];
    private readonly Dictionary<FrameworkElement, Size> sizes = [];
    private Guid? placed;

    /// <summary>Adding a second view for the same tab is a mistake in the host, so it throws.</summary>
    public void Add(Guid tab, FrameworkElement view)
    {
        ArgumentNullException.ThrowIfNull(view);
        views.Add(tab, view);
        Children.Add(view);
    }

    /// <summary>Takes the view out without disposing it. Does nothing for a tab that has none.</summary>
    public void Remove(Guid tab)
    {
        if (!views.Remove(tab, out var view)) return;
        sizes.Remove(view);
        Children.Remove(view);
    }

    /// <summary>The tab that is open gets the whole area, before its view exists and whatever state it is in.</summary>
    internal void Place(Guid? tab)
    {
        if (placed == tab) return;
        placed = tab;
        InvalidateMeasure();
        InvalidateArrange();
    }

    /// <summary>Put the focus in the page that is on screen.</summary>
    /// <returns>False when there is none, or it did not take the focus.</returns>
    public bool FocusPage() => placed is { } tab && views.TryGetValue(tab, out var view) && view.IsVisible && view.Focus();

    private bool Placed(UIElement view) => placed is { } tab && views.TryGetValue(tab, out var open) && ReferenceEquals(open, view);

    private Size SizeOf(UIElement view, Size whole) =>
        !Placed(view) && sizes.TryGetValue((FrameworkElement)view, out var last) ? last : whole;

    protected override Size MeasureOverride(Size available)
    {
        // The stage fills its cell and asks for nothing, so a page can never make the window larger.
        var whole = new Size(double.IsInfinity(available.Width) ? 0 : available.Width, double.IsInfinity(available.Height) ? 0 : available.Height);
        foreach (UIElement view in InternalChildren) view.Measure(SizeOf(view, whole));
        return default;
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (UIElement view in InternalChildren)
        {
            var size = SizeOf(view, final);
            view.Arrange(new(new Point(Placed(view) ? 0 : Outside, 0), size));
            sizes[(FrameworkElement)view] = size;
        }
        return final;
    }
}
