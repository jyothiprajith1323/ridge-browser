namespace Ridge.Shell.Policy;

/// <summary>
/// When a tab that is not on screen has waited long enough to be put to sleep. It only keeps the time:
/// the host checks that the tab may sleep, asks the engine, and says what happened. Times are readings
/// of any clock that only goes forward.
/// </summary>
public sealed class TabSleep(int tabs, TimeSpan after)
{
    /// <summary>The same wait as Edge's default since version 152.</summary>
    public static readonly TimeSpan Default = TimeSpan.FromMinutes(15);

    /// <summary>When the wait of each tab began. Null when it is on screen, asleep or not started.</summary>
    private readonly TimeSpan?[] since = new TimeSpan?[tabs];

    /// <summary>The tab is no longer on screen. Saying it again does not start the wait again.</summary>
    public void Left(int tab, TimeSpan now) => since[tab] ??= now;

    /// <summary>The tab is on screen, or asleep: there is nothing to wait for.</summary>
    public void Settled(int tab) => since[tab] = null;

    /// <summary>It could not sleep now, so it waits the full time again.</summary>
    public void Again(int tab, TimeSpan now)
    {
        if (since[tab] is not null) since[tab] = now;
    }

    public IReadOnlyList<int> Due(TimeSpan now) =>
        [.. Enumerable.Range(0, since.Length).Where(tab => since[tab] is { } start && now - start >= after)];

    /// <returns>How long until a tab is due, zero if one is, or null when none is waiting.</returns>
    public TimeSpan? Wait(TimeSpan now)
    {
        if (since.Min() is not { } first) return null;
        var left = first + after - now;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }
}
