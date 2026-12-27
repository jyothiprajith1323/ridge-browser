namespace Ridge.Shell.Policy;

public enum GateState { Loading, Shown, Blocked, Failed }

/// <summary>
/// Whether a tab's content may be on screen. Content is hidden unless the last allowed navigation
/// has completed successfully and the view's own source is still one of the tab's pages.
/// </summary>
public sealed class TabGate(FixtureTab tab)
{
    public const string Blocked = "BLOCKED";

    private ulong? pending;
    private bool failed;
    private bool settled;

    public FixtureTab Tab { get; } = tab;
    public bool Visible { get; private set; }

    public GateState State =>
        Visible ? GateState.Shown
        : failed ? GateState.Failed
        : pending is not null || !settled ? GateState.Loading
        : GateState.Blocked;

    /// <summary>The origin line. It comes from the view's source only, never from page content.</summary>
    public string Origin => Visible ? $"LOCAL FIXTURE · {Tab.Host}" : Blocked;

    /// <summary>What to show where the page would be while it is hidden.</summary>
    public string Notice => State switch
    {
        GateState.Shown => "",
        GateState.Failed => "This page stopped.",
        GateState.Loading => "Loading a local page…",
        _ => "This page is blocked, so it is not shown.",
    };

    /// <returns>Whether to let the navigation proceed. A refused one leaves the page as it is.</returns>
    public bool Starting(ulong navigation, string uri)
    {
        if (failed || !Tab.MayNavigate(uri)) return false;
        pending = navigation;
        Visible = false;
        return true;
    }

    /// <returns>Whether this was the navigation being waited for.</returns>
    public bool Completed(ulong navigation, bool success, string source)
    {
        if (navigation != pending) return false; // cancelled or stale
        pending = null;
        settled = true;
        Visible = !failed && success && Tab.MayNavigate(source);
        return true;
    }

    public void SourceChanged(string source)
    {
        if (!Tab.MayNavigate(source)) Visible = false;
    }

    /// <summary>A process failed. This gate stays shut: only a new view with a new gate shows the tab again.</summary>
    public void Fail()
    {
        failed = true;
        pending = null;
        Visible = false;
    }
}
