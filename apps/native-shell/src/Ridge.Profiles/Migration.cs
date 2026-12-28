namespace Ridge.Profiles;

public enum AccountProvider { Microsoft, Google, GitHub, Organisation, OtherWebsite }

public enum StepState
{
    NotStarted,
    /// <summary>The provider's page is open and the person is signing in.</summary>
    SigningIn,
    /// <summary>Ridge or the computer stopped during a sign-in. Start again.</summary>
    Interrupted,
    SignedIn,
    /// <summary>The provider ended the session, so the person signs in again.</summary>
    NeedsSignIn,
    Failed,
    Skipped,
}

/// <summary>A fixed list. There is no free text, because people paste passwords into text boxes.</summary>
public enum FailureReason
{
    ProviderRefusedBrowser, SecondFactorUnavailable, PasskeyUnavailable, WrongAccount,
    OrganisationPolicy, CancelledByPerson, NetworkProblem, Other,
}

/// <summary>One account on the checklist. The label is the person's own word for it, never an address.</summary>
public sealed record AccountStep(int Number, AccountProvider Provider, string Label, StepState State, int Attempts, FailureReason? Failure)
{
    /// <summary>An @ is refused, so an e-mail address cannot end up in this file.</summary>
    public static bool IsLabel(string label) => ProfileDetails.IsName(label) && !label.Contains('@');
}

public sealed record Progress(int Total, int SignedIn, int Skipped, int Failed, int Remaining);

/// <summary>How a sign-in ended. Never carries a token, cookie, code or account name.</summary>
public sealed record SignInResult(bool SignedIn, FailureReason? Failure);

/// <summary>
/// Shows a provider's own sign-in page and reports how it ended. The person types into the
/// provider's page. An implementation must not read the page, its cookies or its storage.
/// </summary>
public interface ISignIn
{
    /// <summary>True only for the test fixtures, which contact nobody.</summary>
    bool Synthetic { get; }
    SignInResult SignIn(AccountProvider provider);
}

/// <summary>
/// A resumable checklist for signing in again, account by account. It moves no data: there is no
/// code here that reads another browser, a password store or a credential file.
/// </summary>
public sealed class MigrationPlan
{
    /// <summary>
    /// Real accounts stay off until Ridge passes its security acceptance. A constant and not a
    /// setting, so that no file, option or agent can turn it on.
    /// </summary>
    public const bool RealAccountsAccepted = false;

    public const int Most = 100;
    private const int Limit = 64 * 1024;
    private const string FileName = "migration.json";
    private const string ChecklistFormat = "ridge-account-checklist";

    private sealed record Stored(int Version, List<AccountStep> Accounts);
    private sealed record ChecklistItem(AccountProvider Provider, string Label);
    private sealed record Checklist(string Format, int Version, List<ChecklistItem> Accounts);

    private readonly OpenProfile profile;
    private readonly string file;
    private List<AccountStep> steps;

    private MigrationPlan(OpenProfile profile, string file, List<AccountStep> steps) =>
        (this.profile, this.file, this.steps) = (profile, file, steps);

    public IReadOnlyList<AccountStep> Steps => steps;

    public Progress Progress => Count(steps);

    private static Progress Count(List<AccountStep> steps) => new(
        steps.Count,
        steps.Count(s => s.State == StepState.SignedIn),
        steps.Count(s => s.State == StepState.Skipped),
        steps.Count(s => s.State == StepState.Failed),
        steps.Count(s => s.State is not (StepState.SignedIn or StepState.Skipped)));

    internal static Progress ProgressIn(string shellState)
    {
        var file = Path.Combine(shellState, FileName);
        return Count(File.Exists(file) ? Read(file) : []);
    }

    private static List<AccountStep> Read(string file)
    {
        var stored = Files.Read<Stored>(file, Limit);
        return stored.Version == 1 && Valid(stored.Accounts) ? stored.Accounts : throw new ProfileException(Problem.BadFile);
    }

    /// <summary>
    /// Loads the plan of an open profile, whose lock makes this the only writer. A sign-in that was
    /// under way when Ridge stopped is marked interrupted: its outcome is not known, so none is assumed.
    /// </summary>
    public static MigrationPlan Load(OpenProfile profile)
    {
        var file = Path.Combine(profile.ShellState, FileName);
        File.Delete(file + ".new");
        if (!File.Exists(file)) return new MigrationPlan(profile, file, []);
        var plan = new MigrationPlan(profile, file, Read(file));
        if (plan.steps.Any(s => s.State == StepState.SigningIn))
            plan.Save(plan.steps.Select(s => s.State == StepState.SigningIn ? s with { State = StepState.Interrupted } : s));
        return plan;
    }

