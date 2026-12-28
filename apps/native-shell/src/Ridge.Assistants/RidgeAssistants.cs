using System.Text.Json;
using Ridge.Experience;

namespace Ridge.Assistants;

/// <summary>
/// The assistants page, answered by the person's own `ridge assistant` program. It can look and take away. Nothing
/// here gives an assistant more, and the program would refuse it.
///
/// Call it from the interface thread: it comes back there for its answers and for <see cref="Changed"/>.
/// </summary>
public sealed class RidgeAssistants(IOwnerProgram ridge, Func<Task>? pause = null) : IAssistants
{
    /// <summary>The page is read again this long after it was last read, while it is on screen.</summary>
    public static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    private const string Reading = "Reading the list.";
    private const string NotSetUp = "Ridge's program for assistants is not set up on this computer.";
    private const string Earlier = "Set up by an earlier Ridge. Upgrade it to see it here.";
    private const string NoAnswer = "The list cannot be read right now.";
    private const string NotUnderstood = "The list cannot be read. The program and this window are of different versions.";

    /// <summary>What was read last. The text is only there to see whether anything changed.</summary>
    private sealed record Shown(string? Unavailable, bool CanStop, bool Off, IReadOnlyList<AssistantRow> All, IReadOnlyList<Activity> History, string Text);
    private static Shown Closed(string why, bool canStop) => new(why, canStop, false, [], [], why);

    private readonly Func<Task> pause = pause ?? (() => Task.Delay(Every));
    /// <summary>One look at a time, so that an older answer never replaces a newer one.</summary>
    private readonly SemaphoreSlim turn = new(1, 1);
    private Shown shown = Closed(Reading, false);
    private bool watched;
    private bool polling;

    public string? Unavailable => shown.Unavailable;
    public string? Program => ridge.Path;
    public bool CanStop => shown.CanStop;
    public bool Off => shown.Off;
    public IReadOnlyList<AssistantRow> All => shown.All;
    public IReadOnlyList<Activity> History => shown.History;
    public event Action? Changed;

    public bool Watched
    {
        set
        {
            watched = value;
            if (watched && !polling) _ = Poll();
        }
    }

    private async Task Poll()
    {
        polling = true;
        try
        {
            while (watched)
            {
                await Look();
                await pause();
            }
        }
        finally { polling = false; }
    }

    /// <returns>True when the list was read just now.</returns>
    private async Task<bool> Look()
    {
        await turn.WaitAsync();
        Shown now;
        try { now = await Read(); }
        finally { turn.Release(); }
        if (now.Text != shown.Text)
        {
            shown = now;
            Changed?.Invoke();
        }
        return now.Unavailable is null;
    }

