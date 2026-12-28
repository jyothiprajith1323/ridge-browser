namespace Ridge.Experience;

/// <summary>
/// Tells a new press of a command key inside a page from the same key held down. The web view hands its keys on
/// without saying that they repeat, so a held Ctrl+T would open one tab after another.
/// </summary>
public sealed class HeldKey
{
    /// <summary>
    /// The release can be lost when the focus moves away while the key is down, so a key that has been quiet for
    /// longer than this is a new press. The longest first delay that Windows offers is one second.
    /// </summary>
    public const long Quiet = 1200;

    private (int Key, int With)? down;
    private long last;

    /// <summary>Whether this is the key that already ran its command and has not been let go. Times are in milliseconds.</summary>
    public bool Again(int key, int with, long now)
    {
        if (down != (key, with)) return false;
        if (now - last > Quiet) { down = null; return false; }
        last = now;
        return true;
    }

    /// <summary>A command key was taken from a page.</summary>
    public void Press(int key, int with, long now) => (down, last) = ((key, with), now);

    public void Release(int key) { if (down?.Key == key) down = null; }

    /// <summary>The window is no longer in front, so it does not hear the release.</summary>
    public void Forget() => down = null;
}
