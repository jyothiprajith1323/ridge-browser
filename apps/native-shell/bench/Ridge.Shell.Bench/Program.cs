// Opens the application's own window with a chosen number of synthetic tabs, for scripts/bench.ps1 to
// measure from outside. The application itself has no command-line options, so this is a separate
// program. It uses the same startup checks as the application, and there is no way past them.
//
//   Ridge.Shell.Bench <fixture folder> --tabs N --load N
//                     [--churn N --block N --delay N --hold N --period N --rest N] [--sleep N | --unload N] [--watch]
//
// With --sleep, every loaded tab but the first is put to sleep that many seconds after the last page.
// With --unload, their pages are taken out of memory instead, through the same rules as in the application.
// With --watch, what the program itself did while it started is recorded too: see Watch.cs. It is off by
// default, because it adds a little work of its own.
// The folder holds tab1, tab2 and so on, each with index.html and style.css. Times are in seconds.
// Output is lines of "ridge-bench name=milliseconds since the process started": fixed names and
// integers only, never a path. The window stays open until it is asked to close.
using System.Diagnostics;
using System.IO;
using System.Windows;
using Ridge.Shell.Policy;

namespace Ridge.Shell.Bench;

internal static class BenchProgram
{
    private const int BadArguments = 2;
    private const int Incomplete = 20;

    private static readonly DateTime Started = Process.GetCurrentProcess().StartTime;

    [STAThread]
    private static int Main(string[] args)
    {
        // Before the startup checks, so that a mistake leaves no session folder behind.
        if (Scenario.Parse(args) is not { } scenario)
        {
            Mark("badarguments");
            return BadArguments;
        }
        var code = Program.Start(out var session, out var runtime);
        if (code != Program.Ok)
        {
            Mark("refused");
            return code;
        }
        var tabs = Enumerable.Range(1, scenario.Tabs).Select(n => new FixtureTab(
            $"Tab {n}", $"https://tab{n}.ridge.invalid/index.html", [$"https://tab{n}.ridge.invalid/style.css"]) { Restorable = true }).ToList();
        var watch = scenario.Watch ? new Watch() : null;
        watch?.Take(Watch.Start);
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var window = new ShellWindow(new ShellSetup(session!, runtime!, tabs, scenario.Fixtures));
        watch?.Take(Watch.Built);
        if (watch is not null) window.ContentRendered += (_, _) => watch.Take(Watch.Rendered);
        var run = new Run(window, scenario, watch);
        window.Ready += async () => await run.Go();
        app.Run(window);
        return window.ExitCode != Program.Ok ? window.ExitCode : run.Failed ? Incomplete : Program.Ok;
    }

    /// <summary>Milliseconds since the process started.</summary>
    public static long Age => (long)(DateTime.Now - Started).TotalMilliseconds;

    public static void Mark(string name) => Write(name, Age);

    public static void Write(string name, long value)
    {
        Console.Out.WriteLine($"ridge-bench {name}={value}");
        Console.Out.Flush();
    }
}

/// <summary>What to open. Tabs beyond <paramref name="Load"/> stay unstarted until a churn cycle uses them.</summary>
internal sealed record Scenario(
    string Fixtures, int Tabs, int Load, int Churn, int Block, TimeSpan Delay, TimeSpan Hold, TimeSpan Period, TimeSpan Rest, int Sleep, int Unload, bool Watch)
{
    private const int MostTabs = 100;

    /// <returns>Null when anything is unknown, missing or out of range.</returns>
    public static Scenario? Parse(string[] args)
    {
        var watch = args.Contains("--watch");
        args = [.. args.Where(a => a != "--watch")];
        if (args.Length % 2 == 0 || !Directory.Exists(args[0])) return null;
        var values = new Dictionary<string, int>
        {
            ["--tabs"] = 0, ["--load"] = 0, ["--churn"] = 0, ["--block"] = 1,
            ["--delay"] = 0, ["--hold"] = 0, ["--period"] = 0, ["--rest"] = 0, ["--sleep"] = 0, ["--unload"] = 0,
        };
        for (var i = 1; i < args.Length; i += 2)
        {
            if (!values.ContainsKey(args[i]) || !int.TryParse(args[i + 1], out var value) || value is < 0 or > 3600) return null;
            values[args[i]] = value;
        }
        var (tabs, load, churn, block) = (values["--tabs"], values["--load"], values["--churn"], values["--block"]);
        if (tabs is < 1 or > MostTabs || load < 1 || load + churn > tabs || block < 1) return null;
        var folder = Path.GetFullPath(args[0]);
        for (var n = 1; n <= tabs; n++)
            if (!File.Exists(Path.Combine(folder, $"tab{n}", "index.html"))) return null;
        return new Scenario(folder, tabs, load, churn, block, TimeSpan.FromSeconds(values["--delay"]),
            TimeSpan.FromSeconds(values["--hold"]), TimeSpan.FromSeconds(values["--period"]), TimeSpan.FromSeconds(values["--rest"]), values["--sleep"], values["--unload"], watch);
    }
}

