namespace Ridge.Experience;

public enum SettingKind { Toggle, Choice, Info, Action, Shortcuts }

/// <summary>Whether a setting does anything. Only <see cref="Works"/> gets a control.</summary>
public enum Standing { Works, Fixed, NotBuilt }

/// <param name="Target">For an action, the command it runs. For information, the value shown.</param>
public sealed record Setting(
    string Key, string Section, string Title, string Description, SettingKind Kind = SettingKind.Info,
    Standing Standing = Standing.Fixed, string Default = "", IReadOnlyList<(string Value, string Label)>? Options = null,
    string Target = "", string Words = "");

public sealed record SettingsSection(string Id, string Title, string Icon, string Summary, string Heading);

public static class SettingsSchema
{
    public static readonly IReadOnlyList<SettingsSection> Sections =
    [
        new("welcome", "Welcome", "check", "A few choices to start with. Each one can be changed later.", "Ridge"),
        new("appearance", "Appearance", "appearance", "How Ridge looks.", "Ridge"),
        new("accessibility", "Accessibility", "accessibility", "Size, motion and contrast.", "Ridge"),
        new("startup", "Startup", "power", "What opens first.", "Ridge"),
        new("shortcuts", "Keyboard shortcuts", "keyboard", "Every key Ridge handles.", "Ridge"),
        new("tabs", "Tabs", "tabs", "Where tabs go and what they show.", "Browsing"),
        new("workspaces", "Workspaces", "workspaces", "Named sets of tabs, shortcuts and notes. They separate work, not data: every workspace shares one profile.", "Browsing"),
        new("search", "Search", "search", "What typing in Ridge searches.", "Browsing"),
        new("downloads", "Downloads", "download", "Files from pages.", "Browsing"),
        new("profiles", "Profiles", "profile", "Separate browser data: sign-ins, cookies and site storage. A workspace only separates tabs.", "Your data"),
        new("ai", "Assistants", "spark", "What an assistant can do through Ridge.", "Your data"),
        new("privacy", "Privacy", "eye", "What Ridge keeps, and where.", "Your data"),
        new("security", "Security", "shield", "Protections Ridge applies. None of them can be turned off here.", "Your data"),
        new("performance", "Performance", "gauge", "Memory and idle work.", "System"),
        new("about", "About Ridge", "info", "Version and status.", "System"),
    ];

    private static Setting Toggle(string key, string section, string title, string description, bool on, string words = "") =>
        new(key, section, title, description, SettingKind.Toggle, Standing.Works, on ? "on" : "off", Words: words);
    private static Setting Choice(string key, string section, string title, string description, string first, string words, params (string, string)[] options) =>
        new(key, section, title, description, SettingKind.Choice, Standing.Works, first, options, Words: words);
    private static Setting Info(string key, string section, string title, string description, string value, string words = "") =>
        new(key, section, title, description, Target: value, Words: words);
    private static Setting Later(string key, string section, string title, string description, string words = "") =>
        new(key, section, title, description, SettingKind.Info, Standing.NotBuilt, Words: words);
    private static Setting Act(string key, string section, string title, string description, string command) =>
        new(key, section, title, description, SettingKind.Action, Standing.Works, Target: command);

