namespace Ridge.Experience;

/// <summary>A place inside the page area, in interface units.</summary>
public readonly record struct Box(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public bool Overlaps(Box other) => X < other.Right && other.X < Right && Y < other.Y + other.Height && other.Y < Y + Height;
}

/// <summary>
/// Where the pages and what Ridge draws around them go. Both sides ask here, so they cannot disagree: a web view
/// covers whatever is drawn under it, and the name of its site must never be what is covered.
/// </summary>
/// <param name="FirstHead">The line above the first page that names its site. Empty when the toolbar already does.</param>
/// <param name="First">The first page.</param>
/// <param name="Gutter">Between the pages. The divider is here, beside the pages and never over them.</param>
/// <param name="SecondHead">The line above the second page.</param>
/// <param name="Second">The second page.</param>
public sealed record PaneLayout(Box FirstHead, Box First, Box Gutter, Box SecondHead, Box Second)
{
    public const double Head = 36, Between = 8, Least = 320, MinShare = 0.25, MaxShare = 0.75;

    /// <summary>Whether two pages have room beside each other. Smaller ones would hide too much of a site's name.</summary>
    public static bool Fits(double width, double scale) => width >= (2 * Least * scale) + (Between * scale);

    /// <param name="width">Of the page area.</param>
    /// <param name="height">Of the page area.</param>
    /// <param name="wanted">How wide the page should be, or 0 for all of it. It stands in the middle and is never wider than its area.</param>
    public static PaneLayout One(double width, double height, double wanted = 0)
    {
        var wide = wanted > 0 ? Math.Min(wanted, width) : width;
        return new(default, new(Math.Floor((width - wide) / 2), 0, wide, height), default, default, default);
    }

    /// <param name="width">Of the page area.</param>
    /// <param name="height">Of the page area.</param>
    /// <param name="share">How much of the width the first page has.</param>
    /// <param name="scale">The interface size.</param>
    /// <param name="heads">Whether the first page has a line of its own. The second always has one.</param>
    public static PaneLayout Two(double width, double height, double share, double scale, bool heads)
    {
        var gutter = Math.Round(Between * scale);
        var head = Math.Min(Math.Round(Head * scale), height);
        var room = Math.Max(0, width - gutter);
        var least = Math.Min(Least * scale, room / 2);
        var left = Math.Round(Math.Clamp(room * Math.Clamp(share, MinShare, MaxShare), least, room - least));
        var top = heads ? head : 0;
        var second = left + gutter;
        return new(heads ? new(0, 0, left, head) : default, new(0, top, left, height - top), new(left, 0, gutter, height),
            new(second, 0, room - left, head), new(second, head, room - left, height - head));
    }
}
