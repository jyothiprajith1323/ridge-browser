namespace Ridge.Shell.Policy;

/// <summary>Why a tab's page is kept in memory.</summary>
public enum Kept { OnScreen, NotLoaded, NotKnownSafe, Audible, Downloading, Asking, Edited }

/// <summary>
/// What the host knows about a page before giving it up. Null means that it does not know, and a page is
/// never given up on a guess.
/// </summary>
/// <param name="OnScreen">It is the open tab, also behind settings or a dialog.</param>
/// <param name="Loaded">Its last load finished and was allowed.</param>
/// <param name="Restorable">Loading its address again gives the same page. True only for a page that says so itself in the application's own list.</param>
/// <param name="Audible">It is playing sound.</param>
/// <param name="Downloading">A download it began has not ended.</param>
/// <param name="Asking">It waits for an answer about a permission.</param>
/// <param name="Edited">It holds something the person typed or chose.</param>
public readonly record struct PageFacts(
    bool OnScreen, bool Loaded, bool Restorable, bool? Audible, bool? Downloading, bool? Asking, bool? Edited);

/// <summary>
/// Whether a tab's page may be taken out of memory and loaded again later. This is an experiment and is
/// off in the application. Only packaged pages can be marked restorable, and they have no fields: finding
/// out what a person typed in an ordinary page is not solved here, so such a page always stays.
/// </summary>
public static class Unloading
{
    /// <returns>Null when it may go, otherwise the first reason to keep it.</returns>
    public static Kept? Reason(PageFacts page) =>
        page.OnScreen ? Kept.OnScreen
        : !page.Loaded ? Kept.NotLoaded
        : !page.Restorable ? Kept.NotKnownSafe
        : page.Audible is not false ? Kept.Audible
        : page.Downloading is not false ? Kept.Downloading
        : page.Asking is not false ? Kept.Asking
        : page.Edited is not false ? Kept.Edited
        : null;
}
