namespace Ridge.Shell.Policy;

/// <summary>One site a tab may show: a reserved host, its pages and the only files they may load.</summary>
public sealed record FixtureTab(string Name, string Page, IReadOnlyList<string> Resources)
{
    /// <summary>Its other pages. A tab may move between them, so back and forward have somewhere to go.</summary>
    public IReadOnlyList<string> More { get; init; } = [];

    /// <summary>The pages have no fields and no state, so loading one again loses nothing.</summary>
    public bool Restorable { get; init; }

    public string Host => new Uri(Page).Host;

    /// <summary>Compared as whole strings, so nothing that merely parses alike gets through.</summary>
    public bool MayNavigate(string uri) =>
        string.Equals(uri, Page, StringComparison.Ordinal) || More.Contains(uri, StringComparer.Ordinal);

    public bool MayLoad(string uri) => MayNavigate(uri) || Resources.Contains(uri, StringComparer.Ordinal);
}

public static class Fixtures
{
    private static FixtureTab Tab(string name, string host) =>
        new(name, $"https://{host}/index.html", [$"https://{host}/style.css"])
        {
            More = [$"https://{host}/second.html"], Restorable = true,
        };

    /// <summary>The application's two sites. `.invalid` never resolves.</summary>
    public static readonly IReadOnlyList<FixtureTab> Tabs =
        [Tab("Alpha", "alpha.ridge.invalid"), Tab("Beta", "beta.ridge.invalid")];

    public static string Folder(FixtureTab tab) => tab.Host.Split('.')[0];

    /// <summary>
    /// Which page of these sites an address asks for. The bare site name means its first page, so that a
    /// person can type it. What is returned is one of the exact destinations, never the text that came in.
    /// </summary>
    public static (FixtureTab Site, string Page)? Find(IReadOnlyList<FixtureTab> sites, string address)
    {
        foreach (var site in sites)
        {
            if (site.MayNavigate(address)) return (site, address);
            if (Tabs.Contains(site) && address == $"https://{site.Host}/") return (site, site.Page);
        }
        return null;
    }
}
