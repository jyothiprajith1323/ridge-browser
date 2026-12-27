using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Ridge.Profiles;
using static Ridge.Profiles.Tests.Check;

namespace Ridge.Profiles.Tests;

internal static class ServiceCases
{
    public const string CrashWord = "crash-in-switch";

    private static readonly Func<Task<bool>> Stops = () => Task.FromResult(true);
    private static readonly Func<Task<bool>> Runs = () => Task.FromResult(false);

    private static readonly List<ProfileService> made = [];

    private static ProfileService Service(string folder, TimeSpan? limit = null)
    {
        var service = new ProfileService(folder, _ => true, limit);
        made.Add(service);
        return service;
    }

    /// <summary>Closes every service a case made: Windows deletes no folder whose lock is still held.</summary>
    private static void Scratch(Action<string> body) => Check.Scratch(folder =>
    {
        made.Clear();
        try { body(folder); }
        finally { foreach (var service in made.Where(s => s.Current is not null)) Wait(service.ExitAsync(Stops)); }
    });

    private static ProfileService Begun(string folder, TimeSpan? limit = null)
    {
        var service = Service(folder, limit);
        Wait(service.StartAsync());
        return service;
    }

    private static string[] In(string folder, string part) => Directory.GetDirectories(Path.Combine(folder, part));

    private static string Of(string folder, ProfileSummary p) => Path.Combine(folder, "profiles", "profile-" + p.Id);

    private static void Put(BrowserSession session, string text) => File.WriteAllText(Path.Combine(session.BrowserData, "Cookies"), text);

    private static string Get(BrowserSession session) => File.ReadAllText(Path.Combine(session.BrowserData, "Cookies"));

    /// <summary>Whether another window could open it now: its lock is free.</summary>
    private static bool Free(string folder, ProfileSummary p)
    {
        try { Store(folder).Open(p.Id).Dispose(); return true; }
        catch (ProfileException error) when (error.Problem == Problem.InUse) { return false; }
    }

    /// <summary>Runs in a second process: ends it, without any cleanup, once the old engine has stopped.</summary>
    public static int CrashInSwitch(string root, string target)
    {
        var service = Begun(root);
        Wait(service.SwitchAsync(service.List().Single(p => p.Name == "Before").Id, Stops));
        service.StartAutomation();
        Wait(service.SwitchAsync(ProfileId.Parse(target), () =>
        {
            Process.GetCurrentProcess().Kill();
            Thread.Sleep(Timeout.Infinite);
            return Task.FromResult(true);
        }));
        return 0;
    }

    /// <summary>One thread with a queue, as an interface thread has.</summary>
    private sealed class OneThread : SynchronizationContext
    {
        private readonly BlockingCollection<(SendOrPostCallback Body, object? State)> queue = [];
        public override void Post(SendOrPostCallback d, object? state) => queue.Add((d, state));

        public void Run(Func<Task> body)
        {
            var before = Current;
            SetSynchronizationContext(this);
            try
            {
                var task = body();
                task.ContinueWith(_ => queue.CompleteAdding(), TaskScheduler.Default);
                foreach (var (work, state) in queue.GetConsumingEnumerable()) work(state);
                task.GetAwaiter().GetResult();
            }
            finally { SetSynchronizationContext(before); }
        }
    }

