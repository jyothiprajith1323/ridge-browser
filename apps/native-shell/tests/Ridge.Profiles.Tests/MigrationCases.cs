using System.Reflection;
using Ridge.Profiles;
using static Ridge.Profiles.Tests.Check;

namespace Ridge.Profiles.Tests;

internal static class MigrationCases
{
    private sealed class Fixture(Func<AccountProvider, SignInResult> page, bool synthetic = true) : ISignIn
    {
        public bool Synthetic => synthetic;
        public SignInResult SignIn(AccountProvider provider) => page(provider);
    }

    private static readonly Fixture Works = new(_ => new(true, null));

    private static Fixture Fails(FailureReason reason) => new(_ => new(false, reason));

    private static void Plan(Action<ProfileStore, ProfileId, string> body) => Scratch(folder =>
    {
        var store = Store(folder);
        body(store, store.Create("Synthetic", ProfileKind.Personal).Id, folder);
    });

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("a simulated migration completes", () => Plan((store, id, _) =>
        {
            using var profile = store.Open(id);
            var plan = MigrationPlan.Load(profile);
            foreach (var provider in Enum.GetValues<AccountProvider>()) plan.Add(provider, "test");
            foreach (var step in plan.Steps.ToArray()) Same(StepState.SignedIn, plan.SignIn(step.Number, Works).State);
            Same(new Progress(5, 5, 0, 0, 0), plan.Progress);
        }));
        yield return ("a real sign-in is refused until acceptance", () => Plan((store, id, _) =>
        {
            using var profile = store.Open(id);
            var plan = MigrationPlan.Load(profile);
            plan.Add(AccountProvider.GitHub, "test");
            var opened = false;
            Refused(Problem.NotAccepted, () => plan.SignIn(1, new Fixture(_ => { opened = true; return new(true, null); }, synthetic: false)));
            True(!opened);
            Same(StepState.NotStarted, plan.Steps[0].State);
            var field = typeof(MigrationPlan).GetField(nameof(MigrationPlan.RealAccountsAccepted), BindingFlags.Public | BindingFlags.Static)!;
            True(field.IsLiteral && field.GetRawConstantValue() is false, "a constant that is off");
        }));
        yield return ("an interrupted sign-in resumes as interrupted", () => Plan((store, id, _) =>
        {
            using (var profile = store.Open(id))
            {
                var plan = MigrationPlan.Load(profile);
                plan.Add(AccountProvider.Microsoft, "one");
                plan.Add(AccountProvider.GitHub, "two");
                plan.SignIn(1, Works);
                // The computer stops while the provider's page is open.
                try { plan.SignIn(2, new Fixture(_ => throw new OperationCanceledException())); True(false); } catch (OperationCanceledException) { }
            }
            using var again = store.Open(id);
            var resumed = MigrationPlan.Load(again);
            Same(StepState.SignedIn, resumed.Steps[0].State);
            Same(StepState.Interrupted, resumed.Steps[1].State);
            Same(StepState.SignedIn, resumed.SignIn(2, Works).State);
            Same(2, resumed.Steps[1].Attempts);
        }));
        yield return ("a write cut short keeps the last saved plan", () => Plan((store, id, _) =>
        {
            using var profile = store.Open(id);
            MigrationPlan.Load(profile).Add(AccountProvider.Google, "one");
            var half = Path.Combine(profile.ShellState, "migration.json.new");
            File.WriteAllText(half, "{\"version\":1,\"acc");
            Same("one", MigrationPlan.Load(profile).Steps.Single().Label);
            True(!File.Exists(half));
        }));
        yield return ("failure, retry, expiry, skip and undo", () => Plan((store, id, _) =>
        {
            using var profile = store.Open(id);
            var plan = MigrationPlan.Load(profile);
            plan.Add(AccountProvider.Google, "one");
            foreach (var reason in Enum.GetValues<FailureReason>())
            {
                Same(reason, plan.SignIn(1, Fails(reason)).Failure);
                True(Guidance.After(reason).Length > 0);
            }
            Same(1, plan.Progress.Failed);
            Refused(Problem.NotAllowed, () => plan.SessionEnded(1));
            plan.SignIn(1, Works);
            Refused(Problem.NotAllowed, () => plan.SignIn(1, Works));
            Refused(Problem.NotAllowed, () => plan.Skip(1));
            Same(StepState.NeedsSignIn, plan.SessionEnded(1).State);
            Same(1, plan.Progress.Remaining);
            plan.SignIn(1, Works);
            Same(StepState.NotStarted, plan.Undo(1).State);
            Same(StepState.Skipped, plan.Skip(1).State);
            Same(0, plan.Progress.Remaining);
            Refused(Problem.Unknown, () => plan.Skip(9));
        }));
        yield return ("addresses and odd labels are refused", () => Plan((store, id, _) =>
        {
            using var profile = store.Open(id);
            var plan = MigrationPlan.Load(profile);
            foreach (var bad in new[] { "someone@example.org", "", "a\nb", new string('x', 41) })
                Refused(Problem.BadName, () => plan.Add(AccountProvider.Google, bad));
            plan.Add(AccountProvider.Google, "main");
            Refused(Problem.NameTaken, () => plan.Add(AccountProvider.Google, "Main"));
            plan.Add(AccountProvider.GitHub, "main");
        }));
        yield return ("a checklist with anything extra is refused whole", () => Plan((store, id, folder) =>
        {
            using var profile = store.Open(id);
            var plan = MigrationPlan.Load(profile);
            var file = Path.Combine(folder, "list.json");
            const string item = "{\"provider\":\"gitHub\",\"label\":\"one\"}";
            string List(string items, string extra = "") => $"{{\"format\":\"ridge-account-checklist\",\"version\":1,\"accounts\":[{items}]{extra}}}";
            foreach (var bad in new[]
            {
                List("{\"provider\":\"gitHub\",\"label\":\"one\",\"password\":\"x\"}"),
                List(item + ",{\"provider\":\"gitHub\",\"label\":\"two\",\"cookie\":\"x\"}"),
                List(item, ",\"refreshToken\":\"x\""), List(item + ",null"), List("{\"provider\":\"gitHub\"}"),
                List("{\"provider\":2,\"label\":\"one\"}"), List("{\"provider\":\"myBank\",\"label\":\"one\"}"),
                "name,url,username,password\nx,https://example.org,a,b\n", "", new string(' ', 70000),
            })
            {
                File.WriteAllText(file, bad);
                Refused(Problem.BadFile, () => plan.Import(file));
            }
            File.WriteAllText(file, List(item + "," + item));
            Refused(Problem.NameTaken, () => plan.Import(file));
            Same(0, plan.Steps.Count);
            True(!File.Exists(Path.Combine(profile.ShellState, "migration.json")));
            File.WriteAllText(file, List(item));
            Same(1, plan.Import(file));
        }));
        yield return ("a changed plan is refused and left as it is", () => Plan((store, id, _) =>
        {
            using var profile = store.Open(id);
            MigrationPlan.Load(profile).Add(AccountProvider.GitHub, "one");
            var file = Path.Combine(profile.ShellState, "migration.json");
            var good = File.ReadAllText(file);
            foreach (var bad in new[]
            {
                good.Replace("\"attempts\": 0", "\"attempts\": -1"), good.Replace("notStarted", "failed"),
                good.Replace("\"number\": 1", "\"number\": 1, \"token\": \"x\""), good.Replace("\"one\"", "\"a@b\""), "junk",
            })
            {
                True(bad != good, "the test changed the file");
                File.WriteAllText(file, bad);
                Refused(Problem.BadFile, () => MigrationPlan.Load(profile));
                Same(bad, File.ReadAllText(file));
            }
        }));
        yield return ("a plan belongs to one profile", () => Plan((store, id, _) =>
        {
            var other = store.Create("Other", ProfileKind.Company);
            using var a = store.Open(id);
            using var b = store.Open(other.Id);
            MigrationPlan.Load(a).Add(AccountProvider.GitHub, "one");
            Same(0, MigrationPlan.Load(b).Steps.Count);
        }));
        yield return ("a closed profile's plan cannot be written", () => Plan((store, id, _) =>
        {
            var profile = store.Open(id);
            var plan = MigrationPlan.Load(profile);
            profile.Dispose();
            Refused(Problem.NotAllowed, () => plan.Add(AccountProvider.GitHub, "one"));
        }));
        yield return ("every provider has guidance", () =>
        {
            Same(5, Enum.GetValues<AccountProvider>().Select(Guidance.For).Distinct().Count());
            True(Guidance.Rollback.Contains("Edge was never changed"));
        });
    }
}
