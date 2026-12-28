// Made-up profiles in temporary folders, on one thread as in the window. No packages. Every expected case must run
// and pass: one that goes missing or is added without being listed fails the run.
using System.Collections.Concurrent;
using Ridge.Experience;
using Ridge.ProfilePage;
using Ridge.Profiles;

const ProfileAbility Everything = ProfileAbility.Create | ProfileAbility.Rename | ProfileAbility.Switch | ProfileAbility.Guest;
string[] expected =
[
    "a guest is listed first, and is the current one", "a new and a renamed profile appear", "refusals are the service's own sentences",
    "a switch closes the views once, on this thread", "a switch that cannot close the views changes nothing", "what the host leaves out is refused",
    "a damaged profile is listed as damaged", "the checklist is numbers, and only for a kept profile", "answers and the event come back to this thread",
];
var cases = new Dictionary<string, Func<ProfileService, string, Task>>
{
    ["a guest is listed first, and is the current one"] = async (service, _) =>
    {
        service.Create("A", ProfileKind.Personal);
        var page = new RidgeProfiles(service, Everything, Closes);
        Same(1, page.All.Count);
        await page.Refresh();
        Same("Guest A", string.Join(' ', page.All.Select(p => p.Name)));
        True(page.All[0] is { Temporary: true } guest && guest.Id == page.CurrentId, "the guest");
        True(page.All[1] is { Temporary: false, Damaged: false }, "the kept one");
    },
    ["a new and a renamed profile appear"] = async (service, _) =>
    {
        var page = new RidgeProfiles(service, Everything, Closes);
        Same(null, await page.Create("One"));
        Same(null, await page.Rename(page.All[1].Id, "Two"));
        Same("Two", page.All.Single(p => !p.Temporary).Name);
        True(page.All[0].Temporary, "creating one does not open it");
    },
    ["refusals are the service's own sentences"] = async (service, _) =>
    {
        var page = new RidgeProfiles(service, Everything, Closes);
        await page.Create("One");
        Same(new ProfileException(Problem.NameTaken).Message, await page.Create("One"));
        Same(new ProfileException(Problem.BadName).Message, await page.Create(""));
        Same(new ProfileException(Problem.Unknown).Message, await page.Switch("../x"));
        Same(new ProfileException(Problem.Unknown).Message, await page.Rename(new string('0', 32), "X"));
    },
    ["a switch closes the views once, on this thread"] = async (service, _) =>
    {
        var (closed, here) = (0, Environment.CurrentManagedThreadId);
        var page = new RidgeProfiles(service, Everything, () => { closed++; Same(here, Environment.CurrentManagedThreadId); return Task.FromResult(true); });
        await page.Create("One");
        var one = page.All[1].Id;
        Same(null, await page.Switch(one));
        Same((1, one, 1), (closed, page.CurrentId, page.All.Count));
        Same(null, await page.Guest());
        Same((2, true, 2), (closed, page.All[0].Temporary, page.All.Count));
    },
    ["a switch that cannot close the views changes nothing"] = async (service, _) =>
    {
        var page = new RidgeProfiles(service, Everything, () => Task.FromResult(false));
        await page.Create("One");
        var before = page.CurrentId;
        Same(new ProfileException(Problem.EngineRunning).Message, await page.Switch(page.All[1].Id));
        Same((before, 2), (page.CurrentId, page.All.Count));
    },
    ["what the host leaves out is refused"] = async (service, _) =>
    {
        var page = new RidgeProfiles(service, ProfileAbility.Create, () => throw new InvalidOperationException("the views were closed"));
        await page.Create("One");
        var before = page.CurrentId;
        foreach (var why in (string?[])[await page.Switch(page.All[1].Id), await page.Guest(), await page.Rename(page.All[1].Id, "Two")])
            True(why is not null, "refused");
        Same((before, "One"), (page.CurrentId, page.All[1].Name));
    },
    ["a damaged profile is listed as damaged"] = async (service, folder) =>
    {
        var bad = service.Create("One", ProfileKind.Personal);
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "profiles"), "profile.json", SearchOption.AllDirectories)) File.WriteAllText(file, "junk");
        var page = new RidgeProfiles(service, Everything, Closes);
        await page.Refresh();
        Same(new ProfileRow(bad.Id.Value, "Damaged profile", false, true), page.All[1]);
        Same(new ProfileException(Problem.Damaged).Message, await page.Switch(bad.Id.Value));
    },
    ["the checklist is numbers, and only for a kept profile"] = async (service, _) =>
    {
        var page = new RidgeProfiles(service, Everything, Closes);
        await page.Create("One");
        Same(null, page.Move);
        await page.Switch(page.All[1].Id);
        Same(null, page.Move);
        var plan = service.Checklist();
        plan.Add(AccountProvider.GitHub, "label-canary");
        plan.Add(AccountProvider.Microsoft, "other-canary");
        plan.Skip(1);
        await page.Refresh();
        Same(new MoveProgress(2, 0, 1, 0), page.Move);
    },
    ["answers and the event come back to this thread"] = async (service, _) =>
    {
        var (told, here) = (0, Environment.CurrentManagedThreadId);
        var page = new RidgeProfiles(service, Everything, Closes);
        page.Changed += () => { told++; Same(here, Environment.CurrentManagedThreadId); };
        await page.Create("One");
        Same((1, here), (told, Environment.CurrentManagedThreadId));
        await page.Switch(page.All[1].Id);
        Same((2, here), (told, Environment.CurrentManagedThreadId));
        await page.Switch("nonsense");
        Same(2, told);
    },
};

var failed = 0;
foreach (var name in expected)
{
    if (!cases.TryGetValue(name, out var body)) { Console.WriteLine($"MISSING {name}"); failed++; continue; }
    var folder = Directory.CreateTempSubdirectory("ridge-profile-page-test-").FullName;
    try
    {
        OneThread.Run(async () =>
        {
            var service = new ProfileService(folder, _ => true);
            await service.StartAsync();
            try { await body(service, folder); }
            finally { await service.ExitAsync(Closes); }
        });
        Console.WriteLine($"PASS {name}");
    }
    catch (Exception error) { Console.WriteLine($"FAIL {name}: {error.GetType().Name}: {error.Message}"); failed++; }
    finally { Directory.Delete(folder, recursive: true); }
}
foreach (var name in cases.Keys.Except(expected)) { Console.WriteLine($"UNLISTED {name}"); failed++; }
Console.WriteLine($"{expected.Length - failed}/{expected.Length} expected cases passed");
return failed == 0 ? 0 : 1;

static Task<bool> Closes() => Task.FromResult(true);
static void True(bool value, string what) { if (!value) throw new InvalidOperationException($"not true: {what}"); }
static void Same<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"expected {expected}, got {actual}");
}

/// <summary>What the interface thread of a window does with work that comes back to it.</summary>
internal sealed class OneThread : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Do, object? With)> work = [];
    public override void Post(SendOrPostCallback d, object? state) => work.Add((d, state));

    public static void Run(Func<Task> body)
    {
        var (before, mine) = (Current, new OneThread());
        SetSynchronizationContext(mine);
        try
        {
            var all = body();
            var end = DateTime.UtcNow.AddMinutes(2);
            while (!all.IsCompleted)
            {
                if (mine.work.TryTake(out var next, 50)) next.Do(next.With);
                else if (DateTime.UtcNow > end) throw new TimeoutException();
            }
            all.GetAwaiter().GetResult();
        }
        finally { SetSynchronizationContext(before); }
    }
}