    public static IEnumerable<(string, Action)> All()
    {
        yield return ("a start without a profile gives a guest", () => Scratch(folder =>
        {
            var service = Service(folder);
            True(service.Current is null);
            Refused(Problem.NotAllowed, () => service.SwitchToGuestAsync(Stops));
            Refused(Problem.NotAllowed, () => service.StartAutomation());
            var started = Wait(service.StartAsync());
            Same(SessionKind.Guest, started.Current.Kind);
            Same(Persistence.Disposable, started.Current.Persistence);
            True(started.NotOpened is null && ReferenceEquals(started.Current, service.Current));
            Refused(Problem.NotAllowed, () => service.StartAsync());
            Refused(Problem.NotAllowed, () => service.Checklist());
        }));
        yield return ("a start opens the wanted profile, or a guest and says why", () => Scratch(folder =>
        {
            var one = Begun(folder);
            var p = one.Create("P", ProfileKind.Personal);
            var second = Service(folder);
            var opened = Wait(second.StartAsync(p.Id)).Current;
            Same((p.Id.Value, "P", Persistence.Persistent, SessionKind.Profile), (opened.Id, opened.Name, opened.Persistence, opened.Kind));
            var third = Wait(Service(folder).StartAsync(p.Id));
            Same(Problem.InUse, third.NotOpened);
            Same(SessionKind.Guest, third.Current.Kind);
            Same(Problem.Unknown, Wait(Service(folder).StartAsync(ProfileId.Parse(new string('a', 32)))).NotOpened);
        }));
        yield return ("a start finishes what an earlier run left", () => Scratch(folder =>
        {
            var p = Store(folder).Create("P", ProfileKind.Personal);
            Directory.Move(Path.Combine(folder, "profiles", "profile-" + p.Id), Path.Combine(folder, "profiles", "trash-" + p.Id));
            foreach (var (part, word) in new[] { ("guests", "guest-"), ("agents", "agent-") })
            {
                var name = word + new string('b', 32);
                var left = Directory.CreateDirectory(Path.Combine(folder, part, name, "browser")).Parent!.FullName;
                File.WriteAllText(Path.Combine(left, "ridge-temporary"), name);
            }
            var started = Wait(Service(folder).StartAsync());
            Same(new Recovery(0, 1, 0, 0), started.Profiles);
            Same((2, 0), (started.SessionsRemoved, started.SessionsKept));
            Same(1, In(folder, "guests").Length);
        }));
        yield return ("leftovers that cannot be looked at do not keep a person out", () => Scratch(folder =>
        {
            Begun(folder);
            // Another window is in the middle of a change.
            using var busy = new FileStream(Path.Combine(folder, "profiles", "store.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var started = Wait(Service(folder).StartAsync());
            Same((Problem.Busy, SessionKind.Guest), (started.NotTidied!.Value, started.Current.Kind));
        }));
        yield return ("a switch reserves the next, stops the engine, then hands over", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var a = service.Create("A", ProfileKind.Personal);
            var b = service.Create("B", ProfileKind.Company);
            Wait(service.SwitchAsync(a.Id, Stops));
            var calls = 0;
            var switched = Wait(service.SwitchAsync(b.Id, () =>
            {
                calls++;
                Same(a.Id.Value, service.Current!.Id);
                True(!Free(folder, a) && !Free(folder, b), "both are held while the engine stops");
                return Task.FromResult(true);
            }));
            Same((b.Id.Value, false), (switched.Current.Id, switched.LeftFiles));
            True(Free(folder, a) && !Free(folder, b));
            Same(b.Id, service.List().Single(p => p.Current).Id);
            // To where it already is: nothing is closed.
            True(ReferenceEquals(service.Current, Wait(service.SwitchAsync(b.Id, () => { calls++; return Task.FromResult(true); })).Current));
            Same(1, calls);
        }));
        yield return ("a failed callback keeps the current session and frees the next", () => Scratch(folder =>
        {
            var service = Begun(folder, TimeSpan.FromMilliseconds(200));
            var a = service.Create("A", ProfileKind.Personal);
            var b = service.Create("B", ProfileKind.Company);
            Wait(service.SwitchAsync(a.Id, Stops));
            Put(service.Current!, "kept");
            var before = service.Current;
            var changes = 0;
            service.Changed += () => changes++;
            foreach (var bad in new Func<Task<bool>>[]
            {
                Runs, () => throw new InvalidOperationException("at once"),
                async () => { await Task.Yield(); throw new TimeoutException(); },
                () => Task.FromCanceled<bool>(new CancellationToken(true)),
                () => new TaskCompletionSource<bool>().Task, // never answers
                () => null!,
            })
            {
                Refused(Problem.EngineRunning, () => service.SwitchAsync(b.Id, bad));
                Refused(Problem.EngineRunning, () => service.SwitchToGuestAsync(bad));
                True(ReferenceEquals(before, service.Current) && !Free(folder, a) && Free(folder, b));
                Same("kept", Get(service.Current!));
                Same(0, In(folder, "guests").Length);
            }
            Same(0, changes);
            // The same callback may be called again, and may succeed then.
            var tries = 0;
            Func<Task<bool>> second = () => Task.FromResult(++tries == 2);
            Refused(Problem.EngineRunning, () => service.SwitchAsync(b.Id, second));
            Same(b.Id.Value, Wait(service.SwitchAsync(b.Id, second)).Current.Id);
            Same((2, 1), (tries, changes));
        }));
        yield return ("a next profile that cannot be opened stops nothing", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var a = service.Create("A", ProfileKind.Personal);
            var bad = service.Create("Bad", ProfileKind.Custom);
            var busy = service.Create("Busy", ProfileKind.Custom);
            File.WriteAllText(Path.Combine(Of(folder, bad), "profile.json"), "junk");
            Wait(service.SwitchAsync(a.Id, Stops));
            using var elsewhere = Store(folder).Open(busy.Id);
            Func<Task<bool>> never = () => { True(false, "closeViews was called"); return Stops(); };
            Refused(Problem.Damaged, () => service.SwitchAsync(bad.Id, never));
            Refused(Problem.InUse, () => service.SwitchAsync(busy.Id, never));
            Refused(Problem.Unknown, () => service.SwitchAsync(ProfileId.Parse(new string('c', 32)), never));
            Same(a.Id.Value, service.Current!.Id);
        }));
        yield return ("a second change during a switch is refused, reading works", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var a = service.Create("A", ProfileKind.Personal);
            var b = service.Create("B", ProfileKind.Company);
            var gone = new TaskCompletionSource<bool>();
            var asked = new TaskCompletionSource();
            var calls = 0;
            var first = service.SwitchAsync(a.Id, () => { calls++; asked.SetResult(); return gone.Task; });
            True(asked.Task.Wait(10_000));
            Refused(Problem.Changing, () => service.SwitchAsync(b.Id, Stops));
            Refused(Problem.Changing, () => service.SwitchAsync(a.Id, Stops));
            Refused(Problem.Changing, () => service.SwitchToGuestAsync(Stops));
            Refused(Problem.Changing, () => service.DeleteAsync(b.Id, "B"));
            Refused(Problem.Changing, () => service.ExitAsync(Stops));
            Refused(Problem.Changing, () => service.Rename(b.Id, "C"));
            Same(SessionKind.Guest, service.Current!.Kind);
            Same(2, service.List().Count);
            gone.SetResult(true);
            Same(a.Id.Value, Wait(first).Current.Id);
            Same(1, calls);
        }));
        yield return ("a killed process in the middle of a switch loses nothing", () => Scratch(folder =>
        {
            var store = Store(folder);
            var a = store.Create("Before", ProfileKind.Personal);
            var b = store.Create("After", ProfileKind.Company);
            foreach (var p in new[] { a, b })
                using (var open = store.Open(p.Id)) File.WriteAllText(Path.Combine(open.BrowserData, "Cookies"), p.Details!.Name);
            var self = Environment.ProcessPath!;
            string[] arguments = [CrashWord, folder, b.Id.Value];
            if (Path.GetFileNameWithoutExtension(self) == "dotnet") arguments = [Assembly.GetExecutingAssembly().Location, .. arguments];
            using var child = Process.Start(new ProcessStartInfo(self, arguments) { UseShellExecute = false })!;
            True(child.WaitForExit(60_000), "the second process ended");
            True(child.ExitCode != 0, "it was killed and did not finish");
            Same(1, In(folder, "agents").Length);

            var service = Service(folder);
            var started = Wait(service.StartAsync(a.Id));
            Same((null, new Recovery(0, 0, 0, 0), 0), (started.NotOpened, started.Profiles, started.SessionsKept));
            Same("Before", Get(started.Current));
            Same("After", Get(Wait(service.SwitchAsync(b.Id, Stops)).Current));
            Same(0, In(folder, "agents").Length);
        }));
        yield return ("deleting needs a closed profile and its exact name", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var a = service.Create("A", ProfileKind.Personal);
            var b = service.Create("B", ProfileKind.Company);
            Wait(service.SwitchAsync(a.Id, Stops));
            Refused(Problem.InUse, () => service.DeleteAsync(a.Id, "A"));
            Refused(Problem.NotConfirmed, () => service.DeleteAsync(b.Id, "b"));
            Same(2, service.List().Count);
            Same(a.Id.Value, service.Current!.Id);
            True(Wait(service.DeleteAsync(b.Id, "B")));
            Same(a.Id, service.List().Single().Id);
        }));
        yield return ("a closed guest leaves nothing", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var p = service.Create("P", ProfileKind.Personal);
            Put(service.Current!, "guest-canary");
            Directory.CreateDirectory(Path.Combine(service.Current!.BrowserData, "EBWebView", "Default"));
            var first = service.Current.BrowserData;
            var fresh = Wait(service.SwitchToGuestAsync(Stops));
            True(fresh.Current.BrowserData != first && !fresh.LeftFiles && !Directory.Exists(first));
            True(!Directory.EnumerateFileSystemEntries(fresh.Current.BrowserData).Any(), "starts empty");
            True(!Wait(service.SwitchAsync(p.Id, Stops)).LeftFiles);
            Same(0, In(folder, "guests").Length);
            True(Directory.EnumerateFiles(folder, "Cookies", SearchOption.AllDirectories).All(f => !File.ReadAllText(f).Contains("canary")));
        }));
        yield return ("a guest that cannot be removed yet is reported and swept later", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var data = service.Current!.BrowserData;
            using (File.Open(Path.Combine(data, "lockfile"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                True(Wait(service.SwitchToGuestAsync(Stops)).LeftFiles);
            True(Directory.Exists(data));
            Same((1, 1), Wait(Service(folder).StartAsync()) is var s ? (s.SessionsRemoved, s.SessionsKept) : default);
            True(!Directory.Exists(data));
        }));
        yield return ("automation runs beside the current session and leaves nothing", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var p = service.Create("P", ProfileKind.Personal);
            Wait(service.SwitchAsync(p.Id, Stops));
            Put(service.Current!, "person");
            var one = service.StartAutomation();
            var two = service.StartAutomation();
            Put(one, "robot");
            Same((SessionKind.Automation, Persistence.Disposable), (one.Kind, one.Persistence));
            True(one.Id != two.Id && one.BrowserData != two.BrowserData);
            Same(p.Id.Value, service.Current!.Id);
            Same("person", Get(service.Current));
            Same(1, service.List().Count);
            True(Wait(service.CloseAutomationAsync(one.Id, Stops)));
            Refused(Problem.Unknown, () => service.CloseAutomationAsync(one.Id, Stops));
            Same(1, In(folder, "agents").Length);
        }));
        yield return ("automation cannot be given a kept profile", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var p = service.Create("P", ProfileKind.Personal);
            Refused(Problem.Unknown, () => service.CloseAutomationAsync(p.Id.Value, Stops));
            Refused(Problem.Unknown, () => service.CloseAutomationAsync(service.Current!.Id, Stops));
            var one = service.StartAutomation();
            True(one.BrowserData.StartsWith(Path.Combine(folder, "agents") + Path.DirectorySeparatorChar, StringComparison.Ordinal));
            Refused(Problem.Unknown, () => ProfileId.Parse(one.Id));
            // By shape as well: starting one takes nothing, and nothing public accepts a session.
            Same(0, typeof(ProfileService).GetMethod(nameof(ProfileService.StartAutomation))!.GetParameters().Length);
            True(typeof(ProfileService).GetMethods().Where(m => m.Name.Contains("Automation"))
                .All(m => m.GetParameters().All(a => a.ParameterType != typeof(ProfileId))));
        }));
        yield return ("an automation engine that still runs keeps its folder", () => Scratch(folder =>
        {
            var service = Begun(folder, TimeSpan.FromMilliseconds(200));
            var one = service.StartAutomation();
            Put(one, "robot");
            foreach (var bad in new Func<Task<bool>>[] { Runs, () => throw new InvalidOperationException(), () => new TaskCompletionSource<bool>().Task })
            {
                Refused(Problem.EngineRunning, () => service.CloseAutomationAsync(one.Id, bad));
                Same("robot", Get(one));
            }
            var gone = new TaskCompletionSource<bool>();
            var slow = Service(folder);
            Wait(slow.StartAsync());
            var other = slow.StartAutomation();
            var closing = slow.CloseAutomationAsync(other.Id, () => gone.Task);
            Refused(Problem.Changing, () => slow.CloseAutomationAsync(other.Id, Stops));
            Wait(slow.SwitchToGuestAsync(Stops)); // the person is not held up by it
            gone.SetResult(true);
            True(Wait(closing));
            True(Wait(service.CloseAutomationAsync(one.Id, Stops)));
            Same(0, In(folder, "agents").Length);
        }));
        yield return ("an exit removes temporary sessions and ends the service", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var p = service.Create("P", ProfileKind.Personal);
            service.StartAutomation();
            foreach (var bad in new Func<Task<bool>>[] { Runs, () => throw new InvalidOperationException() })
            {
                Refused(Problem.EngineRunning, () => service.ExitAsync(bad));
                Same((1, 1), (In(folder, "guests").Length, In(folder, "agents").Length));
                Same(SessionKind.Guest, service.Current!.Kind);
            }
            True(Wait(service.ExitAsync(() =>
            {
                Refused(Problem.NotAllowed, () => service.StartAutomation());
                return Stops();
            })));
            Same((0, 0), (In(folder, "guests").Length, In(folder, "agents").Length));
            True(service.Current is null);
            Refused(Problem.NotAllowed, () => service.StartAsync());
            Refused(Problem.NotAllowed, () => service.SwitchAsync(p.Id, Stops));
            Refused(Problem.NotAllowed, () => service.StartAutomation());
            Refused(Problem.NotAllowed, () => service.ExitAsync(Stops));
            Same(1, service.List().Count);
        }));
        yield return ("two windows over one root do not disturb each other", () => Scratch(folder =>
        {
            var both = new[] { Service(folder), Service(folder) };
            Parallel.ForEach(both, s => Wait(s.StartAsync()));
            Parallel.For(0, 12, i =>
            {
                for (; ; )
                {
                    try { both[i % 2].Create($"P{i}", ProfileKind.Custom); return; }
                    catch (ProfileException error) when (error.Problem is Problem.Changing or Problem.Busy) { Thread.Sleep(10); }
                }
            });
            Same(12, both[0].List().Count);
            var (a, b) = (both[0].List()[0], both[0].List()[1]);
            Put(both[0].Current!, "first");
            // Both want the same one at the same moment: exactly one gets it, and the other keeps its guest.
            var results = new Problem?[2];
            Parallel.For(0, 2, i =>
            {
                try { Wait(both[i].SwitchAsync(a.Id, Stops)); }
                catch (ProfileException error) { results[i] = error.Problem; }
            });
            Same(1, results.Count(r => r is null));
            Same(1, results.Count(r => r == Problem.InUse));
            var (winner, loser) = results[0] is null ? (both[0], both[1]) : (both[1], both[0]);
            Same(SessionKind.Guest, loser.Current!.Kind);
            Refused(Problem.InUse, () => loser.DeleteAsync(a.Id, a.Name!));
            Wait(loser.SwitchAsync(b.Id, Stops));
            loser.Rename(a.Id, "From the other window");
            Same("From the other window", winner.List().Single(p => p.Current).Name);
            Refused(Problem.NameTaken, () => winner.Create("from the other window", ProfileKind.Custom));
            // A third start sweeps nothing that is in use.
            winner.StartAutomation();
            Same((0, 1), Wait(Service(folder).StartAsync()) is var s ? (s.SessionsRemoved, s.SessionsKept) : default);
        }));
        yield return ("a damaged description is listed, repaired and deletable by its ID", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var p = service.Create("P", ProfileKind.Personal);
            var q = service.Create("Q", ProfileKind.Personal);
            File.WriteAllText(Path.Combine(Of(folder, p), "browser", "Cookies"), "data");
            foreach (var one in new[] { p, q }) File.WriteAllText(Path.Combine(Of(folder, one), "profile.json"), "junk");
            var row = service.List().Single(r => r.Id == p.Id);
            True(row is { Damaged: true, Name: null, Kind: null, Avatar: null, Settings: null, Current: false });
            Refused(Problem.Damaged, () => service.Rename(p.Id, "New"));
            True(!service.Repair(p.Id, "Back", ProfileKind.Research).Damaged);
            Same("data", Get(Wait(service.SwitchAsync(p.Id, Stops)).Current));
            Refused(Problem.NotConfirmed, () => service.DeleteAsync(q.Id, "Q"));
            True(Wait(service.DeleteAsync(q.Id, q.Id.Value)));
        }));
        yield return ("avatar and settings belong to one profile", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var a = service.Create("A", ProfileKind.Personal, new Avatar(AvatarSymbol.Star, AvatarColour.Rose));
            var b = service.Create("B", ProfileKind.Company);
            Wait(service.SwitchAsync(a.Id, Stops));
            var changed = service.SetSettings(a.Id, new ProfileSettings(true, false, true));
            True(changed.Current);
            service.SetAvatar(b.Id, new Avatar(AvatarSymbol.Book, AvatarColour.Green));
            Same("New", service.Rename(a.Id, "New").Name);
            Same("New", service.Current!.Name);
            Wait(service.SwitchAsync(b.Id, Stops));
            var rows = Service(folder).List();
            var (first, second) = (rows.Single(r => r.Id == a.Id), rows.Single(r => r.Id == b.Id));
            Same((new ProfileSettings(true, false, true), new Avatar(AvatarSymbol.Star, AvatarColour.Rose)), (first.Settings!, first.Avatar!));
            Same((ProfileSettings.Default, new Avatar(AvatarSymbol.Book, AvatarColour.Green)), (second.Settings!, second.Avatar!));
        }));
        yield return ("progress shows numbers and never a label", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var a = service.Create("A", ProfileKind.Personal);
            var b = service.Create("B", ProfileKind.Company);
            Wait(service.SwitchAsync(a.Id, Stops));
            var plan = service.Checklist();
            True(ReferenceEquals(plan, service.Checklist()));
            plan.Add(AccountProvider.GitHub, "label-canary");
            plan.Add(AccountProvider.Microsoft, "other-canary");
            plan.Skip(1);
            var expected = new Progress(2, 0, 1, 0, 1);
            Same(expected, service.Progress(a.Id));
            Same(expected, Service(folder).Progress(a.Id)); // another window, while it is open here
            Same(new Progress(0, 0, 0, 0, 0), service.Progress(b.Id));
            True(!System.Text.Json.JsonSerializer.Serialize(service.List()).Contains("canary"));
            True(typeof(Progress).GetProperties(BindingFlags.Public | BindingFlags.Instance).All(p => p.PropertyType == typeof(int)));
            Wait(service.SwitchAsync(b.Id, Stops));
            Refused(Problem.NotAllowed, () => plan.Skip(2));
            Same(0, service.Checklist().Steps.Count);
            Same(expected, service.Progress(a.Id));
            File.WriteAllText(Path.Combine(Of(folder, a), "shell", "migration.json"), "junk");
            Refused(Problem.BadFile, () => service.Progress(a.Id));
        }));
        yield return ("the event follows each change and no refusal", () => Scratch(folder =>
        {
            var service = Service(folder);
            var seen = 0;
            service.Changed += () => { seen++; service.List(); }; // reading from the event is allowed
            void Raises(int times, Action body) { seen = 0; body(); Same(times, seen); }
            Raises(1, () => Wait(service.StartAsync()));
            ProfileSummary p = null!;
            Raises(1, () => p = service.Create("P", ProfileKind.Personal));
            Raises(1, () => service.Rename(p.Id, "Q"));
            Raises(1, () => service.SetAvatar(p.Id, new Avatar(AvatarSymbol.Star, AvatarColour.Rose)));
            Raises(1, () => service.SetSettings(p.Id, new ProfileSettings(true, true, true)));
            Raises(0, () => Refused(Problem.BadName, () => service.Rename(p.Id, "")));
            Raises(0, () => Refused(Problem.NotConfirmed, () => service.DeleteAsync(p.Id, "P")));
            Raises(1, () => Wait(service.DeleteAsync(p.Id, "Q")));
            Raises(1, () => Wait(service.ExitAsync(Stops)));
        }));
        yield return ("the callback, the event and the result arrive on the caller's thread", () => Scratch(folder =>
        {
            new OneThread().Run(async () =>
            {
                var home = Environment.CurrentManagedThreadId;
                void Home() => Same(home, Environment.CurrentManagedThreadId);
                var service = Service(folder);
                service.Changed += Home;
                await service.StartAsync();
                Home();
                var p = service.Create("P", ProfileKind.Personal);
                Exception? wrong = null;
                await service.SwitchAsync(p.Id, async () =>
                {
                    try { Home(); await Task.Delay(1); Home(); } catch (Exception error) { wrong = error; }
                    return true;
                });
                Home();
                True(wrong is null, "the callback ran at home");
                await service.ExitAsync(Stops);
                Home();
            });
        }));
        yield return ("nothing but BrowserData carries a path", () => Scratch(folder =>
        {
            var service = Begun(folder);
            var p = service.Create("P", ProfileKind.Personal);
            var opened = Wait(service.SwitchAsync(p.Id, Stops)).Current;
            foreach (var text in new[] { opened.ToString(), new Switched(opened, false).ToString(), p.ToString(), opened.Id, opened.Name })
                True(!text.Contains(folder) && !text.Contains(Path.DirectorySeparatorChar), "no path");
            // The system's own error would name the folder.
            var blocked = Path.Combine(folder, "blocked");
            File.WriteAllText(blocked, "");
            Refused(Problem.Disk, () => Service(blocked));
        }));
    }
}
