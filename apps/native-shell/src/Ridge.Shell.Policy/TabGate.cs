namespace Ridge.Shell.Policy;

/// <summary>
/// Whether a tab's content may be on screen. Content is hidden unless the last allowed navigation
/// has completed successfully and the view's own source is still the tab's page.
/// </summary>
public sealed class TabGate(FixtureTab tab)
{
    public const string Blocked = "BLOCKED";

    private ulong? pending;
    private bool failed;
    private bool settled;

    public FixtureTab Tab { get; } = tab;
    public bool Visible { get; private set; }

    /// <summary>The origin line. It comes from the view's source only, never from page content.</summary>
    public string Origin => Visible ? $"LOCAL FIXTURE · {Tab.Host}" : Blocked;

    /// <summary>What to show where the page would be while it is hidden.</summary>
    public string Notice =>
        Visible ? ""
        : failed ? "This page stopped. Close Ridge and start it again."
        : pending is not null || !settled ? "Loading a local page…"
        : "This page is blocked, so it is not shown.";

    /// <returns>Whether to let the navigation proceed. A refused one leaves the page as it is.</returns>
    public bool Starting(ulong navigation, string uri)
    {
        if (failed || !Tab.MayNavigate(uri)) return false;
        pending = navigation;
        Visible = false;
        return true;
    }

    public void Completed(ulong navigation, bool success, string source)
    {
        if (navigation != pending) return; // cancelled or stale
        pending = null;
        settled = true;
        Visible = !failed && success && Tab.MayNavigate(source);
    }

    public void SourceChanged(string source)
    {
        if (!Tab.MayNavigate(source)) Visible = false;
    }

    /// <summary>A process failed. The tab stays hidden until the application restarts.</summary>
    public void Fail()
    {
        failed = true;
        pending = null;
        Visible = false;
    }
}