    public static readonly IReadOnlyList<Setting> All =
    [
        Info("appearance.theme", "appearance", "Theme", "Ridge is dark. When Windows uses a contrast theme, Ridge uses its colours instead.", "Dark", "light colour color"),
        Choice("appearance.density", "appearance", "Density", "Space around list rows and the tabs beside the page. Tabs above the page keep their height.", "comfortable", "compact spacing", ("comfortable", "Comfortable"), ("compact", "Compact")),
        Choice("appearance.background", "appearance", "Home background", "What is behind the new tab page.", "ridge", "wallpaper image picture", ("ridge", "Ridge lines"), ("dots", "Dot field"), ("none", "None"), ("image", "Picture")),
        Toggle("appearance.clock", "appearance", "Clock on home", "The time in dot-matrix figures.", true, "time"),
        Toggle("appearance.date", "appearance", "Date on home", "The day and date under the clock.", true, "calendar"),

        Choice("startup.open", "startup", "When Ridge opens", "Show the home screen, or the tabs that were open.", "restore", "session resume", ("restore", "Previous tabs"), ("home", "Home screen")),
        Toggle("startup.sidebar", "startup", "Start with the sidebar collapsed", "Only icons are shown until you expand it.", false),

        Choice("tabs.position", "tabs", "New tabs open", "Where a new tab goes in the list.", "end", "position order", ("end", "At the end"), ("after", "After this tab")),
        Choice("tabs.layout", "tabs", "Tab layout", "Vertical tabs are beside the page. Horizontal tabs are above it.", "vertical", "horizontal top side sidebar strip", ("vertical", "Vertical"), ("horizontal", "Horizontal")),
        Toggle("tabs.host", "tabs", "Show the site under each title", "Titles are written by pages. The site name is not.", true, "host address"),
        Info("tabs.closed", "tabs", "Recently closed tabs", "Kept for each workspace until Ridge closes.", "25"),
        Choice("tabs.tidy", "tabs", "Offer to close old tabs", "When Ridge starts it can offer to close tabs not used for this many days. Pinned and open tabs stay. While this is on, the time each tab was last used is saved.", "off", "tidy unused archive clean",
            ("off", "Off"), ("7", "7"), ("14", "14"), ("30", "30")),
        Later("tabs.sleep", "tabs", "Sleep idle tabs automatically", "Tabs can be put to sleep by hand. This page engine has no timer for it.", "suspend discard memory"),

        Later("tabs.split", "tabs", "Two pages side by side", "This page engine shows one page at a time.", "split view beside"),
        Later("tabs.peek", "tabs", "Quick Look at a link", "This page engine cannot tell a Shift+click from other requests for a window.", "preview glance peek"),

        Act("workspaces.new", "workspaces", "New workspace", "Name it and choose a picture and colour.", "workspace.new"),
        Act("workspaces.edit", "workspaces", "Edit this workspace", "Change the name, picture or colour.", "workspace.edit"),
        Act("workspaces.delete", "workspaces", "Delete this workspace", "Asks first. It can be undone until Ridge closes.", "workspace.delete"),

        Info("profiles.current", "profiles", "Current profile", "Ridge starts with a temporary profile that is removed when it closes.", "Temporary"),
        Later("profiles.manage", "profiles", "Create, rename and switch profiles", "Not connected to this window yet.", "account guest"),
        Info("profiles.import", "profiles", "Moving your accounts", "Ridge never reads passwords, cookies or history from another browser. You sign in again yourself, one account at a time.", "By hand", "import migrate move account sign in"),
        Info("profiles.guest", "profiles", "Guest sessions", "A guest session leaves nothing behind. Its browser data is removed when it closes.", "Temporary", "private incognito"),

        Info("privacy.disk", "privacy", "Saved addresses", "Everything after ? or # is removed before an address is written to disk.", "Always trimmed", "query"),
        Info("privacy.plain", "privacy", "Saved file", "Tabs, notes, bookmarks and the reading list are stored unencrypted on this computer.", "Plain text"),
        Toggle("privacy.history", "privacy", "Keep history while Ridge is open", "History is held in memory and never written to disk.", true),
        Act("privacy.clear", "privacy", "Clear history", "Forget the pages visited since Ridge opened.", "save.clearhistory"),
        Act("privacy.closed", "privacy", "Forget recently closed tabs", "For the current workspace.", "save.clearclosed"),

        Info("security.permissions", "security", "Site permissions", "Camera, microphone, location, notifications and the rest.", "Always refused", "camera microphone location"),
        Info("security.addresses", "security", "Addresses", "Only https. Addresses with passwords, numbers or look-alike letters are refused.", "https only"),
        Info("security.popups", "security", "New windows from pages", "Pages cannot open windows or tabs.", "Always refused", "popup"),
        Info("security.passwords", "security", "Saved passwords", "Ridge does not save or fill passwords.", "Off", "autofill credentials"),

        Info("downloads.state", "downloads", "Downloads", "Ridge refuses every download for now, so nothing is written to your folders.", "Always refused", "files save"),
        Later("downloads.folder", "downloads", "Download folder", "Comes with downloads.", "location"),

        Info("search.provider", "search", "Web search", "Words typed in the address field stay on this computer. No search engine is connected.", "None", "engine google"),
        Toggle("search.history", "search", "Include history in the palette", "Pages visited since Ridge opened.", true, "command"),

        new("shortcuts.list", "shortcuts", "All shortcuts", "Choose a key to change it.", SettingKind.Shortcuts, Standing.Works, Words: "keys hotkeys keyboard bindings"),

        Info("performance.idle", "performance", "Idle work", "Ridge runs no animations while idle. The home clock wakes once a minute.", "Minimal", "cpu battery"),
        Later("performance.memory", "performance", "Memory use by tab", "Needs figures from the page engine.", "ram"),

        Choice("accessibility.scale", "accessibility", "Interface size", "On top of the Windows display scale. Pages are not affected.", "100", "zoom text large", ("100", "100%"), ("115", "115%"), ("130", "130%")),
        Choice("accessibility.motion", "accessibility", "Motion", "Short fades on hover and when something opens.", "system", "animation reduced", ("system", "Follow Windows"), ("off", "Off")),
        Info("accessibility.contrast", "accessibility", "Contrast themes", "Turn one on in Windows settings and Ridge follows it.", "Follows Windows", "high contrast"),

        Info("ai.tools", "ai", "Assistant access", "An assistant that uses Ridge cannot see this window: no tabs, pages, history, profiles or settings.", "Outside this window", "mcp claude codex agent"),
        Info("ai.limits", "ai", "What Ridge controls", "Only what Ridge itself provides. It does not control what an assistant does through its own commands or other servers.", "Ridge's tools"),
        Info("ai.drafts", "ai", "Where drafts are kept", "When drafts are kept, they are in one file on this computer, unencrypted. Any program you run can read it.", "Plain text", "storage privacy"),
        Later("ai.manage", "ai", "Connected assistants", "The list, its switches and its history are not connected to this window yet.", "mcp disconnect read-only permissions activity"),

        Info("about.version", "about", "Version", "An unreleased developer prototype. Do not use it with real accounts.", "0.11.0"),
        Later("about.updates", "about", "Automatic updates", "Planned. Ridge has no updater yet.", "upgrade"),
    ];

