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

    /// <summary>Which opening of the name form this is, so that a late answer is not given to a later one.</summary>
    public int Form { get; private set; }

    public void NameProfile(ProfileRow? profile)
    {
        if (Asking || !Profiles.Abilities.HasFlag(profile is null ? ProfileAbility.Create : ProfileAbility.Rename)) return;
        Renaming = profile;
        Form++;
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

    /// <returns>Null when there is nothing to fix in the form that asked. It stays open until then.</returns>
    public async Task<string?> SaveProfile(string name)
    {
        if (Overlay != Overlay.ProfileName) return null;
        if (ProfileNameProblem(name) is { } problem) return problem;
        var (clean, asked, form) = (TextRules.Clean(name), Renaming, Form);
        string? why;
        try { why = asked is null ? await Profiles.Create(clean) : await Profiles.Rename(asked.Id, clean); }
        catch (Exception error) when (error is not OutOfMemoryException) { why = "The answer was lost, so it is not known whether this was done. Look at the list of profiles before you try again."; }
        // Cancelled meanwhile, or another form was opened: that one stays, and is not told about this.
        var here = Overlay == Overlay.ProfileName && Form == form;
        if (why is not null)
        {
            if (here) return why;
            Say(why, alert: true);
            return null;
        }
        if (here) Overlay = Overlay.None;
        Say(asked is null ? $"{clean} was created." : $"The profile is called {clean} now.");
        return null;
    }

    private ProfileRow? target;
    private bool switching;
    /// <summary>The profile in the question, or null for a guest session.</summary>
    public ProfileRow? Target { get => target; private set => Set(ref target, value); }
    /// <summary>The answer was yes, and the pages of this profile are closing. Nothing else can be done until it ends.</summary>
    public bool Switching { get => switching; private set => Set(ref switching, value); }

    /// <summary>
    /// Ask before another profile, or a guest session for null, takes the place of this one. Tabs never move along:
    /// their addresses belong to this profile, and there they would open with the other one's sign-ins.
    /// </summary>
    public void AskSwitch(ProfileRow? to)
    {
        if (Asking || !Profiles.Abilities.HasFlag(to is null ? ProfileAbility.Guest : ProfileAbility.Switch)) return;
        if (to is not null && (to.Damaged || to.Id == Profiles.CurrentId)) return;
        Target = to;
        Overlay = Overlay.SwitchProfile;
    }

    /// <summary>What closes, and whether it comes back.</summary>
    public string SwitchCost
    {
        get
        {
            var here = Profiles.All.FirstOrDefault(p => p.Id == Profiles.CurrentId);
            var tabs = Session.Workspaces.Sum(w => w.Tabs.Count(t => !t.IsHome));
            var closes = tabs switch { 0 => "No page is open.", 1 => "1 open tab closes.", _ => $"{tabs} open tabs close." };
            return closes + (here?.Temporary ?? Engine.Profile.Temporary ? " This session is temporary, so its tabs, notes, saved pages and sign-ins are removed."
                : Saves ? $" The tabs, notes and saved pages of {here?.Name ?? "this profile"} come back when you open it again. History does not, and addresses come back without the part after ? or #."
                : " This version does not keep them. Its workspaces, notes and saved pages are lost too.");
        }
    }

    public async Task ConfirmSwitch()
    {
        if (Overlay != Overlay.SwitchProfile || Switching) return;
        var to = Target;
        Switching = true;
        string? why;
        try
        {
            var asked = to is null ? Profiles.Guest() : Profiles.Switch(to.Id);
            if (!asked.IsCompleted && await Task.WhenAny(asked, Task.Delay(Patience)) != asked) Say("Still closing the open pages.");
            why = await asked;
        }
        catch (Exception error) when (error is not OutOfMemoryException) { why = "The answer was lost. Look at Profiles in settings to see which one is open."; }
        Switching = false;
        if (Overlay == Overlay.SwitchProfile) Overlay = Overlay.None;
        Say(why ?? (to is null ? "A guest session is open. It leaves nothing behind." : $"{to.Name} is open."), alert: why is not null);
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
                // Not over a message with a button, such as Undo: the button on the page says it too.
                if (Offer.Length == 0) Say("Still working. On a busy disk this can take up to a minute.");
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
