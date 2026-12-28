using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Ridge.Experience;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Raise(name);
        return true;
    }

    protected void Raise([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
}

public sealed class Tab(Guid? id = null) : Observable
{
    private string title = "New tab", address = "", origin = "";
    private bool pinned, muted, audible, suspended, current, back, forward;
    private Guid? group;
    private PageState state;
    private Trust trust;
    private string? notice;

    public Guid Id { get; } = id ?? Guid.NewGuid();

    /// <summary>Page-controlled text. It is cleaned here and is never shown without the host.</summary>
    public string Title
    {
        get => title;
        set { var clean = TextRules.Clean(value); if (Set(ref title, clean.Length > 0 ? clean : Host)) Raise(nameof(Spoken)); }
    }

    /// <summary>Empty for a new tab, which shows the home screen.</summary>
    public string Address
    {
        get => address;
        set
        {
            if (!Set(ref address, value)) return;
            Raise(nameof(Host)); Raise(nameof(IsHome)); Raise(nameof(Path)); Raise(nameof(Monogram)); Raise(nameof(Spoken));
        }
    }

    /// <summary>What the engine reported. Never typed text and never a title.</summary>
    public string Origin { get => origin; set => Set(ref origin, value); }
    public string Host => Entry.HostOf(address);
    public bool IsHome => address.Length == 0;
    public string Path => Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.PathAndQuery + uri.Fragment : "";
    /// <summary>A letter from the host. Ridge fetches no site icons.</summary>
    public string Monogram
    {
        get
        {
            var host = Host.StartsWith("www.", StringComparison.Ordinal) ? Host[4..] : Host;
            return host.Length > 0 ? char.ToUpperInvariant(host[0]).ToString() : "";
        }
    }

    public PageState State
    {
        get => state;
        set { if (Set(ref state, value)) { Raise(nameof(Loading)); Raise(nameof(Troubled)); Raise(nameof(Spoken)); } }
    }
    public bool Loading => state == PageState.Loading;
    public bool Troubled => state is PageState.Blocked or PageState.Failed or PageState.Offline;
    public Trust Trust { get => trust; set => Set(ref trust, value); }
    public string? Notice { get => notice; set => Set(ref notice, value); }
    public bool CanGoBack { get => back; set => Set(ref back, value); }
    public bool CanGoForward { get => forward; set => Set(ref forward, value); }
    public bool Pinned { get => pinned; set { if (Set(ref pinned, value)) Raise(nameof(Spoken)); } }
    public bool Muted { get => muted; set { if (Set(ref muted, value)) { Raise(nameof(Spoken)); Raise(nameof(ShowsSound)); } } }
    public bool Audible { get => audible; set { if (Set(ref audible, value)) { Raise(nameof(Spoken)); Raise(nameof(ShowsSound)); } } }
    public bool ShowsSound => muted || audible;
    public bool Suspended { get => suspended; set { if (Set(ref suspended, value)) Raise(nameof(Spoken)); } }
    public bool Current { get => current; set => Set(ref current, value); }
    public Guid? Group { get => group; set { if (Set(ref group, value)) Raise(nameof(Grouped)); } }
    public bool Grouped => group is not null;
    /// <summary>The name of its group, for a screen reader.</summary>
    public string GroupName { get => groupName; internal set { if (Set(ref groupName, value)) Raise(nameof(Spoken)); } }
    /// <summary>One of the two pages of a split view.</summary>
    public bool Paired { get => paired; internal set { if (Set(ref paired, value)) Raise(nameof(Spoken)); } }
    private string groupName = "";
    private bool paired;
    /// <summary>When it was last the open tab. Saved only while tidying is on.</summary>
    public DateTimeOffset Used { get; set; } = Clock();
    /// <summary>Changed only by tests.</summary>
    public static Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;
    /// <summary>Where it was in the list when it was closed, so that reopening puts it back.</summary>
    internal int ClosedAt { get; set; }

    /// <summary>The whole row in words, for a screen reader and for the tooltip.</summary>
    public string Spoken => string.Join(", ", new[]
    {
        title, Host == title ? "" : Host, pinned ? "pinned" : "", groupName.Length > 0 ? $"in {groupName}" : "", paired ? "one of two pages shown" : "", muted ? "muted" : audible ? "playing sound" : "",
        suspended ? "asleep" : "", state switch
        {
            PageState.Loading => "loading", PageState.Blocked => "blocked", PageState.Failed => "stopped",
            PageState.Offline => "not reachable", _ => "",
        },
    }.Where(part => part.Length > 0));

    /// <summary>The same tab as it would be after a restart: what the engine said about it is gone with its view.</summary>
    internal Tab Again() => new() { address = address, title = title, Group = group, Pinned = pinned, Used = Used };

    public Tab Copy() => new() { address = address, title = title, Group = group };
}

public sealed class TabGroup(string name, Guid? id = null) : Observable
{
    private string name = name;
    private bool collapsed;
    private int count;
    public Guid Id { get; } = id ?? Guid.NewGuid();
    public string Name { get => name; set { if (Set(ref name, value)) Raise(nameof(Spoken)); } }
    public bool Collapsed { get => collapsed; set { if (Set(ref collapsed, value)) Raise(nameof(Spoken)); } }
    public int Count { get => count; internal set { if (Set(ref count, value)) Raise(nameof(Spoken)); } }
    public string Spoken => $"{name}, group of {count}, {(collapsed ? "collapsed" : "expanded")}";
}

/// <summary>A saved address with a name: a shortcut, a bookmark or something to read.</summary>
public sealed class Link(string title, string address, DateTimeOffset? added = null) : Observable
{
    private bool done;
    public string Title { get; } = TextRules.Clean(title) is { Length: > 0 } clean ? clean : TextRules.Clean(Entry.HostOf(address));
    public string Address { get; } = address;
    public string Host => Entry.HostOf(Address);
    public string Monogram => new Tab { Address = Address }.Monogram;
    public DateTimeOffset Added { get; } = added ?? DateTimeOffset.UtcNow;
    /// <summary>Read, for the reading list.</summary>
    public bool Done { get => done; set => Set(ref done, value); }
}

/// <summary>The pictures and colours a workspace can have. Red is not one: it means refusal.</summary>
public static class Looks
{
    public static readonly IReadOnlyList<string> Icons =
        ["home", "code", "search", "book", "grid", "bolt", "chart", "heart", "music", "flag", "mail", "star"];
    public static readonly IReadOnlyList<string> Colours = ["white", "amber", "green", "teal", "blue", "violet"];
}

/// <summary>
/// A named set of tabs, shortcuts and a note. It separates work, not data: every workspace uses the same
/// profile, so it is not a security boundary.
/// </summary>
public sealed class Workspace(string name, string icon, string colour, Guid? id = null) : Observable
{
    public const int MaxClosed = 25;
    private string name = name, icon = icon, colour = colour, note = "";
    private Tab? active;
    private bool current;

    public Guid Id { get; } = id ?? Guid.NewGuid();
    public string Name { get => name; internal set { if (Set(ref name, value)) Raise(nameof(Spoken)); } }
    public string Spoken => $"Workspace menu, {name} is open";
    public string Icon { get => icon; internal set => Set(ref icon, value); }
    public string Colour { get => colour; internal set => Set(ref colour, value); }
    public string Note { get => note; set => Set(ref note, TextRules.Note(value)); }
    public bool Current { get => current; internal set => Set(ref current, value); }
    public ObservableCollection<Tab> Tabs { get; } = [];
    public ObservableCollection<TabGroup> Groups { get; } = [];
    public ObservableCollection<Link> Shortcuts { get; } = [];
    /// <summary>Newest first.</summary>
    public ObservableCollection<Tab> Closed { get; } = [];

    public Tab? Active
    {
        get => active;
        internal set
        {
            // Used until now, not since it was opened.
            if (active is not null) (active.Current, active.Used) = (false, Tab.Clock());
            if (value is not null) (value.Current, value.Used) = (true, Tab.Clock());
            Set(ref active, value);
        }
    }

    /// <summary>Pinned tabs first, then each group together, then the rest. Otherwise the order is the person's.</summary>
    internal void Arrange()
    {
        foreach (var tab in Tabs)
            if (tab.Pinned || Groups.All(g => g.Id != tab.Group)) tab.Group = null;
        foreach (var empty in Groups.Where(g => Tabs.All(t => t.Group != g.Id)).ToList()) Groups.Remove(empty);
        foreach (var group in Groups) group.Count = Tabs.Count(t => t.Group == group.Id);
        var wanted = Tabs.OrderBy(t => t.Pinned ? -1 : t.Group is null ? Groups.Count : Groups.Select(g => g.Id).ToList().IndexOf(t.Group.Value)).ToList();
        for (var i = 0; i < wanted.Count; i++)
            if (!ReferenceEquals(Tabs[i], wanted[i])) Tabs.Move(Tabs.IndexOf(wanted[i]), i);
    }
}
