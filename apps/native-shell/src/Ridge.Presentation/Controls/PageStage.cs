using System.Windows;
using System.Windows.Controls;
using Ridge.Experience;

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
    private Guid? first, second;
    private Func<Size, PaneLayout> layout = size => PaneLayout.One(size.Width, size.Height);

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

    /// <summary>The open pages get their places, before their views exist and whatever state they are in.</summary>
    internal void Place(Guid? one, Guid? other, Func<Size, PaneLayout> places)
    {
        (first, second, layout) = (one, other, places);
        InvalidateMeasure();
        InvalidateArrange();
    }

    /// <summary>Put the focus in a page that is on screen: the given one, or the first.</summary>
    /// <returns>False when there is none, or it did not take the focus.</returns>
    public bool FocusPage(Guid? tab = null) =>
        (tab ?? first) is { } id && (id == first || id == second) && views.TryGetValue(id, out var view) && view.IsVisible && view.Focus();

    /// <summary>
    /// Whether the focus is in this tab's view. A web view is a window of its own, so WPF can say that nothing has
    /// the focus while a person types in it. The view is asked too.
    /// </summary>
    internal bool Holds(Guid tab) => views.TryGetValue(tab, out var view)
        && (view.IsKeyboardFocusWithin || (view is System.Windows.Interop.IKeyboardInputSink sink && sink.HasFocusWithin()));

    private bool Is(UIElement view, Guid? tab) => tab is { } id && views.TryGetValue(id, out var open) && ReferenceEquals(open, view);

    /// <summary>The view's place, or one outside the window with its last size.</summary>
    private Rect PlaceOf(UIElement view, Size whole)
    {
        var at = layout(whole);
        var box = Is(view, first) ? at.First : Is(view, second) ? at.Second : (Box?)null;
        if (box is { } b) return new(b.X, b.Y, b.Width, b.Height);
        return new(new Point(Outside, 0), sizes.TryGetValue((FrameworkElement)view, out var last) ? last : whole);
    }

    protected override Size MeasureOverride(Size available)
    {
        // The stage fills its cell and asks for nothing, so a page can never make the window larger.
        var whole = new Size(double.IsInfinity(available.Width) ? 0 : available.Width, double.IsInfinity(available.Height) ? 0 : available.Height);
        foreach (UIElement view in InternalChildren) view.Measure(PlaceOf(view, whole).Size);
        return default;
    }

    protected override Size ArrangeOverride(Size final)
    {
        foreach (UIElement view in InternalChildren)
        {
            var place = PlaceOf(view, final);
            view.Arrange(place);
            sizes[(FrameworkElement)view] = place.Size;
        }
        return final;
    }
}
