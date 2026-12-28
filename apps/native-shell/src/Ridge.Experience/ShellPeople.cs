namespace Ridge.Experience;

/// <summary>Profiles and assistants, as far as the window shows them.</summary>
public sealed partial class ShellModel
{
    public const int MaxProfileName = 40;
    private IProfiles? profiles;
    private ProfileRow? renaming;

    public IProfiles Profiles { get => profiles ??= new NoProfiles(Engine.Profile); init => profiles = value; }
    public IAssistants Assistants { get; init; } = new NoAssistants();
    /// <summary>The profile in the name form, or null for a new one.</summary>
    public ProfileRow? Renaming { get => renaming; private set => Set(ref renaming, value); }

    public void NameProfile(ProfileRow? profile)
    {
        if (Asking || !Profiles.Abilities.HasFlag(profile is null ? ProfileAbility.Create : ProfileAbility.Rename)) return;
        Renaming = profile;
        Overlay = Overlay.ProfileName;
    }

    /// <returns>Null when it can be used, otherwise what to fix.</returns>
    public string? ProfileNameProblem(string? name)
    {
        var clean = TextRules.Clean(name);
        return clean.Length == 0 ? "Give the profile a name."
            : clean.Length > MaxProfileName ? $"Use {MaxProfileName} characters or fewer."
            : Profiles.All.Any(p => p.Id != Renaming?.Id && string.Equals(p.Name, clean, StringComparison.CurrentCultureIgnoreCase)) ? "Another profile has that name."
            : null;
    }

    /// <returns>Null when saved, otherwise what to fix. The form stays open until then.</returns>
    public async Task<string?> SaveProfile(string name)
    {
        if (Overlay != Overlay.ProfileName) return null;
        if (ProfileNameProblem(name) is { } problem) return problem;
        var (clean, asked) = (TextRules.Clean(name), Renaming);
        var why = asked is null ? await Profiles.Create(clean) : await Profiles.Rename(asked.Id, clean);
        if (why is not null) return why;
        // Cancelled meanwhile, or another form was opened: that one stays.
        if (Overlay == Overlay.ProfileName && Renaming == asked) Overlay = Overlay.None;
        Say(asked is null ? $"{clean} was created." : $"The profile is called {clean} now.");
        return null;
    }

    /// <summary>Run one change and say how it went. What did not work is said as a refusal, never as done.</summary>
    public async Task Do(Task<string?> change, string done)
    {
        var why = await change;
        Say(why ?? done, alert: why is not null);
    }
}
