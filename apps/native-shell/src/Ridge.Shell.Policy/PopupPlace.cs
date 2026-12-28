namespace Ridge.Shell.Policy;

/// <summary>A rectangle on the screen, in pixels.</summary>
public readonly record struct Box(int Left, int Top, int Right, int Bottom);

/// <summary>
/// Where a window that the engine opened for a page may be. A list, a suggestion or a tooltip holds the page's
/// own text, so it must not lie over the origin.
/// </summary>
public static class PopupPlace
{
    /// <summary>The new top edge for a popup that lies over the bar, or null when it may stay where it is.</summary>
    /// <param name="popup">The popup.</param>
    /// <param name="bar">The part of the window above the page, with the origin in it.</param>
    public static int? Moved(Box popup, Box bar)
    {
        var some = popup.Right > popup.Left && popup.Bottom > popup.Top && bar.Right > bar.Left && bar.Bottom > bar.Top;
        var over = popup.Left < bar.Right && popup.Right > bar.Left && popup.Top < bar.Bottom && popup.Bottom > bar.Top;
        return some && over ? bar.Bottom : null;
    }
}