    /// <summary>
    /// The list as it is true for this host and engine. What needs a saved session is not offered by a host that
    /// saves none, and the sleep timer is stated only by an engine that has one.
    /// </summary>
    public static IReadOnlyList<Setting> For(bool saves, IEngine engine)
    {
        var (sleeps, profile, able) = (engine.SleepsAfter, engine.Profile, engine.Abilities);
        const string Forgotten = "This version forgets everything when Ridge closes.";
        return [.. All.Select(s => s.Key switch
        {
            "tabs.sleep" when sleeps is { } after => s with
            {
                Standing = Standing.Fixed, Target = $"After {Span(after)}",
                Description = "A tab that has not been on screen for this long is put to sleep to free memory. One that plays sound stays awake.",
            },
            "tabs.split" when able.HasFlag(Ability.Split) => s with
            {
                Standing = Standing.Fixed, Target = "In a tab's menu", Description = "Choose “Open beside this page”. Each page has its own line with the name of its site.",
            },
            "tabs.peek" when able.HasFlag(Ability.Peek) => s with
            {
                Standing = Standing.Fixed, Target = "Shift+click", Description = "Opens a link beside its page for a moment. Escape closes it.",
            },
            "profiles.current" => s with
            {
                Target = profile.Temporary ? "Temporary" : profile.Name,
                Description = profile.Temporary ? "Its browser data is removed when Ridge closes." : "Its browser data stays on this computer.",
            },
            "startup.open" when !saves => s with { Kind = SettingKind.Info, Standing = Standing.Fixed, Target = "Home screen", Description = $"{Forgotten} There are no earlier tabs to open." },
            "startup.sidebar" or "tabs.tidy" when !saves => s with { Kind = SettingKind.Info, Standing = Standing.NotBuilt, Description = $"Needs a saved session. {Forgotten}" },
            "privacy.disk" when !saves => s with { Target = "None", Description = "Ridge writes no list of tabs, bookmarks or pages to disk." },
            "privacy.plain" when !saves => s with { Target = "None", Description = "Tabs, notes, bookmarks, the reading list and settings are forgotten when Ridge closes." },
            _ => s,
        })];
    }

    private static string Span(TimeSpan time) => time.TotalMinutes >= 2 ? $"{time.TotalMinutes:0} minutes" : time.TotalMinutes >= 1 ? "1 minute" : $"{time.TotalSeconds:0} seconds";

    /// <param name="from">The list from <see cref="For"/>. All of them, as written, when not given.</param>
    public static IEnumerable<Setting> Search(string? query, IReadOnlyList<Setting>? from = null)
    {
        var words = Palette.Words(query);
        return words.Length == 0 ? [] : (from ?? All).Where(s => Palette.Match(words,
            $"{s.Title} {s.Description} {s.Words} {Sections.First(x => x.Id == s.Section).Title}"));
    }
}

/// <summary>The chosen values. Anything unknown or out of range is refused.</summary>
public sealed class SettingValues : Observable
{
    private readonly Dictionary<string, string> chosen = [];
    public KeyChoices Keys { get; } = new();
    public event Action<string>? Changed;

    public string this[string key]
    {
        get => chosen.TryGetValue(key, out var value) ? value : Find(key)?.Default ?? throw new KeyNotFoundException(key);
        set
        {
            if (!Valid(key, value)) throw new ArgumentException($"{key} cannot be that");
            if (this[key] == value) return;
            chosen[key] = value;
            Raise("Item[]");
            Changed?.Invoke(key);
        }
    }

    public bool On(string key) => this[key] == "on";
    public IReadOnlyDictionary<string, string> Chosen => chosen;
    private static Setting? Find(string key) => SettingsSchema.All.FirstOrDefault(s => s.Key == key);

    public static bool Valid(string key, string value) => Find(key) is { Standing: Standing.Works } setting && setting.Kind switch
    {
        SettingKind.Toggle => value is "on" or "off",
        SettingKind.Choice => setting.Options!.Any(o => o.Value == value),
        _ => false,
    };
}
