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

    private readonly HashSet<string> waiting = [];
    /// <summary>After this long the window says that it is waiting. Most changes are done before.</summary>
    public TimeSpan Patience { get; set; } = TimeSpan.FromMilliseconds(700);
    /// <summary>This change was asked for and has no answer yet.</summary>
    public bool Waiting(string change) => waiting.Contains(change);
    /// <summary>A change is taking long, or has its answer.</summary>
    public event Action? WaitingChanged;

    /// <summary>
    /// Ask for one change and say how it went. Time alone is never a failure: a busy disk can take most of a minute.
    /// The same change is not asked for twice, and others can be asked for meanwhile.
    /// </summary>
    public async Task Do(string change, Func<Task<string?>> run, string done)
    {
        if (!waiting.Add(change)) { Say("Ridge is still working on that."); return; }
        string? why;
        try
        {
            var asked = run();
            if (!asked.IsCompleted && await Task.WhenAny(asked, Task.Delay(Patience)) != asked)
            {
                Say("Still working. On a busy disk this can take up to a minute.");
                WaitingChanged?.Invoke();
            }
            why = await asked;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Without an answer it may have been done or not, so neither is said.
            why = "The answer was lost, so it is not known whether this was done. Check the list in settings before you try again.";
        }
        waiting.Remove(change);
        Say(why ?? done, alert: why is not null);
        WaitingChanged?.Invoke();
    }
}
