namespace Ridge.Experience;

/// <summary>
/// Two pages at once. A split view pairs two tabs of one workspace. Quick Look shows a link beside its page in a
/// tab that is in no list until the person keeps it.
/// </summary>
public sealed partial class ShellModel
{
    /// <summary>Quick Look is the smaller of the two: the page it came from stays the main one.</summary>
    private const double PeekShare = 0.56;
    private Tab? left, right, peek;
    private double share = 0.5;
    private bool fits = true;

    /// <summary>
    /// Both tabs of the pair are on screen. Another tab can be opened alone meanwhile; the pair is back when either
    /// of its tabs is chosen again.
    /// </summary>
    public bool Split => fits && InPair(Tab);
    /// <summary>The temporary page of Quick Look, or null.</summary>
    public Tab? Peek => peek;
    public Tab First => Split ? left! : Tab;
    public Tab? Second => Split ? right : peek;
    /// <summary>The page of a split view that is not the active one.</summary>
    public Tab? Other => !Split ? null : Tab == left ? right : left;
    /// <summary>How much of the width the first page has.</summary>
    public double Share
    {
        get => Split ? share : PeekShare;
        set
        {
            var next = Math.Clamp(value, PaneLayout.MinShare, PaneLayout.MaxShare);
            if (Split && next != share) { share = next; Raise(nameof(Second)); }
        }
    }

    /// <summary>The view says whether two pages have room. Too narrow, only the active one is shown.</summary>
    public bool Fits
    {
        get => fits;
        set
        {
            if (fits == value) return;
            var two = Split || peek is not null;
            AsOne(() =>
            {
                fits = value;
                if (!fits) DropPeek();
                Raise(nameof(Second));
            });
            if (!fits && two) Say("The window is too narrow for two pages, so one is shown.");
            Wake();
        }
    }

    private bool widthBar;
    private int pageWidth;
    /// <summary>The bar with page widths is wanted. It is on screen only with one page.</summary>
    public bool WidthBar { get => widthBar; private set { if (Set(ref widthBar, value)) Raise(nameof(ShowsWidthBar)); } }
    public bool ShowsWidthBar => widthBar && surface == Surface.Page && !Tab.IsHome && Second is null;
    /// <summary>How wide a single page is laid out, or 0 for all the room. It moves the edges of the page and nothing else.</summary>
    public int PageWidth { get => pageWidth; private set => Set(ref pageWidth, value); }

    private void Widen(int width) => (WidthBar, PageWidth) = (true, width);

    /// <summary>Tabs that can be opened beside this one.</summary>
    public IReadOnlyList<Tab> Partners => [.. Session.Current.Tabs.Where(t => t != Tab && !t.IsHome)];

    private void Pair(Tab? one, Tab? other)
    {
        foreach (var tab in new[] { left, right }) if (tab is not null) tab.Paired = false;
        (left, right) = (one, other);
        foreach (var tab in new[] { left, right }) if (tab is not null) tab.Paired = true;
    }

    private bool InPair(Tab tab) => left is not null && (tab == left || tab == right);
    private bool OnScreen(Tab tab) => tab == Tab || tab == Other || tab == peek;
    private Tab? Known(Guid id) => peek?.Id == id ? peek : Session.Find(id);

    /// <summary>Whether a page's view may be visible.</summary>
    public bool ShowsPageOf(Tab tab) =>
        surface == Surface.Page && overlay == Overlay.None && !tab.IsHome && !tab.Suspended && tab.State == PageState.Ready;
    /// <summary>Whether Ridge draws the page's state in its place.</summary>
    public bool ShowsStateOf(Tab tab) => surface == Surface.Page && !tab.IsHome && (tab.Suspended || tab.State != PageState.Ready);

    private string? WhyNotSplit() =>
        Tab.IsHome ? "Open a page first" : Split ? "Two pages are already open"
        : Partners.Count == 0 ? "Open another page in this workspace first"
        : !fits ? "The window is too narrow for two pages" : null;

    /// <summary>Open another tab beside the active one. A tab that is not started yet loads now.</summary>
    public void Beside(Tab other)
    {
        if (Asking) return;
        var why = Engine.Abilities.HasFlag(Ability.Split) ? WhyNotSplit() : "The page engine cannot do this";
        if (why is not null || !Partners.Contains(other)) { Say((why ?? "That tab cannot be opened beside this one") + "."); return; }
        AsOne(() =>
        {
            Page();
            DropPeek();
            Pair(Tab, other);
            share = 0.5;
            Raise(nameof(Second));
            Wake();
        });
        Announced?.Invoke($"{other.Title} is open beside {Tab.Title}.");
    }

    private void Swap()
    {
        (left, right, share) = (right, left, 1 - share);
        Raise(nameof(Second));
        Announced?.Invoke($"{left!.Title} is on the left.");
    }

    /// <summary>Back to one page. Both tabs stay open.</summary>
    private void Unpair()
    {
        if (left is null) return;
        Pair(null, null);
        Raise(nameof(Second));
        Shown();
    }

    /// <summary>A pair lasts while both tabs are pages of the same workspace.</summary>
    private void CheckPair()
    {
        if (left is not null && (left.IsHome || right!.IsHome || Session.Home(left) is not { } home || Session.Home(right) != home)) Unpair();
    }

    // Quick Look

    private void OnPeek(Guid from, string address)
    {
        if (!Engine.Abilities.HasFlag(Ability.Peek) || surface != Surface.Page || overlay != Overlay.None || (from != Tab.Id && from != peek?.Id)) return;
        if (Split || !fits) { Say(Split ? "Quick Look is not available beside two pages." : "The window is too narrow for Quick Look."); return; }
        if (Engine.Refusal(address) is { } why) { Say(why, alert: true); return; }
        AsOne(() =>
        {
            DropPeek();
            peek = new Tab { Address = address };
            peek.Title = peek.Host;
            Raise(nameof(Second));
            Load(peek);
        });
        Announced?.Invoke($"Quick Look at {peek!.Host}. Escape closes it.");
    }

    private void DropPeek()
    {
        if (peek is not { } gone) return;
        peek = null;
        Engine.Close(gone.Id);
        Raise(nameof(Second));
        Shown();
    }

    /// <summary>The same view goes on as a tab, so nothing loads again.</summary>
    private void KeepPeek()
    {
        var kept = peek!;
        // First, so that choosing the new tab does not close it.
        peek = null;
        if (!Session.Adopt(kept)) { peek = kept; TooMany(); return; }
        Raise(nameof(Second));
        if (kept.State == PageState.Ready && Settings.On("privacy.history")) Session.Visit(kept.Title, kept.Address);
        Announced?.Invoke($"{kept.Title} is a tab now.");
    }

    // One page of two

    /// <summary>The button on a page's state: load it again, or for the first time.</summary>
    public void Retry(Tab tab)
    {
        if (!Asking && OnScreen(tab)) Reload(tab);
    }

    /// <summary>Close the tab of one page, or Quick Look.</summary>
    public void Dismiss(Tab tab)
    {
        if (Asking) return;
        if (tab == peek) AsOne(DropPeek); else Close(tab);
    }

    /// <summary>The person went into one page of a split view, so commands are about that one now.</summary>
    public void Enter(Tab tab)
    {
        if (!Asking && tab == Other) Session.Select(tab);
    }
}
