namespace Ridge.Experience;

// What the chrome shows about profiles and assistants. The work is done behind these two interfaces; this side
// knows no file, no process and no credential. A call returns null when it was done, otherwise one sentence.
// A call can take most of a minute and still succeed. It is not ended early, and it does not hold up the interface
// thread. When its answer is lost it throws: then the window says that the outcome is not known.

/// <param name="Id">Opaque. Never a path.</param>
/// <param name="Temporary">Its browser data goes when Ridge closes.</param>
/// <param name="Damaged">It is listed, but cannot be opened.</param>
public sealed record ProfileRow(string Id, string Name, bool Temporary, bool Damaged = false);

/// <summary>How far the person is with signing in to their accounts again. Numbers only: no site and no account.</summary>
public sealed record MoveProgress(int Total, int SignedIn, int Skipped, int Failed)
{
    public int Left => Math.Max(0, Total - SignedIn - Skipped - Failed);
}

[Flags]
public enum ProfileAbility { None = 0, Create = 1, Rename = 2, Switch = 4, Guest = 8 }

public interface IProfiles
{
    ProfileAbility Abilities { get; }
    IReadOnlyList<ProfileRow> All { get; }
    string CurrentId { get; }
    /// <summary>Null when there is no checklist.</summary>
    MoveProgress? Move { get; }
    event Action? Changed;

    Task<string?> Create(string name);
    Task<string?> Rename(string id, string name);
    /// <summary>
    /// Called after the person agreed. The host closes every view of this profile and then builds a new engine and a new
    /// <see cref="ShellModel"/> for the other one, so no tab goes along. When it fails this profile stays: with
    /// <see cref="Session.Again"/> when its views were closed already. A new model does not know what the old one was
    /// told, so the host says the outcome on the new one, also a refusal.
    /// </summary>
    Task<string?> Switch(string id);
    /// <summary>The same with a new temporary session.</summary>
    Task<string?> Guest();
}

/// <summary>Only the profile the engine runs in, and nothing to change.</summary>
public sealed class NoProfiles(ProfileContext current) : IProfiles
{
    private const string Why = "Profiles are not connected in this version.";
    public ProfileAbility Abilities => ProfileAbility.None;
    public IReadOnlyList<ProfileRow> All { get; } = [new(current.Id, current.Name, current.Temporary)];
    public string CurrentId => current.Id;
    public MoveProgress? Move => null;
    public event Action? Changed { add { } remove { } }
    public Task<string?> Create(string name) => Task.FromResult<string?>(Why);
    public Task<string?> Rename(string id, string name) => Task.FromResult<string?>(Why);
    public Task<string?> Switch(string id) => Task.FromResult<string?>(Why);
    public Task<string?> Guest() => Task.FromResult<string?>(Why);
}

public enum AssistantState { Off, Idle, Connected }

/// <param name="Allowed">Given by the person, in a terminal.</param>
public sealed record Permission(string Id, string Title, string About, bool Allowed);

/// <param name="On">The person's own switch for this tool.</param>
/// <param name="Usable">What comes out of everything: off, permission, read-only and that switch.</param>
public sealed record AssistantTool(string Id, string Permission, bool Writes, bool On, bool Usable);

/// <summary>A daily limit.</summary>
public sealed record Limit(string Id, int Used, int Most);

/// <summary>One assistant in one profile. The same name in another profile is another row, with its own permissions.</summary>
/// <param name="Name">Given at setup. What a program calls itself is only a claim, so it is not shown.</param>
public sealed record AssistantRow(
    string Name, string Profile, AssistantState State, bool ReadOnly, DateTimeOffset? LastUsed,
    IReadOnlyList<Permission> Permissions, IReadOnlyList<AssistantTool> Tools, IReadOnlyList<Limit> Limits);

/// <summary>One line of what happened. Fixed words and a number, never a title, text, address or path.</summary>
/// <param name="Who">owner, assistant or ridge.</param>
public sealed record Activity(DateTimeOffset Time, string Who, string Name, string Profile, string Action, string Outcome, int? Item);

/// <summary>
/// What a person can see and take away. There is no call that gives an assistant more: that needs a typed answer in
/// a terminal, which a program cannot give. See <see cref="Widening"/>.
/// </summary>
public interface IAssistants
{
    /// <summary>Null when the list can be read, otherwise the sentence to show instead of it.</summary>
    string? Unavailable { get; }
    /// <summary>The full path of the person's own Ridge program, for the commands to copy. Null when it is not known: then none are shown.</summary>
    string? Program => null;
    /// <summary>The emergency stop works. It can also when the list cannot be read, for one set up by an earlier Ridge.</summary>
    bool CanStop => Unavailable is null && All.Count > 0;
    /// <summary>The person has stopped everything.</summary>
    bool Off { get; }
    IReadOnlyList<AssistantRow> All { get; }
    /// <summary>Newest first.</summary>
    IReadOnlyList<Activity> History { get; }
    event Action? Changed;

    /// <summary>True while the page is on screen. Nothing needs to be read at any other time.</summary>
    bool Watched { set; }

    Task<string?> Stop();
    Task<string?> SwitchOff(string name);
    Task<string?> Disconnect(string name, string profile);
    Task<string?> MakeReadOnly(string name, string profile);
    Task<string?> Deny(string name, string profile, string permission);
    Task<string?> ToolOff(string name, string profile, string tool);
    Task<string?> Lower(string name, string profile, string limit, int most);
}

public sealed class NoAssistants : IAssistants
{
    public string? Unavailable => "This version of the window is not connected to the part of Ridge that assistants use.";
    public bool Off => false;
    public IReadOnlyList<AssistantRow> All => [];
    public IReadOnlyList<Activity> History => [];
    public event Action? Changed { add { } remove { } }
    public bool Watched { set { } }
    private Task<string?> No => Task.FromResult(Unavailable);
    public Task<string?> Stop() => No;
    public Task<string?> SwitchOff(string name) => No;
    public Task<string?> Disconnect(string name, string profile) => No;
    public Task<string?> MakeReadOnly(string name, string profile) => No;
    public Task<string?> Deny(string name, string profile, string permission) => No;
    public Task<string?> ToolOff(string name, string profile, string tool) => No;
    public Task<string?> Lower(string name, string profile, string limit, int most) => No;
}

/// <summary>The commands that give an assistant more. The window only shows them, for the person to run.</summary>
public static class Widening
{
    public static string? On(string? program, string name) => Line(program, "on", name);
    public static string? Write(string? program, string name, string profile) => Line(program, "read-only", name, profile, "off");
    public static string? Allow(string? program, string name, string profile, string permission) => Line(program, "allow", name, profile, permission);
    public static string? Tool(string? program, string name, string profile, string tool) => Line(program, "tool", name, profile, tool, "on");

    /// <summary>
    /// For PowerShell, with the full path, because setup does not put Ridge on the search path. Null when any part
    /// has a character that could mean something to a terminal. A name must not become a command that somebody else wrote.
    /// </summary>
    private static string? Line(string? program, params string[] parts) =>
        program is { Length: > 3 and <= 260 } && char.IsAsciiLetter(program[0]) && program[1] == ':' && program[2] == '\\'
        // PowerShell ends a quoted text at any of these, not only at the straight one.
        && !program.Any(c => char.IsControl(c) || c is '\'' or '"' or (>= '\u2018' and <= '\u201F'))
        && parts.All(p => p.Length is > 0 and <= 64 && p[0] != '-' && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            ? $"& '{program}' assistant {string.Join(' ', parts)}" : null;
}
