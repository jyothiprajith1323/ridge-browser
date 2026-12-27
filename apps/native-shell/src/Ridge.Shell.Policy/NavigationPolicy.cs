namespace Ridge.Shell.Policy;

/// <summary>Why a tab may or may not go somewhere. The default value is a refusal.</summary>
public enum Verdict
{
    /// <summary>The address is not this tab's own page.</summary>
    OutsideTab,
    /// <summary>The tab itself is not one the application ships, whatever address it asks for.</summary>
    NotPackaged,
    /// <summary>Back or forward with nowhere to go.</summary>
    NoEntry,
    /// <summary>The tab is closed or never existed.</summary>
    NoTab,
    /// <summary>The browser process stopped. Only a restart of the application helps.</summary>
    EngineStopped,
    Allowed,
}

/// <summary>
/// The one decision behind navigate, reload, back and forward. There is no public constructor and no
/// setting, so the application cannot make a looser policy than the one below.
/// </summary>
/// <remarks>
/// General browsing is not here on purpose: 0.11 is not accepted. Its future rules (HTTPS only, private
/// and loopback destinations refused for agents, redirects checked again at every hop) belong with the
/// gate in docs/V0_12_REQUIREMENTS.md.
/// </remarks>
public sealed class NavigationPolicy
{
    private NavigationPolicy() { }

    /// <summary>Each tab may open its own packaged page and nothing else.</summary>
    public static NavigationPolicy PackagedOnly { get; } = new();

    /// <param name="tab">The tab that asks.</param>
    /// <param name="address">Where it would go, or null when there is no such history entry.</param>
    public Verdict Decide(FixtureTab tab, string? address)
    {
        if (address is null) return Verdict.NoEntry;
        // Anyone can build a FixtureTab for any address, so the tab's own word is not enough.
        if (!Fixtures.Tabs.Contains(tab)) return Verdict.NotPackaged;
        return tab.MayNavigate(address) ? Verdict.Allowed : Verdict.OutsideTab;
    }
}
