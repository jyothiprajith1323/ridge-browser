using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ridge.Experience;

/// <summary>
/// The saved session: plain JSON, one version, refused whole if anything in it is unexpected. History, page
/// state and everything after ? or # are never written.
/// </summary>
public static class StateFile
{
    public const int Version = 1, MaxBytes = 4 * 1024 * 1024;

    private sealed record SavedTab(string Title, string Address, bool Pinned, Guid? Group,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? Used = null);
    private sealed record SavedGroup(Guid Id, string Name, bool Collapsed);
    private sealed record SavedLink(string Title, string Address, DateTimeOffset Added, bool Done);
    private sealed record SavedWorkspace(Guid Id, string Name, string Icon, string Colour, string Note, int Active,
        List<SavedTab> Tabs, List<SavedGroup> Groups, List<SavedLink> Shortcuts);
    private sealed record Saved(int Version, Guid Current, List<SavedWorkspace> Workspaces, List<SavedLink> Bookmarks,
        List<SavedLink> Reading, Dictionary<string, string> Settings,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, string>? Keys = null);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        MaxDepth = 8,
    };

    private static SavedLink Keep(Link l) => new(l.Title, l.Address, l.Added, l.Done);
    /// <summary>A page whose address may not be kept comes back as a new tab.</summary>
    private static SavedTab Keep(Tab t, bool dated) => Entry.ForDisk(t.Address) is { Length: > 0 } kept
        ? new(TextRules.Clean(t.Title), kept, t.Pinned, t.Group, dated ? t.Current ? Tab.Clock() : t.Used : null) : new("", "", t.Pinned, t.Group);

    public static string Write(Session session, SettingValues settings) => JsonSerializer.Serialize(new Saved(
        Version, session.Current.Id,
        [.. session.Workspaces.Select(w => new SavedWorkspace(w.Id, w.Name, w.Icon, w.Colour, w.Note, w.Tabs.IndexOf(w.Active!),
            [.. w.Tabs.Select(t => Keep(t, settings["tabs.tidy"] != "off"))],
            [.. w.Groups.Select(g => new SavedGroup(g.Id, g.Name, g.Collapsed))],
            [.. w.Shortcuts.Select(Keep)]))],
        [.. session.Bookmarks.Select(Keep)], [.. session.Reading.Select(Keep)],
        new(settings.Chosen), settings.Keys.Chosen.Count > 0 ? new(settings.Keys.Chosen) : null), Json);

    /// <summary>Null when the text is not exactly something Ridge would have written.</summary>
    public static (Session Session, SettingValues Settings)? Read(string text)
    {
        try
        {
            var saved = JsonSerializer.Deserialize<Saved>(text, Json);
            if (saved is null || saved.Version != Version) return null;
            if (saved.Workspaces.Count is 0 or > Session.MaxWorkspaces) return null;
            // The reader lets null into a list, whatever the type says.
            if (saved.Workspaces.Any(w => w is null || w.Tabs.Contains(null!) || w.Groups.Contains(null!))) return null;
            if (saved.Workspaces.DistinctBy(w => w.Id).Count() != saved.Workspaces.Count) return null;
            if (saved.Workspaces.DistinctBy(w => w.Name, StringComparer.CurrentCultureIgnoreCase).Count() != saved.Workspaces.Count) return null;
            var workspaces = new List<Workspace>();
            foreach (var w in saved.Workspaces)
            {
                if (!Name(w.Name) || !Looks.Icons.Contains(w.Icon) || !Looks.Colours.Contains(w.Colour)) return null;
                if (w.Tabs.Count is 0 or > Session.MaxTabs || w.Active < 0 || w.Active >= w.Tabs.Count) return null;
                if (TextRules.Note(w.Note) != w.Note || w.Groups.Any(g => !Name(g.Name))) return null;
                if (w.Groups.DistinctBy(g => g.Id).Count() != w.Groups.Count) return null;
                var made = new Workspace(w.Name, w.Icon, w.Colour, w.Id) { Note = w.Note };
                foreach (var g in w.Groups) made.Groups.Add(new TabGroup(g.Name, g.Id) { Collapsed = g.Collapsed });
                foreach (var t in w.Tabs)
                {
                    if (!Address(t.Address, homeToo: true) || TextRules.Clean(t.Title) != t.Title) return null;
                    if (t.Group is { } id && w.Groups.All(g => g.Id != id)) return null;
                    var tab = new Tab { Address = t.Address, Pinned = t.Pinned, Group = t.Group };
                    if (t.Address.Length > 0) tab.Title = t.Title;
                    // A clock that was wrong must not make a tab look new for ever.
                    if (t.Used is { } used) tab.Used = used < Tab.Clock() ? used : Tab.Clock();
                    made.Tabs.Add(tab);
                }
                made.Active = made.Tabs[w.Active];
                if (!Fill(made.Shortcuts, w.Shortcuts)) return null;
                workspaces.Add(made);
            }
            if (workspaces.All(w => w.Id != saved.Current)) return null;
            var settings = new SettingValues();
            foreach (var (key, value) in saved.Settings)
            {
                if (value is null || !SettingValues.Valid(key, value)) return null;
                settings[key] = value;
            }
            if (saved.Keys is { } keys && !settings.Keys.Load(keys)) return null;
            var session = new Session(workspaces, saved.Current);
            return Fill(session.Bookmarks, saved.Bookmarks) && Fill(session.Reading, saved.Reading) ? (session, settings) : null;
        }
        catch (JsonException) { return null; }
    }

    private static bool Name(string name) => name.Length > 0 && TextRules.Clean(name, TextRules.MaxName) == name;
    private static bool Address(string address, bool homeToo) =>
        address.Length == 0 ? homeToo : Entry.ForDisk(address) == address;

    private static bool Fill(ICollection<Link> into, List<SavedLink> links)
    {
        if (links.Count > Session.MaxLinks || links.Contains(null!)) return false;
        foreach (var l in links)
        {
            if (!Address(l.Address, homeToo: false) || TextRules.Clean(l.Title) != l.Title) return false;
            into.Add(new Link(l.Title, l.Address, l.Added) { Done = l.Done });
        }
        return true;
    }

    public static void Save(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var next = path + ".next";
        File.WriteAllText(next, text, new UTF8Encoding(false));
        File.Move(next, path, overwrite: true);
    }

    /// <summary>
    /// The saved session, or null for a first start. A file that is refused is set aside, not overwritten,
    /// and <paramref name="refused"/> says so.
    /// </summary>
    public static (Session Session, SettingValues Settings)? Load(string path, out bool refused)
    {
        refused = false;
        var file = new FileInfo(path);
        if (!file.Exists) return null;
        if (file.Length <= MaxBytes && Read(File.ReadAllText(path)) is { } read) return read;
        refused = true;
        File.Move(path, path + ".refused", overwrite: true);
        return null;
    }
}