    private async Task<Shown> Read()
    {
        try
        {
            if (ridge.Path is null) return Closed(NotSetUp, false);
            // Nobody has set up an assistant that keeps anything. That is an answer, not a fault.
            if (!ridge.HasWorkspace) return new(null, false, false, [], [], "");
            var page = await ridge.Ask("page");
            if (page is { Code: 3, Text: "older" }) return Closed(Earlier, true);
            // It may only be busy. Stopping everything must stay possible.
            if (page.Code != 0) return Closed(NoAnswer, true);
            var history = await ridge.Ask("page", "history");
            if (history.Code != 0) return Closed(NoAnswer, true);
            return Understand(page.Text, history.Text);
        }
        // The program did not start, or has gone. Its own error text can hold a path, so it is not shown.
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            return Closed(NoAnswer, true);
        }
    }

    private static Shown Understand(string page, string history)
    {
        try
        {
            using var first = JsonDocument.Parse(page);
            using var second = JsonDocument.Parse(history);
            var (top, past) = (first.RootElement, second.RootElement);
            if (top.GetProperty("version").GetInt32() != 1 || past.GetProperty("version").GetInt32() != 1) return Closed(NotUnderstood, true);
            var all = top.GetProperty("assistants").EnumerateArray().Select(Row).ToList();
            // The program gives the newest last, the page wants it first.
            var rows = past.GetProperty("rows").EnumerateArray().Select(Line).Reverse().ToList();
            return new(null, all.Count > 0, top.GetProperty("off").GetBoolean(), all, rows, page + "\n" + history);
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentOutOfRangeException)
        {
            return Closed(NotUnderstood, true);
        }
    }

    private static string Word(JsonElement from, string name) => from.GetProperty(name).GetString() ?? throw new JsonException();
    private static bool Yes(JsonElement from, string name) => from.GetProperty(name).GetBoolean();
    private static IReadOnlyList<T> Each<T>(JsonElement from, string name, Func<JsonElement, T> make) => from.GetProperty(name).EnumerateArray().Select(make).ToList();
    private static DateTimeOffset Time(JsonElement unix) => DateTimeOffset.FromUnixTimeSeconds(unix.GetInt64());

    private static AssistantRow Row(JsonElement a) => new(
        Word(a, "name"), Word(a, "profile"),
        Word(a, "state") switch
        {
            "off" => AssistantState.Off, "idle" => AssistantState.Idle, "connected" => AssistantState.Connected, _ => throw new JsonException(),
        },
        Yes(a, "read_only"),
        a.GetProperty("last_used_unix") is { ValueKind: not JsonValueKind.Null } last ? Time(last) : null,
        Each(a, "permissions", p => new Permission(Word(p, "id"), Word(p, "title"), Word(p, "about"), Yes(p, "allowed"))),
        Each(a, "tools", t => new AssistantTool(Word(t, "id"), Word(t, "permission"), Yes(t, "writes"), Yes(t, "on"), Yes(t, "usable"))),
        Each(a, "limits", l => new Limit(Word(l, "id"), l.GetProperty("used").GetInt32(), l.GetProperty("most").GetInt32())));

    private static Activity Line(JsonElement r) => new(
        Time(r.GetProperty("time_unix")), Word(r, "who"), Word(r, "name"), Word(r, "profile"), Word(r, "action"), Word(r, "outcome"),
        r.GetProperty("item") is { ValueKind: not JsonValueKind.Null } item ? item.GetInt32() : null);

    public Task<string?> Stop() => Change(() => Off, "stop");
    public Task<string?> SwitchOff(string name) => Change(() => Of(name).Any() && Of(name).All(a => a.State == AssistantState.Off), "off", name);
    public Task<string?> Disconnect(string name, string profile) =>
        Change(() => One(name, profile, a => a.State != AssistantState.Connected), "disconnect", name, profile);
    public Task<string?> MakeReadOnly(string name, string profile) =>
        Change(() => One(name, profile, a => a.ReadOnly), "read-only", name, profile, "on");
    public Task<string?> Deny(string name, string profile, string permission) =>
        Change(() => One(name, profile, a => a.Permissions.Any(p => p.Id == permission && !p.Allowed)), "deny", name, profile, permission);
    public Task<string?> ToolOff(string name, string profile, string tool) =>
        Change(() => One(name, profile, a => a.Tools.Any(t => t.Id == tool && !t.On)), "tool", name, profile, tool, "off");
    public Task<string?> Lower(string name, string profile, string limit, int most) =>
        Change(() => One(name, profile, a => a.Limits.Any(l => l.Id == limit && l.Most == most)),
            "limit", name, profile, limit, most.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private IEnumerable<AssistantRow> Of(string name) => All.Where(a => a.Name == name);
    private bool One(string name, string profile, Func<AssistantRow, bool> holds) => Of(name).Any(a => a.Profile == profile && holds(a));

    /// <param name="made">Whether the list, read again, shows that the change was made.</param>
    /// <exception cref="InvalidOperationException">Nobody can say whether it was made.</exception>
    private async Task<string?> Change(Func<bool> made, params string[] arguments)
    {
        if (ridge.Path is null) return NotSetUp;
        Answer? answer = null;
        try { answer = await ridge.Ask(arguments); }
        catch (Exception error) when (error is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { }
        if (answer is { Code: 3 })
        {
            // A refusal changes nothing. Its word is Ridge's own; anything unknown gets the general sentence.
            var fresh = await Look();
            // An assistant that closed by itself a moment ago has no session left to end. That is what was asked for.
            if (fresh && answer.Text == "not_found" && made()) return null;
            return answer.Text switch
            {
                "unavailable" => "Ridge was busy, so nothing was changed. Try again.",
                "not_found" => "That assistant is no longer in the list. Nothing was changed.",
                "older" => Earlier + " Nothing was changed.",
                _ => "Ridge refused this. Nothing was changed.",
            };
        }
        var read = await Look();
        if (answer is { Code: 0 }) return null;
        // It ended without a proper answer, so the list has to say what happened.
        if (!read) throw new InvalidOperationException("The outcome is not known.");
        return made() ? null : "Ridge could not do this. Nothing was changed.";
    }
}
