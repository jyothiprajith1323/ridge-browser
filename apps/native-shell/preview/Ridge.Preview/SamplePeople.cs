using Ridge.Experience;

namespace Ridge.Preview;

/// <summary>Made-up profiles for the preview. Nothing is created and no browser data exists.</summary>
internal sealed class SampleProfiles : IProfiles
{
    private readonly List<ProfileRow> all = [new("1", "Personal (sample)", false), new("2", "Company (sample)", false), new("3", "Old laptop (sample)", false, Damaged: true)];
    public ProfileAbility Abilities => ProfileAbility.Create | ProfileAbility.Rename | ProfileAbility.Switch | ProfileAbility.Guest;
    public IReadOnlyList<ProfileRow> All => all;
    public string CurrentId { get; private set; } = "1";
    public MoveProgress? Move { get; } = new(12, 3, 1, 1);
    public event Action? Changed;

    private Task<string?> Done(Action change)
    {
        change();
        Changed?.Invoke();
        return Task.FromResult<string?>(null);
    }

    public Task<string?> Create(string name) => Done(() => all.Add(new(Guid.NewGuid().ToString(), name, false)));
    public Task<string?> Rename(string id, string name) => Done(() => all[all.FindIndex(p => p.Id == id)] = all.First(p => p.Id == id) with { Name = name });
    public Task<string?> Switch(string id) => Done(() => CurrentId = id);
    public Task<string?> Guest() => Done(() =>
    {
        if (all.All(p => p.Id != "guest")) all.Add(new("guest", "Guest (sample)", true));
        CurrentId = "guest";
    });
}

/// <summary>Made-up assistants for the preview. No program is connected, started or stopped.</summary>
internal sealed class SampleAssistants : IAssistants
{
    private static readonly (string Id, string Title, string About)[] Kinds =
    [
        ("drafts", "Drafts", "Keep, read, change and delete its own drafts"), ("tasks", "Tasks", "See the tasks you set, and mark them done"),
        ("pages", "Local pages", "Open pages from one folder you chose, without internet"), ("requests", "Requests", "Ask you to approve one exact text. It approves nothing itself"),
        ("research", "Websites", "Read websites you listed. Real websites are off"), ("mail", "Mail", "Search and read mail and prepare drafts. Real accounts are off"),
        ("calendar", "Calendar", "See events. Real accounts are off"), ("files", "Files", "Read text files in folders you picked. Real accounts are off"),
    ];
    private readonly List<AssistantRow> all;
    private readonly List<Activity> history;

    public SampleAssistants()
    {
        var now = new DateTimeOffset(2027, 3, 14, 9, 12, 0, TimeSpan.Zero);
        AssistantRow Make(string name, string profile, AssistantState state, params string[] given) => new(name, profile, state, false, now,
            [.. Kinds.Select(k => new Permission(k.Id, k.Title, k.About, given.Contains(k.Id)))],
            [
                new("draft.create", "drafts", true, true, true), new("draft.list", "drafts", false, true, true), new("task.list", "tasks", false, true, true),
                new("task.done", "tasks", true, false, false), new("page.open", "pages", false, true, given.Contains("pages")),
            ],
            [new("calls", 12, 1000), new("drafts", 3, 100)]);
        all = [Make("claude-code", "personal", AssistantState.Connected, "drafts", "tasks"), Make("codex", "company", AssistantState.Idle, "drafts")];
        history =
        [
            new(now, "assistant", "claude-code", "personal", "draft.create", "ok", 3), new(now.AddMinutes(-4), "ridge", "claude-code", "personal", "page.open", "refused", null),
            new(now.AddMinutes(-9), "owner", "codex", "company", "read-only", "ok", null),
        ];
    }

    public string? Unavailable => null;
    public string? Program => @"C:\Sample\ridge.exe";
    public bool Off => all.All(a => a.State == AssistantState.Off);
    public IReadOnlyList<AssistantRow> All => all;
    public IReadOnlyList<Activity> History => history;
    public bool Watched { set { } }
    public event Action? Changed;

    private Task<string?> With(Func<AssistantRow, bool> which, Func<AssistantRow, AssistantRow> change)
    {
        for (var i = 0; i < all.Count; i++) if (which(all[i])) all[i] = change(all[i]);
        Changed?.Invoke();
        return Task.FromResult<string?>(null);
    }

    public Task<string?> Stop() => With(_ => true, a => a with { State = AssistantState.Off });
    public Task<string?> SwitchOff(string name) => With(a => a.Name == name, a => a with { State = AssistantState.Off });
    public Task<string?> Disconnect(string name, string profile) => With(a => a.Name == name && a.Profile == profile, a => a with { State = AssistantState.Idle });
    public Task<string?> MakeReadOnly(string name, string profile) => With(a => a.Name == name && a.Profile == profile, a => a with { ReadOnly = true });
    public Task<string?> Deny(string name, string profile, string permission) => With(a => a.Name == name && a.Profile == profile,
        a => a with { Permissions = [.. a.Permissions.Select(p => p.Id == permission ? p with { Allowed = false } : p)] });
    public Task<string?> ToolOff(string name, string profile, string tool) => With(a => a.Name == name && a.Profile == profile,
        a => a with { Tools = [.. a.Tools.Select(t => t.Id == tool ? t with { On = false, Usable = false } : t)] });
    public Task<string?> Lower(string name, string profile, string limit, int most) => With(a => a.Name == name && a.Profile == profile,
        a => a with { Limits = [.. a.Limits.Select(l => l.Id == limit ? l with { Most = most } : l)] });
}