    public AccountStep Add(AccountProvider provider, string label)
    {
        var step = NewStep(steps, provider, label);
        Save([.. steps, step]);
        return step;
    }

    /// <summary>
    /// Adds accounts from a checklist holding providers and labels only. Refused whole if it has
    /// anything else, which includes any password, cookie or token field and any browser's CSV export.
    /// </summary>
    public int Import(string path)
    {
        var list = Files.Read<Checklist>(path, Limit);
        if (list.Format != ChecklistFormat || list.Version != 1) throw new ProfileException(Problem.BadFile);
        var next = steps.ToList();
        foreach (var item in list.Accounts)
        {
            if (item is null) throw new ProfileException(Problem.BadFile);
            next.Add(NewStep(next, item.Provider, item.Label));
        }
        Save(next);
        return list.Accounts.Count;
    }

    /// <summary>Marks the step as under way, saves, then hands over to the provider's page.</summary>
    public AccountStep SignIn(int number, ISignIn page)
    {
        if (!page.Synthetic && !RealAccountsAccepted) throw new ProfileException(Problem.NotAccepted);
        var step = Find(number);
        if (step.State is StepState.SignedIn or StepState.SigningIn) throw new ProfileException(Problem.NotAllowed);
        Update(step with { State = StepState.SigningIn, Attempts = Math.Min(step.Attempts + 1, 1000), Failure = null });
        var result = page.SignIn(step.Provider);
        return Update(Find(number) with
        {
            State = result.SignedIn ? StepState.SignedIn : StepState.Failed,
            Failure = result.SignedIn ? null : result.Failure ?? FailureReason.Other,
        });
    }

    /// <summary>The provider asked for the person again: an expired session, or a changed password.</summary>
    public AccountStep SessionEnded(int number) =>
        Find(number) is { State: StepState.SignedIn } step
            ? Update(step with { State = StepState.NeedsSignIn }) : throw new ProfileException(Problem.NotAllowed);

    public AccountStep Skip(int number) =>
        Find(number) is { State: not StepState.SignedIn } step
            ? Update(step with { State = StepState.Skipped, Failure = null }) : throw new ProfileException(Problem.NotAllowed);

    /// <summary>
    /// Puts the step back to the start. The caller shows <see cref="Guidance.Rollback"/>: only the
    /// person can sign out in Ridge and end the session at the provider. Edge was never changed.
    /// </summary>
    public AccountStep Undo(int number) => Update(Find(number) with { State = StepState.NotStarted, Failure = null });

    private AccountStep Find(int number) =>
        steps.FirstOrDefault(s => s.Number == number) ?? throw new ProfileException(Problem.Unknown);

    private AccountStep Update(AccountStep step)
    {
        Save(steps.Select(s => s.Number == step.Number ? step : s));
        return step;
    }

    private void Save(IEnumerable<AccountStep> next)
    {
        if (profile.Closed) throw new ProfileException(Problem.NotAllowed);
        var list = next.ToList();
        Files.Replace(file, new Stored(1, list));
        steps = list; // only once it is on disk
    }

    private static AccountStep NewStep(List<AccountStep> existing, AccountProvider provider, string label)
    {
        if (existing.Count >= Most) throw new ProfileException(Problem.TooMany);
        if (!AccountStep.IsLabel(label)) throw new ProfileException(Problem.BadName);
        if (!Enum.IsDefined(provider)) throw new ProfileException(Problem.BadFile);
        if (existing.Any(s => s.Provider == provider && ProfileDetails.SameName(s.Label, label)))
            throw new ProfileException(Problem.NameTaken);
        return new AccountStep(existing.Count == 0 ? 1 : existing.Max(s => s.Number) + 1, provider, label, StepState.NotStarted, 0, null);
    }

    private static bool Valid(List<AccountStep> list) =>
        list.Count <= Most
        && list.All(s => s is not null && s.Number is > 0 and < 1_000_000 && s.Attempts is >= 0 and <= 1000
            && AccountStep.IsLabel(s.Label) && Enum.IsDefined(s.Provider) && Enum.IsDefined(s.State)
            && (s.Failure is null || Enum.IsDefined(s.Failure.Value))
            && (s.State == StepState.Failed) == (s.Failure is not null))
        && list.Select(s => s.Number).Distinct().Count() == list.Count;
}
