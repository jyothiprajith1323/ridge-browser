namespace Ridge.Experience;

/// <summary>Which key runs which command: the defaults of <see cref="Commands"/>, and what the person changed.</summary>
public sealed class KeyChoices
{
    private static readonly HashSet<string> Named =
    [
        "Left", "Right", "Up", "Down", "Home", "End", "PageUp", "PageDown", "Insert", "Tab", "OemComma", "OemPeriod", "OemMinus", "OemPlus",
        .. Enumerable.Range(1, 12).Select(n => $"F{n}"), .. Enumerable.Range('A', 26).Select(c => ((char)c).ToString()), .. Enumerable.Range(0, 10).Select(n => $"D{n}"),
    ];
    /// <summary>Keys with a fixed meaning: in Ridge, in every text field, or in Windows.</summary>
    private static readonly HashSet<string> Taken =
    [
        "F2", "F5", "F6", "Shift+F6", "Shift+F10", "F10", "Alt+F4", "Alt+Tab", "Ctrl+Alt+Tab", "Alt+Shift+Tab",
        "Ctrl+A", "Ctrl+C", "Ctrl+V", "Ctrl+X", "Ctrl+Y", "Ctrl+Z", "Ctrl+Shift+Z", "Ctrl+Insert", "Shift+Insert",
        "Ctrl+Left", "Ctrl+Right", "Ctrl+Up", "Ctrl+Down", "Ctrl+Home", "Ctrl+End",
        "Ctrl+Shift+Left", "Ctrl+Shift+Right", "Ctrl+Shift+Up", "Ctrl+Shift+Down", "Ctrl+Shift+Home", "Ctrl+Shift+End",
        .. Enumerable.Range(1, 9).Select(n => $"Ctrl+D{n}"),
    ];

    private readonly Dictionary<string, string> chosen = [];
    private Dictionary<string, string>? map;

    public event Action? Changed;
    /// <summary>Only what differs from the defaults. An empty value is a command without a key.</summary>
    public IReadOnlyDictionary<string, string> Chosen => chosen;
    public string this[string id] => chosen.GetValueOrDefault(id) ?? Commands.Get(id).Keys;
    public string Shown(string id) => Commands.Shown(this[id]);
    public string Tip(string id) => this[id].Length > 0 ? $"{Commands.Get(id).Title}  ({Shown(id)})" : Commands.Get(id).Title;

    /// <summary>The command for a key, or null.</summary>
    public string? Find(string keys) =>
        (map ??= Commands.All.Where(c => this[c.Id].Length > 0).ToDictionary(c => this[c.Id], c => c.Id)).GetValueOrDefault(keys);

    /// <summary>Null when the command can have this key, otherwise the sentence to show.</summary>
    public string? Problem(string id, string keys)
    {
        if (keys.Length == 0) return null;
        if (Unfit(keys) is { } why) return why;
        return Find(keys) is { } other && other != id ? $"{Commands.Shown(keys)} already does this: {Commands.Get(other).Title}." : null;
    }

    private static string? Unfit(string keys)
    {
        var parts = keys.Split('+');
        var (ctrl, alt, shift) = (parts[..^1].Contains("Ctrl"), parts[..^1].Contains("Alt"), parts[..^1].Contains("Shift"));
        // One spelling for each key, so that two commands cannot have the same one written differently.
        if (!Named.Contains(parts[^1]) || keys != Join(ctrl, alt, shift, parts[^1])) return "That key cannot be used.";
        var function = parts[^1] is ['F', _, ..];
        if (!ctrl && !alt && !function) return "Use Ctrl or Alt with it, or a function key.";
        if (Taken.Contains(keys)) return $"{Commands.Shown(keys)} has a fixed meaning.";
        // On many keyboards Ctrl+Alt is the key that types a third character.
        if (ctrl && alt && (parts[^1].Length == 1 || parts[^1][0] is 'D' or 'O' && parts[^1] is not "Down"))
            return "Ctrl+Alt types a character on some keyboards. Choose another key.";
        return null;
    }

    public static string Join(bool ctrl, bool alt, bool shift, string key) => $"{(ctrl ? "Ctrl+" : "")}{(alt ? "Alt+" : "")}{(shift ? "Shift+" : "")}{key}";

    /// <returns>Null when it was changed, otherwise what is wrong.</returns>
    public string? Set(string id, string keys)
    {
        if (Problem(id, keys) is { } why) return why;
        if (keys == Commands.Get(id).Keys) chosen.Remove(id); else chosen[id] = keys;
        Announce();
        return null;
    }

    public void Reset()
    {
        chosen.Clear();
        Announce();
    }

    private void Announce()
    {
        map = null;
        Changed?.Invoke();
    }

    /// <summary>Saved choices, taken together or not at all.</summary>
    public bool Load(IReadOnlyDictionary<string, string> saved)
    {
        if (saved.Any(s => s.Value is null || Commands.All.All(c => c.Id != s.Key) || (s.Value.Length > 0 && Unfit(s.Value) is not null))) return false;
        var all = Commands.All.Select(c => saved.GetValueOrDefault(c.Id) ?? c.Keys).Where(k => k.Length > 0).ToList();
        if (all.Distinct().Count() != all.Count) return false;
        chosen.Clear();
        foreach (var (id, keys) in saved) if (keys != Commands.Get(id).Keys) chosen[id] = keys;
        Announce();
        return true;
    }
}
