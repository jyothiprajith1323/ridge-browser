namespace Ridge.Experience.Tests;

/// <summary>Records what the chrome asks for. It never reports by itself: a test says when and what.</summary>
internal sealed class FakeEngine : IEngine
{
    /// <summary>Everything asked of the engine except <see cref="Refusal"/>, in order.</summary>
    public List<string> Calls { get; } = [];
    public List<string> Opened { get; } = [];
    /// <summary>The tab of each entry in <see cref="Opened"/>.</summary>
    public List<Guid> OpenedIn { get; } = [];
    public List<Guid?> Shown { get; } = [];
    public List<Guid> Closed { get; } = [];
    /// <summary>Every address the chrome asked about.</summary>
    public List<string> Asked { get; } = [];
    /// <summary>When set, every address is refused with this sentence.</summary>
    public string? Refuse { get; set; }

    public bool Simulated => true;
    public Ability Abilities { get; set; } = Ability.Navigate | Ability.History | Ability.Reload | Ability.Mute | Ability.Suspend;
    public TimeSpan? SleepsAfter { get; set; }
    public ProfileContext Profile { get; } = new("fake", "Fake", true);

    public string? Refusal(string address) { Asked.Add(address); return Refuse; }
    public void Show(Guid? tab) { Shown.Add(tab); Calls.Add("show"); }
    public void Open(Guid tab, string address) { Opened.Add(address); OpenedIn.Add(tab); Calls.Add("open"); }
    public void Close(Guid tab) { Closed.Add(tab); Calls.Add("close"); }
    public void Back(Guid tab) => Calls.Add("back");
    public void Forward(Guid tab) => Calls.Add("forward");
    public void Reload(Guid tab) => Calls.Add("reload");
    public void Stop(Guid tab) => Calls.Add("stop");
    public void SetMuted(Guid tab, bool muted) => Calls.Add(muted ? "mute" : "unmute");
    public void Suspend(Guid tab) => Calls.Add("suspend");

    public event Action<Guid, EngineReport>? Reported;
    public event Action<Guid, string>? Refused;

    public void Report(Guid tab, EngineReport report) => Reported?.Invoke(tab, report);
    public void SayRefused(Guid tab, string sentence) => Refused?.Invoke(tab, sentence);

    public static EngineReport About(Tab tab, PageState state, string title = "Page", string? notice = null) =>
        new(state, $"https://{tab.Host}", tab.Address, title, state == PageState.Ready ? Trust.Secure : Trust.None, Notice: notice);

    public void Ready(Tab tab, string title = "Page") => Report(tab.Id, About(tab, PageState.Ready, title));
    public void Blocked(Tab tab, string notice) => Report(tab.Id, About(tab, PageState.Blocked, notice: notice));
    public void Failed(Tab tab, string notice) => Report(tab.Id, About(tab, PageState.Failed, notice: notice));
    public void Offline(Tab tab, string notice) => Report(tab.Id, About(tab, PageState.Offline, notice: notice));
    public void Asleep(Tab tab) => Report(tab.Id, About(tab, PageState.Ready) with { Suspended = true });
}
