namespace Ridge.Experience;

public enum HitKind { Open, Sum, Tab, Command, Workspace, Bookmark, Reading, History, Setting, Note }

/// <summary>One palette row. <paramref name="Off"/> is why it cannot be run, or null.</summary>
public sealed record Hit(HitKind Kind, string Title, string Detail, object Target, string Keys = "", string? Off = null)
{
    public string Label => Kind switch { HitKind.Open => "Address", HitKind.Sum => "Sum", HitKind.Reading => "Reading list", _ => Kind.ToString() };
    /// <summary>The right-hand word: the key when there is one, otherwise what kind of thing this is.</summary>
    public string Aside => Keys.Length > 0 ? Keys : Label;
    /// <summary>An address that was refused, as opposed to a command that has to wait.</summary>
    public bool IsRefusal => Kind == HitKind.Open && Off is not null;
    public string Spoken => string.Join(", ", new[] { Title, Label, Detail, Keys, Off ?? "" }.Where(s => s.Length > 0));
}

/// <summary>Search over what Ridge already holds. Nothing typed here leaves the computer.</summary>
public static class Palette
{
    public const int Limit = 40;

    public static string[] Words(string? query) =>
        (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool Match(string[] words, string text) =>
        words.All(w => text.Contains(w, StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Lower is better: the whole title, its start, the start of a word, then anywhere.</summary>
    private static int Rank(string query, Hit hit)
    {
        var title = hit.Title;
        if (title.Equals(query, StringComparison.CurrentCultureIgnoreCase)) return 0;
        if (title.StartsWith(query, StringComparison.CurrentCultureIgnoreCase)) return 1;
        if (title.Contains(" " + query, StringComparison.CurrentCultureIgnoreCase)) return 2;
        return title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ? 3 : 4;
    }

    public static IReadOnlyList<Hit> Find(string? typed, ShellModel shell, bool tabsOnly = false)
    {
        var query = (typed ?? "").Trim();
        var words = Words(query);
        var session = shell.Session;
        var tabs = session.Workspaces.OrderBy(w => w != session.Current).SelectMany(w => w.Tabs.Select(t =>
            new Hit(HitKind.Tab, t.Title, string.Join(" · ", new[] { t.Host, w.Name }.Where(s => s.Length > 0)), t)));
        if (tabsOnly) return [.. Ranked(tabs)];

        var commands = Commands.All.Select(c =>
            new Hit(HitKind.Command, c.Title, c.Section, c, shell.Settings.Keys.Shown(c.Id), shell.WhyNot(c.Id)));
        // With nothing typed: the other open tabs here, then what can be done now.
        if (words.Length == 0)
            return [.. tabs.Where(h => h.Target is Tab t && t != session.Active && session.Current.Tabs.Contains(t)).Take(5),
                    .. commands.Where(h => h.Off is null && h.Target is not Command { Id: "view.palette" })];

        var found = new List<Hit>();
        found.AddRange(tabs);
        found.AddRange(session.Workspaces.Select(w => new Hit(HitKind.Workspace, w.Name, $"{w.Tabs.Count} {(w.Tabs.Count == 1 ? "tab" : "tabs")}", w)));
        found.AddRange(commands);
        found.AddRange(session.Current.Shortcuts.Concat(session.Bookmarks).DistinctBy(l => l.Address).Select(l => new Hit(HitKind.Bookmark, l.Title, l.Host, l)));
        found.AddRange(session.Reading.Select(l => new Hit(HitKind.Reading, l.Title, l.Host, l)));
        if (shell.Settings.On("search.history"))
            found.AddRange(session.History.DistinctBy(l => l.Address).Select(l => new Hit(HitKind.History, l.Title, l.Host, l)));
        found.AddRange(SettingsSchema.All.Select(s => new Hit(HitKind.Setting, s.Title, SettingsSchema.Sections.First(x => x.Id == s.Section).Title, s)));
        foreach (var w in session.Workspaces)
            found.AddRange(w.Note.Split('\n').Where(l => l.Trim().Length > 0)
                .Select(l => new Hit(HitKind.Note, TextRules.Clean(l, 80), $"Note in {w.Name}", w)));

        // A sum with a decimal point would otherwise be read as an address.
        if (Sum.Read(query) is { } sum) return [new Hit(HitKind.Sum, $"= {sum.Answer}", "Enter copies the answer", sum), .. Ranked(found).Take(Limit - 1)];

        var entry = Entry.Read(query);
        var results = Ranked(found).Take(entry.Kind is EntryKind.Address or EntryKind.Refused ? Limit - 1 : Limit).ToList();
        if (entry.Kind == EntryKind.Address)
            results.Insert(0, new Hit(HitKind.Open, $"Open {Entry.HostOf(entry.Text)}", entry.Text, entry.Text, "", shell.Engine.Refusal(entry.Text)));
        else if (entry.Kind == EntryKind.Refused)
            results.Insert(0, new Hit(HitKind.Open, "This address cannot be opened", "", "", "", entry.Text));
        return results;

        IEnumerable<Hit> Ranked(IEnumerable<Hit> hits) => words.Length == 0 ? hits
            : hits.Where(h => Match(words, $"{h.Title} {h.Detail} {(h.Target as Setting)?.Words}")).OrderBy(h => h.Off is not null).ThenBy(h => Rank(query, h));
    }
}
