namespace Ridge.Experience;

/// <summary>
/// Tells a new press of a command key from the same key held down. A web view hands its keys on without saying that
/// they repeat, and a command can move the focus into a page or out of it while the key is down. So a held Ctrl+T
/// would open one tab after another.
/// </summary>
public sealed class HeldKey
{
    /// <summary>
    /// Used only when the keyboard could not be asked: a key that has been quiet for longer than this is a new press.
    /// The longest first delay that Windows offers is one second.
    /// </summary>
    public const long Quiet = 1200;
    /// <summary>Presses can still be on their way out of the page when the key is up already.</summary>
    public const long Late = 250;

    private (int Key, int With)? down;
    private long last;
    private bool seen, up;

    /// <summary>The key to ask the keyboard about, or null.</summary>
    public int? Watched => down?.Key;

    /// <summary>Whether this is the key that already ran its command and has not been let go. Times are in milliseconds.</summary>
    /// <param name="isDown">What the keyboard says now.</param>
    public bool Again(int key, int with, long now, bool isDown = false)
    {
        if (down != (key, with)) return false;
        // It was up and is down again, so this is a second press. Up still, it is a late one of the first.
        if (up && isDown) { down = null; return false; }
        // However long the window was busy, a key that was seen down stays down until it is seen up.
        if (!seen && now - last > Quiet) { down = null; return false; }
        last = now;
        return true;
    }

    /// <summary>A command key was taken.</summary>
    /// <param name="isDown">The keyboard says it is down. False when it was let go already or cannot be asked.</param>
    public void Press(int key, int with, long now, bool isDown = false) => (down, last, seen, up) = ((key, with), now, isDown, !isDown);

    /// <summary>What the keyboard says now. This is how a release is noticed that no window heard.</summary>
    public void Look(bool isDown, long now)
    {
        if (isDown) return;
        up = true;
        if (now - last > (seen ? Late : Quiet)) down = null;
    }

    public void Release(int key) { if (down?.Key == key) down = null; }

    /// <summary>The window is no longer in front, so it does not hear the release.</summary>
    public void Forget() => down = null;
}
