// Developer tool for the profile and migration libraries, for synthetic data only. The shell does
// not use it, MCP cannot reach it, and it opens no browser and no connection.
using Ridge.Profiles;
using Ridge.Profiles.Tool;

const string Usage = """
    ridge-profiles --root FOLDER COMMAND        synthetic data only

      list
      create NAME KIND                          personal, development, research, company, custom
      rename ID NAME
      avatar ID SYMBOL COLOUR
      settings ID SIDEBAR-COLLAPSED DISCARD-IDLE-TABS RESTORE-TABS     each true or false
      delete ID NAME                            type the profile's name to confirm
      export ID FILE | import FILE [NAME]       name, kind, avatar and settings; no browser data
      repair ID NAME KIND
      recover
      hold ID | hold-agent | hold-guest         prints the browser folder, keeps it until input ends

      accounts ID                               the sign-in checklist and its progress
      add-account ID PROVIDER LABEL             microsoft, google, gitHub, organisation, otherWebsite
      import-accounts ID FILE
      simulate ID NUMBER ok|FAILURE             a pretend sign-in; contacts nobody
      session-ended | skip | undo  ID NUMBER
      guide PROVIDER
    """;

if (args is not ["--root", var root, var command, .. var rest])
{
    Console.Error.WriteLine(Usage);
    return 2;
}
try
{
    // Profiles and temporary sessions sit side by side, never one inside the other.
    var profiles = Path.Combine(root, "profiles");
    if (command is "hold-agent" or "hold-guest")
    {
        var kind = command == "hold-agent" ? TemporaryKind.Agent : TemporaryKind.Guest;
        var sessions = new TemporarySessions(Path.Combine(root, kind == TemporaryKind.Agent ? "agents" : "guests"), kind, profiles, Ownership.Mine);
        sessions.Sweep();
        using var session = sessions.Start();
        Hold(session.BrowserData);
        return session.Close() ? 0 : 1;
    }
    var store = new ProfileStore(profiles, Ownership.Mine);
    switch (command, rest)
    {
        case ("list", []):
            foreach (var p in store.List())
                Console.WriteLine(p.Details is { } d
                    ? $"{p.Id}  {d.Kind}  {d.Name}  [{d.Avatar.Symbol}/{d.Avatar.Colour}]" : $"{p.Id}  DAMAGED");
            break;
        case ("create", [var name, var kind]): Console.WriteLine(store.Create(name, Word<ProfileKind>(kind)).Id); break;
        case ("rename", [var id, var name]): store.Rename(ProfileId.Parse(id), name); break;
        case ("avatar", [var id, var symbol, var colour]):
            store.SetAvatar(ProfileId.Parse(id), new Avatar(Word<AvatarSymbol>(symbol), Word<AvatarColour>(colour))); break;
        case ("settings", [var id, var side, var discard, var restore]):
            store.SetSettings(ProfileId.Parse(id), new ProfileSettings(Flag(side), Flag(discard), Flag(restore))); break;
        case ("delete", [var id, var name]):
            if (store.Delete(ProfileId.Parse(id), name)) break;
            Console.Error.WriteLine("Some files are still held by another program. Run recover later.");
            return 1;
        case ("export", [var id, var file]): store.Export(ProfileId.Parse(id), file); break;
        case ("import", [var file]): Console.WriteLine(store.Import(file).Id); break;
        case ("import", [var file, var name]): Console.WriteLine(store.Import(file, name).Id); break;
        case ("repair", [var id, var name, var kind]): store.Repair(ProfileId.Parse(id), name, Word<ProfileKind>(kind)); break;
        case ("recover", []): Console.WriteLine(store.Recover()); break;
        case ("hold", [var id]):
            using (var open = store.Open(ProfileId.Parse(id))) Hold(open.BrowserData);
            break;
        case ("guide", [var provider]): Console.WriteLine(Guidance.For(Word<AccountProvider>(provider))); break;
        default: return Accounts(store, command, rest);
    }
    return 0;
}
catch (ProfileException error)
{
    Console.Error.WriteLine($"{error.Problem}: {error.Message}");
    return 1;
}

static int Accounts(ProfileStore store, string command, string[] rest)
{
    if (rest.Length == 0) { Console.Error.WriteLine(Usage); return 2; }
    using var profile = store.Open(ProfileId.Parse(rest[0]));
    var plan = MigrationPlan.Load(profile);
    switch (command, rest[1..])
    {
        case ("accounts", []):
            foreach (var s in plan.Steps)
                Console.WriteLine($"{s.Number}  {s.Provider}  {s.Label}  {s.State}{(s.Failure is { } f ? $" ({f})" : "")}  attempts {s.Attempts}");
            Console.WriteLine(plan.Progress);
            break;
        case ("add-account", [var provider, var label]): Console.WriteLine(plan.Add(Word<AccountProvider>(provider), label).Number); break;
        case ("import-accounts", [var file]): Console.WriteLine(plan.Import(file)); break;
        case ("simulate", [var n, var outcome]):
            var step = plan.SignIn(Number(n), new Pretend(outcome == "ok" ? null : Word<FailureReason>(outcome)));
            Console.WriteLine($"SIMULATED {step.State}");
            if (step.Failure is { } why) Console.WriteLine(Guidance.After(why));
            break;
        case ("session-ended", [var n]): plan.SessionEnded(Number(n)); break;
        case ("skip", [var n]): plan.Skip(Number(n)); break;
        case ("undo", [var n]): plan.Undo(Number(n)); Console.WriteLine(Guidance.Rollback); break;
        default: Console.Error.WriteLine(Usage); return 2;
    }
    return 0;
}

static void Hold(string folder)
{
    Console.WriteLine(folder);
    Console.Out.Flush();
    while (Console.In.ReadLine() is not null) { }
}

static T Word<T>(string text) where T : struct, Enum =>
    Enum.GetNames<T>().Contains(text, StringComparer.OrdinalIgnoreCase)
        ? Enum.Parse<T>(text, ignoreCase: true) : throw new ProfileException(Problem.BadFile);

static bool Flag(string text) => bool.TryParse(text, out var value) ? value : throw new ProfileException(Problem.BadFile);

static int Number(string text) => int.TryParse(text, out var value) ? value : throw new ProfileException(Problem.Unknown);

internal sealed class Pretend(FailureReason? failure) : ISignIn
{
    public bool Synthetic => true;
    public SignInResult SignIn(AccountProvider provider) => new(failure is null, failure);
}
