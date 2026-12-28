namespace Ridge.Experience;

/// <summary>Something a person can do, from a button, a key or the palette. One list for all three.</summary>
/// <param name="Keys">As shown, for example "Ctrl+Shift+T". Empty when there is no key.</param>
/// <param name="Needs">What the engine must be able to do.</param>
/// <param name="Missing">Set when no code does this yet. It is then listed as not built and cannot be run.</param>
public sealed record Command(string Id, string Title, string Section, string Keys = "", Ability Needs = Ability.None, string? Missing = null);

public static class Commands
{
    public static readonly IReadOnlyList<Command> All =
    [
        new("tab.new", "New tab", "Tabs", "Ctrl+T"),
        new("tab.close", "Close tab", "Tabs", "Ctrl+W"),
        new("tab.reopen", "Reopen closed tab", "Tabs", "Ctrl+Shift+T"),
        new("tab.duplicate", "Duplicate tab", "Tabs", "Ctrl+Shift+D"),
        new("tab.next", "Next tab", "Tabs", "Ctrl+Tab"),
        new("tab.previous", "Previous tab", "Tabs", "Ctrl+Shift+Tab"),
        new("tab.search", "Search tabs", "Tabs", "Ctrl+Shift+A"),
        new("tab.pin", "Pin or unpin tab", "Tabs", "Ctrl+Shift+P"),
        new("tab.mute", "Mute or unmute tab", "Tabs", "Ctrl+M", Ability.Mute),
        new("tab.sleep", "Put tab to sleep", "Tabs", "", Ability.Suspend),
        new("tab.up", "Move tab earlier", "Tabs", "Ctrl+Shift+PageUp"),
        new("tab.down", "Move tab later", "Tabs", "Ctrl+Shift+PageDown"),
        new("tab.group", "Put tab in a new group", "Tabs"),
        new("tab.ungroup", "Remove tab from its group", "Tabs"),
        new("tab.others", "Close other tabs", "Tabs"),
        new("tab.tidy", "Close tabs not used for a while", "Tabs"),

        new("go.back", "Back", "Navigation", "Alt+Left", Ability.History),
        new("go.forward", "Forward", "Navigation", "Alt+Right", Ability.History),
        new("go.reload", "Reload", "Navigation", "Ctrl+R", Ability.Reload),
        new("go.stop", "Stop loading", "Navigation", "", Ability.Reload),
        new("page.larger", "Make the page larger", "Navigation", "Ctrl+OemPlus", Ability.Zoom),
        new("page.smaller", "Make the page smaller", "Navigation", "Ctrl+OemMinus", Ability.Zoom),
        new("page.normal", "Show the page at 100%", "Navigation", "Ctrl+D0", Ability.Zoom),
        new("page.find", "Find on this page", "Navigation", Missing: "Not built yet"),
        new("go.address", "Edit address", "Navigation", "Ctrl+L"),
        new("go.home", "Show home screen", "Navigation", "Alt+Home"),

        new("workspace.new", "New workspace", "Workspaces", "Ctrl+Shift+N"),
        new("workspace.edit", "Edit workspace", "Workspaces"),
        new("workspace.delete", "Delete workspace", "Workspaces"),
        new("workspace.up", "Move workspace up", "Workspaces"),
        new("workspace.down", "Move workspace down", "Workspaces"),
        new("workspace.undo", "Undo the last delete or tidy", "Workspaces"),
        new("workspace.next", "Next workspace", "Workspaces", "Ctrl+Alt+Down"),
        new("workspace.previous", "Previous workspace", "Workspaces", "Ctrl+Alt+Up"),

        new("view.palette", "Commands and search", "View", "Ctrl+K"),
        new("view.sidebar", "Collapse or expand sidebar", "View", "Ctrl+B"),
        new("view.tabs", "Switch between vertical and horizontal tabs", "View"),
        new("view.focus", "Focus mode", "View", "Ctrl+Shift+F"),
        new("view.settings", "Settings", "View", "Ctrl+OemComma"),
        new("view.shortcuts", "Keyboard shortcuts", "View", "F1"),
        new("view.welcome", "Introduction to Ridge", "View"),
        new("view.profiles", "Profiles", "View"),
        new("view.assistants", "Assistants", "View"),
        new("assistant.stop", "Stop assistants that use Ridge", "Assistants"),
        new("view.bookmarks", "Bookmarks", "View", "Ctrl+Shift+O"),
        new("view.reading", "Reading list", "View", "Ctrl+Shift+E"),
        new("view.history", "History", "View", "Ctrl+H"),
        new("view.downloads", "Downloads", "View", "Ctrl+J"),
        new("view.closed", "Recently closed tabs", "View"),

        new("split.open", "Open another tab beside this page", "Two pages", "Ctrl+Shift+B", Ability.Split),
        new("split.other", "Go to the other page", "Two pages", "Ctrl+Alt+Right", Ability.Split),
        new("split.swap", "Swap the two pages", "Two pages", "", Ability.Split),
        new("split.end", "Show only this page", "Two pages", "", Ability.Split),
        new("peek.keep", "Open as tab from Quick Look", "Two pages", "", Ability.Peek),
        new("peek.end", "Close Quick Look", "Two pages", "", Ability.Peek),

        new("dev.phone", "Show the page as wide as a phone (390)", "Page width"),
        new("dev.tablet", "Show the page as wide as a tablet (820)", "Page width"),
        new("dev.laptop", "Show the page as wide as a laptop (1280)", "Page width"),
        new("dev.full", "Show the page at full width", "Page width"),
        new("dev.bar", "Show or hide the page width bar", "Page width"),

        new("save.bookmark", "Bookmark this page", "Save", "Ctrl+D"),
        new("save.reading", "Add to reading list", "Save", "Ctrl+Shift+S"),
        new("save.shortcut", "Add to workspace shortcuts", "Save"),
        new("save.clearhistory", "Clear history", "Save"),
        new("save.clearclosed", "Forget recently closed tabs", "Save"),
    ];

    /// <summary>Keys that are not in the list above because they are families or belong to a control.</summary>
    public static readonly IReadOnlyList<(string Keys, string Title)> Fixed =
    [
        ("Ctrl+1 to Ctrl+8", "Go to tab by position"), ("Ctrl+9", "Go to last tab"),
        ("F5", "Reload"), ("F2", "Rename the focused group"),
        ("Esc", "Close what is open on top, or stop editing the address"),
        ("F6", "Move between sidebar, toolbar and pages"),
        ("Shift+F10", "Open the menu of the focused tab or workspace"),
        ("Delete", "Close the focused tab"),
    ];

    private static readonly Dictionary<string, Command> ById = All.ToDictionary(c => c.Id);
    public static Command Get(string id) => ById[id];
    /// <summary>The key name WPF uses, written the way people read it.</summary>
    public static string Shown(string keys)
    {
        var start = keys.LastIndexOf('+') + 1;
        return keys[..start] + keys[start..] switch
        {
            "OemComma" => ",", "OemPeriod" => ".", "OemMinus" => "-", "OemPlus" => "=", "PageUp" => "Page Up", "PageDown" => "Page Down",
            ['D', >= '0' and <= '9' and var digit] => digit.ToString(), var key => key,
        };
    }
}
