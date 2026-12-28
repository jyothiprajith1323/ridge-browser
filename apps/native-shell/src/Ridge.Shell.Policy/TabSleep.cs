namespace Ridge.Shell.Policy;

/// <summary>
/// When a tab that is not on screen has waited long enough to be put to sleep. It only keeps the time:
/// the host checks that the tab may sleep, asks the engine, and says what happened. Times are readings
/// of any clock that only goes forward.
/// </summary>
public sealed class TabSleep<TTab>(TimeSpan after) where TTab : notnull
{
    /// <summary>When the wait of each tab began. A tab that is on screen, asleep or not started has none.</summary>
    private readonly Dictionary<TTab, TimeSpan> since = [];

    public TimeSpan After => after;

    /// <summary>The tab is no longer on screen. Saying it again does not start the wait again.</summary>
    public void Left(TTab tab, TimeSpan now) => since.TryAdd(tab, now);

    /// <summary>The tab is on screen, asleep or closed: there is nothing to wait for.</summary>
    public void Settled(TTab tab) => since.Remove(tab);

    /// <summary>It could not sleep now, so it waits the full time again.</summary>
    public void Again(TTab tab, TimeSpan now)
    {
        if (since.ContainsKey(tab)) since[tab] = now;
    }

    public IReadOnlyList<TTab> Due(TimeSpan now) =>
        [.. since.Where(wait => now - wait.Value >= after).OrderBy(wait => wait.Value).Select(wait => wait.Key)];

    /// <returns>How long until a tab is due, zero if one is, or null when none is waiting.</returns>
    public TimeSpan? Wait(TimeSpan now)
    {
        if (since.Count == 0) return null;
        var left = since.Values.Min() + after - now;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }
}

public static class TabSleep
{
    /// <summary>The same wait as Edge's default since version 152.</summary>
    public static readonly TimeSpan Default = TimeSpan.FromMinutes(15);
}
