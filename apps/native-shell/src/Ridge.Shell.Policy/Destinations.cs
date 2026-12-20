namespace Ridge.Shell.Policy;

/// <summary>One tab: a reserved host, its page and the only files it may load.</summary>
public sealed record FixtureTab(string Name, string Page, IReadOnlyList<string> Resources)
{
    public string Host => new Uri(Page).Host;

    /// <summary>Compared as whole strings, so nothing that merely parses alike gets through.</summary>
    public bool MayNavigate(string uri) => string.Equals(uri, Page, StringComparison.Ordinal);

    public bool MayLoad(string uri) => MayNavigate(uri) || Resources.Contains(uri, StringComparer.Ordinal);
}

public static class Fixtures
{
    private static FixtureTab Tab(string name, string host) =>
        new(name, $"https://{host}/index.html", [$"https://{host}/style.css"]);

    /// <summary>The application's two tabs. `.invalid` never resolves.</summary>
    public static readonly IReadOnlyList<FixtureTab> Tabs =
        [Tab("Alpha", "alpha.ridge.invalid"), Tab("Beta", "beta.ridge.invalid")];

    public static string Folder(FixtureTab tab) => tab.Host.Split('.')[0];
}
