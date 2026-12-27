using System.Windows.Threading;
using Ridge.Experience;
using Ridge.Presentation.Controls;

namespace Ridge.Preview;

/// <summary>
/// Stands in for a browser engine so that every state of the chrome can be used and seen. It loads nothing, has
/// no network code, and opens only made-up sites under names reserved for examples.
/// </summary>
internal sealed class SyntheticEngine(bool instant = false) : IEngine
{
    private static readonly Dictionary<string, string> Titles = new()
    {
        ["docs.example"] = "Handbook", ["code.example"] = "Repository: field-notes", ["issues.example"] = "Open issues",
        ["papers.example"] = "A survey of quiet interfaces", ["library.example"] = "Library catalogue", ["mail.example"] = "Mail",
        ["calendar.example"] = "Calendar", ["music.example"] = "Evening playlist", ["maps.example"] = "Trail map",
        ["learn.example"] = "Linear algebra, week 4", ["news.example"] = "Release notes", ["build.example"] = "Build 1482 passed",
        ["blocked.example"] = "blocked.example", ["crash.example"] = "Render test", ["offline.example"] = "offline.example", ["slow.example"] = "slow.example",
    };

    private sealed class View
    {
        public List<string> Visited { get; } = [];
        public int At { get; set; } = -1;
        public PageState State { get; set; }
        public bool Muted { get; set; }
        public bool Suspended { get; set; }
        public DispatcherTimer? Loading { get; set; }
        public SamplePage? Page { get; set; }
        public string Address => Visited[At];
    }

    private readonly Dictionary<Guid, View> views = [];

    public bool Simulated => true;
    public Ability Abilities => Ability.Navigate | Ability.History | Ability.Reload | Ability.Mute | Ability.Suspend | Ability.Split | Ability.Peek;
    public ProfileContext Profile { get; } = new("preview", "Temporary (sample)", true);
    public event Action<Guid, EngineReport>? Reported;
    public event Action<Guid, string>? Refused;

    public event Action<Guid>? Focused;
    public event Action<Guid, string>? PeekWanted;
    private PageStage? stage;

    /// <summary>Put the sample pages where a real engine puts its web views, so the preview uses the same path.</summary>
    public void Attach(PageStage where)
    {
        stage = where;
        foreach (var (tab, view) in views) Draw(tab, view);
    }

    private void Draw(Guid tab, View view)
    {
        if (stage is null || view.Page is not null) return;
        var page = new SamplePage((address, shift) => { if (shift) PeekWanted?.Invoke(tab, address); else Open(tab, address); })
        {
            Visibility = System.Windows.Visibility.Hidden, Title = Titles[Site(view.Address)],
        };
        page.IsKeyboardFocusWithinChanged += (_, e) => { if ((bool)e.NewValue) Focused?.Invoke(tab); };
        page.MouseLeftButtonDown += (_, _) => page.Focus();
        view.Page = page;
        stage.Add(tab, page);
    }

    public void Show(Guid? tab) => Show(tab, null);
    public void Show(Guid? first, Guid? second)
    {
        foreach (var (tab, view) in views)
            if (view.Page is { } page) page.Visibility = tab == first || tab == second ? System.Windows.Visibility.Visible : System.Windows.Visibility.Hidden;
    }

    private static string Site(string address)
    {
        var host = Entry.HostOf(address);
        return Titles.Keys.FirstOrDefault(k => host == k || host.EndsWith("." + k, StringComparison.Ordinal)) ?? "";
    }

    /// <summary>As if a link had been Shift+clicked, for the drawn scenes.</summary>
    public void Peek(Guid from, string address) => PeekWanted?.Invoke(from, address);

    public string? Refusal(string address) =>
        Site(address).Length > 0 ? null : $"{Entry.HostOf(address)} was not opened. This preview has only sample pages, such as docs.example.";

    public void Open(Guid tab, string address)
    {
        if (!views.TryGetValue(tab, out var view)) views[tab] = view = new();
        if (view.At < 0 || view.Address != address)
        {
            view.Visited.RemoveRange(view.At + 1, view.Visited.Count - view.At - 1);
            view.Visited.Add(address);
            view.At++;
        }
        Draw(tab, view);
        Load(tab, view);
    }

    private void Load(Guid tab, View view)
    {
        view.Loading?.Stop();
        view.Suspended = false;
        view.State = PageState.Loading;
        Report(tab, view);
        if (Site(view.Address) == "slow.example") return;
        if (instant) { Finish(tab, view); return; }
        view.Loading = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        view.Loading.Tick += (_, _) => Finish(tab, view);
        view.Loading.Start();
    }

    private void Finish(Guid tab, View view)
    {
        view.Loading?.Stop();
        view.State = Site(view.Address) switch
        {
            "blocked.example" => PageState.Blocked, "crash.example" => PageState.Failed, "offline.example" => PageState.Offline, _ => PageState.Ready,
        };
        Report(tab, view);
        if (Site(view.Address) == "news.example") Refused?.Invoke(tab, "news.example tried to open a new window. Ridge refused it.");
    }

    private void Report(Guid tab, View view)
    {
        var ready = view.State == PageState.Ready;
        var site = Site(view.Address);
        if (view.Page is { } page) page.Title = Titles[site];
        Reported?.Invoke(tab, new(view.State, ready ? Entry.HostOf(view.Address) : "", view.Address, Titles[site], ready ? Trust.Secure : Trust.None,
            view.At > 0, view.At < view.Visited.Count - 1, ready && !view.Suspended && site == "music.example", view.Muted, view.Suspended,
            view.State switch
            {
                PageState.Blocked => "Ridge refused this page (sample refusal).",
                PageState.Failed => "Its process ended (sample failure). Nothing is reloaded until you ask.",
                PageState.Offline => "The site did not answer (sample failure).",
                _ => null,
            }));
    }

    private void With(Guid tab, Action<View> change) { if (views.TryGetValue(tab, out var view)) change(view); }
    public void Back(Guid tab) => With(tab, v => { if (v.At > 0) { v.At--; Load(tab, v); } });
    public void Forward(Guid tab) => With(tab, v => { if (v.At < v.Visited.Count - 1) { v.At++; Load(tab, v); } });
    public void Reload(Guid tab) => With(tab, v => Load(tab, v));
    public void Stop(Guid tab) => With(tab, v => { v.Loading?.Stop(); v.State = PageState.Offline; Report(tab, v); });
    public void SetMuted(Guid tab, bool muted) => With(tab, v => { v.Muted = muted; Report(tab, v); });
    public void Suspend(Guid tab) => With(tab, v => { v.Loading?.Stop(); v.Suspended = true; Report(tab, v); });
    public void Close(Guid tab) { With(tab, v => v.Loading?.Stop()); stage?.Remove(tab); views.Remove(tab); }
}
