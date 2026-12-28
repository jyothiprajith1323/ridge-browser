using System.Diagnostics;
using Ridge.Experience;

namespace Ridge.Assistants.Tests;

/// <summary>Answers as it is told to, and notes what it was asked.</summary>
internal sealed class Pretend : IOwnerProgram
{
    public string? Path { get; set; } = "/made/up/ridge";
    public bool HasWorkspace { get; set; } = true;
    public List<string> Asked { get; } = [];
    public Func<string, Task<Answer>> Reply { get; set; } = said => Task.FromResult(Cases.Usual(said));
    public Task<Answer> Ask(params string[] arguments)
    {
        var said = string.Join(' ', arguments);
        Asked.Add(said);
        return Reply(said);
    }
}

internal static class Cases
{
    private const string Page = """
        {"version":1,"off":false,"requests_waiting":0,"real_accounts":false,"assistants":[{
         "name":"claude-code","profile":"personal","state":"connected","read_only":false,"last_used_unix":1798380000,
         "sessions":[{"id":7,"kind":"workspace","since_unix":1798379000,"last_used_unix":1798380000}],
         "permissions":[{"id":"drafts","title":"Drafts","about":"Its own drafts","allowed":true}],
         "tools":[{"id":"draft.create","permission":"drafts","writes":true,"on":true,"usable":true}],
         "limits":[{"id":"calls","used":12,"most":1000}]},{
         "name":"codex","profile":"company","state":"idle","read_only":true,"last_used_unix":null,
         "sessions":[],"permissions":[],"tools":[],"limits":[]}]}
        """;
    private const string Past = """
        {"version":1,"rows":[
         {"time_unix":10,"who":"owner","name":"","profile":"","action":"enroll","outcome":"ok","item":null},
         {"time_unix":20,"who":"assistant","name":"claude-code","profile":"personal","action":"draft.create","outcome":"ok","item":3}]}
        """;

    public static Answer Usual(string said) => new(0, said switch { "page" => Page, "page history" => Past, _ => "Done." });

