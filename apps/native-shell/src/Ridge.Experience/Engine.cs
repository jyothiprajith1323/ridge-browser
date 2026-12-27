namespace Ridge.Experience;

/// <summary>NotStarted is a new tab, or a restored one that has not been selected yet.</summary>
public enum PageState { NotStarted, Loading, Ready, Blocked, Failed, Offline }

/// <summary>How the engine describes the connection. The chrome never works this out for itself.</summary>
public enum Trust { None, Local, Secure, Problem }

/// <summary>What the engine says about one tab. <paramref name="Origin"/> is the only source of the origin shown.</summary>
public sealed record EngineReport(
    PageState State, string Origin, string Address, string Title, Trust Trust = Trust.None,
    bool CanGoBack = false, bool CanGoForward = false, bool Audible = false, bool Muted = false,
    bool Suspended = false, string? Notice = null);

/// <summary>Which browser data is in use. It carries no path and no credential.</summary>
public sealed record ProfileContext(string Id, string Name, bool Temporary);

/// <summary>What an engine can do. Controls for anything missing are disabled and say why.</summary>
[Flags]
public enum Ability
{
    None = 0, Navigate = 1, History = 2, Reload = 4, Mute = 8, Suspend = 16, Downloads = 32, Permissions = 64,
    /// <summary>Two views on screen at once, each with its own checks and its own origin.</summary>
    Split = 128,
    /// <summary>It can tell a Shift+click on a link from every other way a page asks for a window.</summary>
    Peek = 256,
    /// <summary>The size of a page can be changed.</summary>
    Zoom = 512,
}

/// <summary>The one interface between the chrome and a browser engine. Events arrive on the interface thread.</summary>
public interface IEngine
{
    /// <summary>Shown beside anything the engine drives. True only for the design preview.</summary>
    bool Simulated { get; }
    Ability Abilities { get; }
    ProfileContext Profile { get; }

    /// <summary>
    /// The one tab whose view may be visible, or null for none: at home, in settings, under an overlay, and
    /// while a page is loading or refused. The engine keeps a view hidden unless its own checks also agree.
    /// </summary>
    void Show(Guid? tab);

    /// <summary>
    /// The same for a split view: the only tabs whose views may be visible. Either can be null while its page is
    /// not ready. Called with a second tab only when <see cref="Ability.Split"/> or <see cref="Ability.Peek"/> is reported.
    /// </summary>
    void Show(Guid? first, Guid? second) => Show(first);

    /// <summary>How long a tab is off screen before it is put to sleep, or null when that never happens by itself.</summary>
    TimeSpan? SleepsAfter => null;

    /// <summary>Null when the address may be opened, otherwise the sentence shown instead. Must not use the network.</summary>
    string? Refusal(string address);

    /// <summary>Checks the address again, whatever <see cref="Refusal"/> said. Called when a tab is first selected.</summary>
    void Open(Guid tab, string address);
    void Back(Guid tab);
    void Forward(Guid tab);
    void Reload(Guid tab);
    void Stop(Guid tab);
    void SetMuted(Guid tab, bool muted);
    void Suspend(Guid tab);
    /// <summary>Larger (1), smaller (-1) or back to 100 % (0). Called only when <see cref="Ability.Zoom"/> is reported.</summary>
    void Zoom(Guid tab, int step) { }
    /// <summary>Safe to call for a tab that was never opened.</summary>
    void Close(Guid tab);

    event Action<Guid, EngineReport>? Reported;
    /// <summary>A page asked for something and was refused, and stays open. The host's words, never the page's.</summary>
    event Action<Guid, string>? Refused;
    /// <summary>The person put the focus in this tab's view.</summary>
    event Action<Guid>? Focused { add { } remove { } }
    /// <summary>
    /// The person Shift+clicked a link: the tab it is in, and its address. Raised only for a real click and an
    /// address <see cref="Refusal"/> allows. Every other request for a window stays refused.
    /// </summary>
    event Action<Guid, string>? PeekWanted { add { } remove { } }
}

/// <summary>No engine at all: every address is refused and every engine control is disabled.</summary>
public sealed class NoEngine : IEngine
{
    public bool Simulated => false;
    public Ability Abilities => Ability.None;
    public ProfileContext Profile { get; } = new("none", "Temporary", true);
    public void Show(Guid? tab) { }
    public string? Refusal(string address) => "No page engine is connected, so nothing was opened.";
    public void Open(Guid tab, string address) { }
    public void Back(Guid tab) { }
    public void Forward(Guid tab) { }
    public void Reload(Guid tab) { }
    public void Stop(Guid tab) { }
    public void SetMuted(Guid tab, bool muted) { }
    public void Suspend(Guid tab) { }
    public void Close(Guid tab) { }
    public event Action<Guid, EngineReport>? Reported { add { } remove { } }
    public event Action<Guid, string>? Refused { add { } remove { } }
}
