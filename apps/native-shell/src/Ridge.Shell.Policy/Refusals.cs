namespace Ridge.Shell.Policy;

/// <summary>What the window refused. The names appear in test results; people see <see cref="Refusals"/>.</summary>
public enum Denied
{
    Navigation, FrameNavigation, Resource, Popup, Permission, Certificate, ExternalScheme, Download,
    BasicAuthentication, ClientCertificate, ScriptDialog, Fullscreen, ScreenCapture, SaveAs, WindowClose,
}

public static class Refusals
{
    /// <summary>The status line for a refusal. Fixed text only: never an address or words from the page.</summary>
    public static string Describe(string tab, Denied kind) => $"Blocked in {tab}: " + kind switch
    {
        Denied.Navigation => "a link or page outside this tab.",
        Denied.FrameNavigation => "a page inside the page.",
        Denied.Resource => "a file from outside this tab.",
        Denied.Popup => "a new window.",
        Denied.Permission => "a request for a permission, such as location or camera.",
        Denied.Certificate => "a site whose certificate is not valid.",
        Denied.ExternalScheme => "opening another app.",
        Denied.Download => "a download.",
        Denied.BasicAuthentication => "a request for a user name and password.",
        Denied.ClientCertificate => "a request for one of your certificates.",
        Denied.ScriptDialog => "a pop-up message.",
        Denied.Fullscreen => "covering the whole screen.",
        Denied.ScreenCapture => "a request to record the screen.",
        Denied.SaveAs => "saving the page.",
        Denied.WindowClose => "the page closing this window.",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

/// <summary>
/// The engine also asks for the file of a navigation that was just refused. That request is refused
/// too, but it is the same event to a person, so it is not shown or spoken a second time.
/// </summary>
public sealed class RefusedNavigation
{
    private string? address;

    public void Refused(string uri) => address = WithoutFragment(uri);

    /// <returns>Whether this is the refused navigation's own request. True once for each refusal.</returns>
    public bool IsOwnRequest(string uri)
    {
        if (address is null || address != WithoutFragment(uri)) return false;
        address = null;
        return true;
    }

    private static string WithoutFragment(string uri) => uri.Split('#', 2)[0];
}

/// <summary>
/// Limits how often refusals are spoken, so that a page refused in a loop cannot keep a screen reader
/// talking. The first is spoken at once; during the pause that follows, only the latest is kept, and
/// it is spoken when the pause ends. The status line itself always shows the latest.
/// </summary>
public sealed class AnnouncementPace
{
    private bool pausing;
    private bool waiting;

    /// <returns>Whether to speak now, and so to start a pause.</returns>
    public bool Offer()
    {
        if (pausing) { waiting = true; return false; }
        return pausing = true;
    }

    /// <returns>Whether something waited: speak it and pause again. Otherwise the pause is over.</returns>
    public bool PauseEnded()
    {
        pausing = waiting;
        waiting = false;
        return pausing;
    }
}