    private static void True(bool value, string what) { if (!value) throw new InvalidOperationException($"not true: {what}"); }
    private static void Same<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new InvalidOperationException($"expected {expected}, got {actual}");
    }
    private static async Task Until(Func<bool> holds, string what)
    {
        for (var since = Stopwatch.StartNew(); !holds(); await Task.Delay(10)) True(since.Elapsed < TimeSpan.FromSeconds(60), what);
    }
    /// <summary>One look, then the page is left.</summary>
    private static async Task Look(RidgeAssistants all, IOwnerProgram _)
    {
        var seen = false;
        void Seen() => seen = true;
        all.Changed += Seen;
        all.Watched = true;
        await Until(() => seen, "the list was read");
        all.Watched = false;
        all.Changed -= Seen;
    }

    public static IEnumerable<(string Name, Func<Task> Body)> All()
    {
        yield return ("the list is read as the program gives it", async () =>
        {
            var ridge = new Pretend();
            var all = new RidgeAssistants(ridge);
            True(all.Unavailable is not null && !all.CanStop, "before the first look nothing is claimed");
            await Look(all, ridge);
            Same(null, all.Unavailable);
            Same(2, all.All.Count);
            var (first, second) = (all.All[0], all.All[1]);
            Same(("claude-code", "personal", AssistantState.Connected, false), (first.Name, first.Profile, first.State, first.ReadOnly));
            Same(1798380000, first.LastUsed!.Value.ToUnixTimeSeconds());
            Same(new Permission("drafts", "Drafts", "Its own drafts", true), first.Permissions.Single());
            Same(new AssistantTool("draft.create", "drafts", true, true, true), first.Tools.Single());
            Same(new Limit("calls", 12, 1000), first.Limits.Single());
            Same((AssistantState.Idle, true, null), (second.State, second.ReadOnly, second.LastUsed));
            Same("draft.create", all.History[0].Action);
            Same(3, all.History[0].Item);
            Same(null, all.History[1].Item);
            True(all.CanStop && !all.Off, "it can be stopped");
        });
        yield return ("no workspace is an empty list, and nothing is asked", async () =>
        {
            var ridge = new Pretend { HasWorkspace = false };
            var all = new RidgeAssistants(ridge);
            await Look(all, ridge);
            Same((null, 0, false, 0), (all.Unavailable, all.All.Count, all.CanStop, ridge.Asked.Count));
        });
        yield return ("a program that is missing is said", async () =>
        {
            var ridge = new Pretend { Path = null };
            var all = new RidgeAssistants(ridge);
            await Look(all, ridge);
            True(all.Unavailable!.Contains("not set up"), all.Unavailable);
            Same(all.Unavailable, await all.Stop());
            Same((null, 0), (all.Program, ridge.Asked.Count));
        });
        yield return ("an earlier setup is named, and can still be stopped", async () =>
        {
            var ridge = new Pretend { Reply = said => Task.FromResult(said == "stop" ? new Answer(0, "") : new Answer(3, "older")) };
            var all = new RidgeAssistants(ridge);
            await Look(all, ridge);
            True(all.Unavailable!.StartsWith("Set up by an earlier Ridge") && all.CanStop, "named and stoppable");
            Same(null, await all.Stop());
        });
        yield return ("an answer that does not fit shows no list", async () =>
        {
            foreach (var odd in (string[])["", "[]", "{}", "null", Page.Replace("\"version\":1", "\"version\":2"), Page.Replace("connected", "dancing"), Page.Replace("1000", "\"many\"")])
            {
                var ridge = new Pretend { Reply = said => Task.FromResult(said == "page" ? new Answer(0, odd) : Usual(said)) };
                var all = new RidgeAssistants(ridge);
                await Look(all, ridge);
                True(all.Unavailable is not null && all.All.Count == 0 && all.CanStop, odd);
            }
            foreach (var bad in (Func<Task<Answer>>[])[() => Task.FromResult(new Answer(3, "unavailable")), () => Task.FromResult(new Answer(1, "")), () => throw new IOException("/a/path")])
            {
                var ridge = new Pretend { Reply = _ => bad() };
                var all = new RidgeAssistants(ridge);
                await Look(all, ridge);
                True(all.Unavailable is { } why && !why.Contains('/') && all.CanStop, "no path, and it can be stopped");
            }
        });
        yield return ("each change is one fixed command", async () =>
        {
            var ridge = new Pretend();
            var all = new RidgeAssistants(ridge);
            (Func<Task<string?>> Do, string Said)[] each =
            [
                (all.Stop, "stop"), (() => all.SwitchOff("a"), "off a"), (() => all.Disconnect("a", "p"), "disconnect a p"),
                (() => all.MakeReadOnly("a", "p"), "read-only a p on"), (() => all.Deny("a", "p", "mail"), "deny a p mail"),
                (() => all.ToolOff("a", "p", "draft.create"), "tool a p draft.create off"), (() => all.Lower("a", "p", "calls", 5), "limit a p calls 5"),
            ];
            foreach (var (run, said) in each)
            {
                ridge.Asked.Clear();
                Same(null, await run());
                Same(said + ", page, page history", string.Join(", ", ridge.Asked));
            }
        });
        yield return ("a refusal says that nothing was changed", async () =>
        {
            foreach (var word in (string[])["unavailable", "not_found", "older", "invalid", "something new"])
            {
                var ridge = new Pretend { Reply = said => Task.FromResult(said.StartsWith("page") ? Usual(said) : new Answer(3, word)) };
                var why = await new RidgeAssistants(ridge).SwitchOff("claude-code");
                True(why!.Contains("othing was changed"), why);
                True(!why.Contains("something new"), "only fixed sentences");
            }
        });
        yield return ("a lost answer is settled by reading again, or thrown", async () =>
        {
            var ridge = new Pretend { Reply = said => said.StartsWith("page") ? Task.FromResult(Usual(said)) : throw new IOException() };
            var all = new RidgeAssistants(ridge);
            // The list shows codex as read-only and claude-code as not.
            Same(null, await all.MakeReadOnly("codex", "company"));
            True((await all.MakeReadOnly("claude-code", "personal"))!.Contains("Nothing was changed"), "read again");
            True(await all.SwitchOff("nobody") is not null, "an assistant that is not there is not off");
            ridge.Reply = _ => throw new IOException();
            var thrown = false;
            try { await all.Stop(); } catch (InvalidOperationException) { thrown = true; }
            True(thrown, "nobody can say, so nothing is said");
        });
        yield return ("it is read only while it is watched", async () =>
        {
            var ridge = new Pretend();
            var steps = new SemaphoreSlim(0);
            var all = new RidgeAssistants(ridge, () => steps.WaitAsync());
            Same(0, ridge.Asked.Count);
            all.Watched = true;
            all.Watched = true;
            await Until(() => ridge.Asked.Count == 2, "one look");
            steps.Release();
            await Until(() => ridge.Asked.Count == 4, "the next look comes after the pause");
            all.Watched = false;
            steps.Release();
            await Task.Delay(100);
            Same(4, ridge.Asked.Count);
        });
        yield return ("nothing is announced when nothing changed", async () =>
        {
            var ridge = new Pretend();
            var all = new RidgeAssistants(ridge);
            var told = 0;
            all.Changed += () => told++;
            await all.Stop();
            await all.Stop();
            Same(1, told);
        });
        yield return ("a slow look does not replace a newer one", async () =>
        {
            var slow = new TaskCompletionSource<Answer>();
            var first = true;
            var ridge = new Pretend();
            ridge.Reply = said =>
            {
                if (said != "page" || !first) return Task.FromResult(said == "page" ? new Answer(0, Page.Replace("\"off\":false", "\"off\":true")) : Usual(said));
                first = false;
                return slow.Task;
            };
            var all = new RidgeAssistants(ridge, () => Task.Delay(Timeout.Infinite));
            all.Watched = true;
            var stop = all.Stop();
            slow.SetResult(new Answer(0, Page));
            Same(null, await stop);
            True(all.Off, "the look after the change counts");
        });
        yield return ("an assistant that has just closed counts as disconnected", async () =>
        {
            var ridge = new Pretend { Reply = said => Task.FromResult(said.StartsWith("disconnect") ? new Answer(3, "not_found") : Usual(said)) };
            var all = new RidgeAssistants(ridge);
            Same(null, await all.Disconnect("codex", "company"));
            True((await all.Disconnect("claude-code", "personal")) is not null, "one that is still connected does not");
            True((await all.Disconnect("nobody", "personal"))!.Contains("no longer in the list"), "nor one that is not there");
        });
        yield return ("a limit that was not changed is not called done", async () =>
        {
            // The program refuses to raise 1000 without a terminal. 1000 is below 2000, but that is not what was asked.
            var ridge = new Pretend { Reply = said => Task.FromResult(said.StartsWith("limit") ? new Answer(1, "") : Usual(said)) };
            var all = new RidgeAssistants(ridge);
            True((await all.Lower("claude-code", "personal", "calls", 2000))!.Contains("othing was changed"), "refused");
            Same(null, await all.Lower("claude-code", "personal", "calls", 1000));
        });
        yield return ("the real program answers, narrows and stops", async () =>
        {
            // Built by the job that runs this. Without it the case would prove nothing, so it fails.
            var built = Environment.GetEnvironmentVariable("RIDGE_BINARY") ?? throw new InvalidOperationException("RIDGE_BINARY is not set");
            var home = Directory.CreateTempSubdirectory("ridge-assistants-test-").FullName;
            try
            {
                var ridge = new OwnerProgram(home);
                var all = new RidgeAssistants(ridge);
                await Look(all, ridge);
                True(all.Unavailable!.Contains("not set up") && all.Program is null, "nothing is set up");
                Directory.CreateDirectory(System.IO.Path.Combine(home, "bin"));
                File.Copy(built, System.IO.Path.Combine(home, "bin", OperatingSystem.IsWindows() ? "ridge.exe" : "ridge"));
                await Look(all, ridge);
                Same((null, 0), (all.Unavailable, all.All.Count));
                Same(0, (await ridge.Ask("enroll", "claude-code", "personal")).Code);
                await Look(all, ridge);
                var row = all.All.Single();
                Same(("claude-code", "personal", AssistantState.Idle, false), (row.Name, row.Profile, row.State, row.ReadOnly));
                var tool = row.Tools.First(t => t.Usable);
                Same(null, await all.ToolOff(row.Name, row.Profile, tool.Id));
                True(all.All.Single().Tools.Single(t => t.Id == tool.Id) is { On: false, Usable: false }, "the tool is off");
                var limit = row.Limits.Single(l => l.Id == "calls");
                Same(null, await all.Lower(row.Name, row.Profile, "calls", limit.Most - 1));
                Same(limit.Most - 1, all.All.Single().Limits.Single(l => l.Id == "calls").Most);
                // The program wants a typed answer for more. This process has no terminal to give one.
                True(await all.Lower(row.Name, row.Profile, "calls", limit.Most) is not null, "more is refused");
                Same(limit.Most - 1, all.All.Single().Limits.Single(l => l.Id == "calls").Most);
                Same(null, await all.Deny(row.Name, row.Profile, "tasks"));
                Same(null, await all.MakeReadOnly(row.Name, row.Profile));
                True(all.All.Single() is { ReadOnly: true } now && !now.Permissions.Single(p => p.Id == "tasks").Allowed, "both are taken away");
                Same(null, await all.Disconnect(row.Name, row.Profile));
                True((await all.SwitchOff("nobody"))!.Contains("othing was changed"), "an unknown name is refused");
                Same(null, await all.Stop());
                True(all.Off && all.All.Single().State == AssistantState.Off, "everything is off");
                True(all.History.Count > 0 && all.History[0].Time >= all.History[^1].Time, "newest first");
            }
            finally { Directory.Delete(home, recursive: true); }
        });
    }
}