internal sealed class Run(ShellWindow window, Scenario scenario, Watch? watch)
{
    private static readonly TimeSpan LoadDeadline = TimeSpan.FromSeconds(120);

    public bool Failed { get; private set; }

    /// <summary>Called when the first tab has started. After the last line nothing here runs, so an idle
    /// measurement sees the application only.</summary>
    public async Task Go()
    {
        try
        {
            BenchProgram.Mark("ready");
            watch?.Take(Watch.Ready);
            var following = watch?.Follow() ?? Task.CompletedTask;
            // All at once, as Edge opens the pages it is given. A started tab that is not selected stays hidden.
            for (var tab = 1; tab < scenario.Load; tab++) _ = window.StartTab(tab);
            if (!await Until(() => Enumerable.Range(0, scenario.Load).All(window.Passes))) { Fail(); return; }
            BenchProgram.Mark("allloaded");
            watch?.Take(Watch.Shown);
            await following;
            watch?.Print();
            if (scenario.Churn > 0 && !await Churn()) { Fail(); return; }
            if (scenario.Sleep > 0 && !await Sleep()) { Fail(); return; }
            if (scenario.Unload > 0 && !await Unload()) { Fail(); return; }
            BenchProgram.Mark("done");
        }
        catch (Exception)
        {
            // Not described: a message or a stack trace could contain a path.
            Fail();
        }
    }

    /// <summary>
    /// Open a tab, hold it, close it, again and again, as a person would.
    /// </summary>
    private async Task<bool> Churn()
    {
        await Task.Delay(scenario.Delay);
        for (var cycle = 1; cycle <= scenario.Churn; cycle++)
        {
            var clock = Stopwatch.StartNew();
            // A tab starts once, so every cycle uses a new one.
            var tab = scenario.Load + cycle - 1;
            window.Select(tab);
            if (!await Until(() => window.Passes(tab))) return false;
            await Task.Delay(scenario.Hold);
            window.Select(0); // or closing it would open its neighbour, which has not been loaded
            window.CloseTab(tab);
            var left = scenario.Period - clock.Elapsed;
            if (left > TimeSpan.Zero) await Task.Delay(left);
            if (cycle % scenario.Block != 0) continue;
            BenchProgram.Mark($"cycle{cycle}");
            await Task.Delay(scenario.Rest); // quiet while the script takes its sample
        }
        return true;
    }

    /// <summary>The application waits 15 minutes; this asks at once, through the same code.</summary>
    private async Task<bool> Sleep()
    {
        await Task.Delay(TimeSpan.FromSeconds(scenario.Sleep));
        for (var tab = 1; tab < scenario.Load; tab++)
            if (!await window.Sleep(tab)) return false;
        BenchProgram.Mark("asleep");
        return true;
    }

    private async Task<bool> Unload()
    {
        await Task.Delay(TimeSpan.FromSeconds(scenario.Unload));
        for (var tab = 1; tab < scenario.Load; tab++)
            if (window.Unload(tab) is not null) return false;
        BenchProgram.Mark("unloaded");
        return true;
    }

    private void Fail()
    {
        Failed = true;
        BenchProgram.Mark("failed");
    }

    private static async Task<bool> Until(Func<bool> what)
    {
        var clock = Stopwatch.StartNew();
        while (!what())
        {
            if (clock.Elapsed > LoadDeadline) return false;
            await Task.Delay(20);
        }
        return true;
    }
}
