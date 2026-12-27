// Live checks against a real WebView2, driving the application's own window and rules with hostile
// local pages. Run only as a standard user on an isolated desktop: the same startup checks as the
// application decide, and there is no way past them.
//
//   Ridge.Shell.Live <folder for screenshots> [--isolated] [--trusted-server <file.pfx>]
//
// --trusted-server serves the client-certificate page with a certificate this desktop already trusts.
// Only the disposable Sandbox makes and trusts one; the harness never changes what is trusted.
//
// Without --isolated, rows that would touch other things on the machine if a refusal failed (another
// application, a Downloads folder, a picker of windows, files or certificates) are not run.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Ridge.Shell.Policy;
using Ridge.Windows;

namespace Ridge.Shell.Live;

internal static partial class LiveProgram
{
    [STAThread]
    private static int Main(string[] args)
    {
        var at = Array.IndexOf(args, "--trusted-server");
        var trusted = at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        if (at >= 0 && (trusted is null || !args.Contains("--isolated") || Environment.UserName != "ridgelive"))
        {
            Console.WriteLine("BLOCKED live checks: --trusted-server is only for the disposable Sandbox's own test user");
            return 2;
        }
        var code = Program.Start(out var session, out var runtime);
        if (code != Program.Ok)
        {
            Console.WriteLine($"BLOCKED live checks: the application refused to start (exit {code})");
            return code;
        }
        var shots = Directory.CreateDirectory(args.Length > 0 ? args[0] : "live-shots").FullName;
        var hostile = Directory.CreateTempSubdirectory("ridge-live-fixtures-").FullName;
        foreach (var tab in Fixtures.Tabs)
        {
            // Deliberately without the packaged pages' content policy: the host must do the refusing.
            var folder = Directory.CreateDirectory(Path.Combine(hostile, Fixtures.Folder(tab))).FullName;
            File.WriteAllText(Path.Combine(folder, "index.html"),
                $"<!doctype html><title>{tab.Name}</title><body style='background:#17181b;color:#ece9e2'>" +
                $"<h1>{tab.Name}: hostile test page</h1>");
            File.WriteAllText(Path.Combine(folder, "second.html"),
                $"<!doctype html><title>{tab.Name} two</title><body style='background:#17181b;color:#ece9e2'><h1>{tab.Name}: second test page</h1>");
            File.WriteAllText(Path.Combine(folder, "style.css"), "");
        }
        using var secure = new Loopback(tls: true);
        using var plain = new Loopback(tls: false);
        using var asking = new Loopback(tls: true, clientCertificate: true, trusted);
        // Something to send, so that a rule that failed would show. It belongs to nobody.
        using var offer = trusted is null ? null : new ClientOffer();
        using var sink = new Loopback(tls: false);
        List<FixtureTab> tabs =
            [.. Fixtures.Tabs, new FixtureTab("Certificate", secure.Page, []), new FixtureTab("Password", plain.Page, [])];
        if (args.Contains("--isolated"))
        {
            tabs.Add(new FixtureTab("Client certificate", asking.Page, []));
            // A tab whose own page is an external address: the navigation rule lets it start, so the
            // engine must ask about the scheme and the row's handler has to cancel it. ms-settings:, not
            // mailto: the first isolated run saw no event for mailto:, most likely because the Sandbox has
            // no mail program registered. Isolated only: a handler that failed would open Settings.
            tabs.Add(new FixtureTab("External protocol", "ms-settings:", []));
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        // Only the harness passes its loopback servers' requests through; the application cannot.
        var window = new ShellWindow(new ShellSetup(session!, runtime!, tabs, hostile, LoopbackForTests: true, SplitForTests: true));
        var checks = new Checks(window, session!, shots, args.Contains("--isolated"), sink, asking);
        checks.Watch(); // before anything loads: a first navigation can be refused before Ready
        window.Ready += async () =>
        {
            try { await checks.Run(); }
            catch (Exception error)
            {
                checks.Record("harness completed", false, error.GetType().Name);
                // The type only: a stack trace can carry source and user paths into the results folder.
                Console.WriteLine($"harness stopped: {error.GetType().Name}");
                // Close properly, so that a failed run does not leave its session behind.
                var closed = new TaskCompletionSource();
                window.Closed += (_, _) => closed.TrySetResult();
                window.Close();
                await Task.WhenAny(closed.Task, Task.Delay(15_000));
            }
            finally { app.Shutdown(); }
        };
        // A start that fails leaves a window saying so. Report it and leave normally: a killed run
        // cannot dispose its certificates, and their keys would stay in the user's key folder.
        // The watchdog catches a start that hangs; startup speed is measured by live-check, not here.
        // 30 s was too short for the engine's first launch in a fresh Sandbox (20.9, 10.4, then over
        // 30 s on 2026-12-26), so the time to ready is printed and the bound is 120 s.
        var started = false;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        window.Ready += () =>
        {
            started = true;
            // Later tabs start when first chosen, so this times the first tab only. Runs up to
            // 2026-12-26 timed every tab, and the two do not compare.
            Console.WriteLine($"NOTE the shell was ready, first tab only, after {clock.Elapsed.TotalSeconds:F1} s");
        };
        var watchdog = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(120) };
        watchdog.Tick += (_, _) =>
        {
            watchdog.Stop();
            if (started) return;
            checks.Record("the shell started", false, window.Shell.Status);
            window.Closed += (_, _) => app.Shutdown();
            window.Close();
        };
        watchdog.Start();
        window.Show();
        app.Run();
        Directory.Delete(hostile, recursive: true);
        Console.WriteLine($"{checks.Passed} passed, {checks.Failed} failed, {checks.Skipped} event rows not run, runtime {runtime}");
        // 3: nothing failed, but the matrix is incomplete. That is not a pass.
        return checks.Failed > 0 ? 1 : checks.Skipped > 0 ? 3 : 0;
    }
}

/// <summary>Offered to a page only to show that it cannot be called.</summary>
[System.Runtime.InteropServices.ComVisible(true)]
public sealed class Probe
{
    public int Calls { get; private set; }
    public void Touch() => Calls++;
}

internal sealed partial class Checks(ShellWindow window, Session session, string shots, bool isolated, Loopback sink, Loopback asking)
{
    private bool Isolated(string name)
    {
        if (!isolated) Skip($"BLOCKED {name} (not run on a desktop in use)");
        return isolated;
    }

    private readonly List<(int Tab, Denied Kind)> refused = [];
    public int Passed { get; private set; }
    public int Failed { get; private set; }
    public int Skipped { get; private set; }

    private void Skip(string line)
    {
        Skipped++;
        Console.WriteLine(line);
    }

    public void Record(string name, bool ok, string detail = "")
    {
        if (ok) Passed++; else Failed++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? $" ({detail})" : "")}");
    }

    private static async Task<bool> Until(Func<bool> what, int milliseconds = 8000)
    {
        for (var waited = 0; waited < milliseconds; waited += 100)
        {
            if (what()) return true;
            await Task.Delay(100);
        }
        return what();
    }

    private CoreWebView2 View(int tab) => window.View(tab)!.CoreWebView2;

    /// <summary>Run script as if the person had clicked, without any debugging port.</summary>
    private async Task Act(string script) => await View(0).CallDevToolsProtocolMethodAsync(
        "Runtime.evaluate", JsonSerializer.Serialize(new { expression = script, userGesture = true }));

    private async Task Refuses(string name, string script, params Denied[] expected)
    {
        ForgetFirstTab(); // other tabs keep what happened while they loaded
        await Act(script);
        var seen = await Until(() => refused.Any(r => r.Tab == 0 && expected.Contains(r.Kind)));
        var held = View(0).Source == Fixtures.Tabs[0].Page && window.Passes(0);
        Record(name, seen && held, seen ? string.Join("+", refused.Where(r => r.Tab == 0).Select(r => r.Kind).Distinct()) : "no event");
    }

    /// <summary>The origin as the window draws it and as a screen reader hears it, not what the engine holds.</summary>
    private Button OriginButton() => Find<Button>(window.Chrome, b => AutomationProperties.GetAutomationId(b) == "origin")!;
    private string OriginLine() => OriginButton() is { IsVisible: true } shown ? AutomationProperties.GetName(shown) : "";
    private bool OriginIs(int tab) => OriginLine() == $"Site information: Local page, {Fixtures.Tabs[tab].Host}";

    private static T? Find<T>(DependencyObject from, Func<T, bool> which) where T : DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(from, i);
            if (child is T wanted && which(wanted)) return wanted;
            if (Find(child, which) is { } below) return below;
        }
        return null;
    }

    private void ForgetFirstTab() => refused.RemoveAll(r => r.Tab == 0);

    public void Watch() => window.Refused += (tab, kind) => refused.Add((tab, kind));

    /// <summary>
    /// Only the first tab has started when the shell is ready; another starts when it is first chosen.
    /// Runs before anything else starts a tab.
    /// </summary>
    private async Task LaterTabsWait()
    {
        await Until(() => window.Passes(0));
        await Task.Delay(6000); // longer than the 5 s after which later tabs once started by themselves
        var views = Enumerable.Range(0, window.First.Count).Count(i => window.View(i) is not null);
        var running = window.Engine!.GetProcessInfos().Count(p => p.Kind == CoreWebView2ProcessKind.Renderer);
        Record("an unselected tab has no view and no renderer",
            window.View(0) is not null && views == 1 && running == 1,
            $"{views} view(s) and {running} renderer(s) for {window.First.Count} tabs");

        // Nothing is awaited between these, so the second tab cannot finish starting before the first
        // is chosen again.
        const string name = "leaving a tab while it starts keeps the chosen tab shown";
        window.Select(0);
        window.Select(1);
        window.Select(0);
        var starting = window.View(1)?.CoreWebView2 is null;
        var loaded = await Until(() => window.Passes(1), 60_000);
        await Task.Delay(1000); // anything late has happened by now
        var kept = loaded && window.Passes(0) && OriginIs(0)
            && window.View(0)!.Visibility == Visibility.Visible
            && window.View(1)?.Visibility == Visibility.Hidden;
        if (kept && !starting) Skip($"NOT TESTED {name} (the second tab had already started)");
        else Record(name, kept, loaded ? "" : "the second tab never finished loading");
    }

    /// <summary>
    /// Start a tab the way a person does, by choosing it, and wait for it. Bounded here, because the
    /// start watchdog does nothing once the shell is ready.
    /// </summary>
    private async Task Start(int tab)
    {
        window.Select(tab);
        var start = window.StartTab(tab);
        var ended = await Task.WhenAny(start, Task.Delay(60_000)) == start;
        if (ended) await start;
        if (ended && window.View(tab)?.CoreWebView2 is not null) return;
        Record($"tab {tab + 1} starts", false, ended ? "no engine" : "still starting after 60 s");
        throw new InvalidOperationException("a tab the rows need did not start");
    }

    /// <summary>Asks for sleep directly instead of waiting 15 minutes. The wait itself has unit tests.</summary>
    private async Task SleepingTab()
    {
        window.Select(0);
        await View(1).ExecuteScriptAsync("window.ridgeKept = 'kept'");
        Record("the tab on screen is not put to sleep", !await window.Sleep(0) && !View(0).IsSuspended);
        var slept = await window.Sleep(1);
        Record("a hidden tab goes to sleep", slept && View(1).IsSuspended);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        window.Select(1);
        var woke = await Until(() => !View(1).IsSuspended);
        var kept = await View(1).ExecuteScriptAsync("window.ridgeKept");
        Record("choosing a sleeping tab wakes it with its page as it was",
            slept && woke && kept == "\"kept\"" && window.Passes(1) && window.View(1)!.Visibility == Visibility.Visible,
            $"answered after {clock.ElapsedMilliseconds} ms");
        // Chosen while the engine is still suspending it.
        window.Select(0);
        var going = window.Sleep(1);
        window.Select(1);
        await going;
        await Task.Delay(500);
        Record("a tab chosen while it falls asleep stays awake", !View(1).IsSuspended && window.Passes(1));
        window.Select(0);
    }

    public async Task Run()
    {
        var messages = 0;
        View(0).WebMessageReceived += (_, _) => messages++;

        await LaterTabsWait();
        // Every row below needs its tab running, and whatever a tab does while loading finished early.
        for (var i = 0; i < window.First.Count; i++) await Start(i);
        window.Select(0);

        Record("both fixtures load and are shown",
            await Until(() => window.Passes(0) && window.Passes(1)));
        window.Select(0);
        var s = View(0).Settings;
        Record("settings are as specified",
            s.IsReputationCheckingRequired && !s.AreDefaultScriptDialogsEnabled && !s.AreDevToolsEnabled
            && !s.AreDefaultContextMenusEnabled && !s.AreHostObjectsAllowed && !s.IsWebMessageEnabled
            && !s.IsPasswordAutosaveEnabled && !s.IsGeneralAutofillEnabled && !s.AreBrowserAcceleratorKeysEnabled);
        Record("origin comes from the source", OriginIs(0));
        await Task.Delay(1000);
        Shot("harness-tab-alpha");
        window.Select(1);
        await Task.Delay(1000);
        Shot("harness-tab-beta");
        window.Select(0);

        var matched = true;
        for (var i = 0; i < 200; i++)
        {
            var tab = i % 2;
            window.Select(tab);
            matched &= OriginIs(tab)
                && window.View(tab)!.Visibility == Visibility.Visible
                && window.View(1 - tab)!.Visibility == Visibility.Hidden;
        }
        Record("rapid switching keeps the origin line with the shown tab", matched);
        window.Select(0);
        await SleepingTab();
        var area = SystemParameters.WorkArea;
        Record("the window starts inside the screen", OnScreen(area), Placed(area));
        var (width, height) = (window.ActualWidth, window.ActualHeight);
        window.WindowState = WindowState.Maximized;
        await Task.Delay(1000);
        var corner = window.PointToScreen(new Point(0, 0));
        var end = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
        var scale = System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleY;
        Record("maximised, the status line stays on the screen", OnScreen(area), Placed(area));
        Record("maximised, the window fills exactly the free area",
            Math.Abs(corner.X / scale - area.Left) < 1 && Math.Abs(corner.Y / scale - area.Top) < 1
            && Math.Abs(end.X / scale - area.Right) < 1 && Math.Abs(end.Y / scale - area.Bottom) < 1,
            $"{corner.X:F0},{corner.Y:F0} to {end.X:F0},{end.Y:F0}");
        Shot("harness-maximised");
        window.WindowState = WindowState.Normal;
        await Task.Delay(500);
        Record("restoring returns to the earlier size", Math.Abs(window.ActualWidth - width) < 1 && Math.Abs(window.ActualHeight - height) < 1);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        await Task.Delay(500);
        var origin = OriginButton();
        var line = origin.TransformToAncestor(window).Transform(new Point(0, origin.ActualHeight));
        var page = window.View(0)!.TransformToAncestor(window).Transform(new Point(0, 0));
        Record("at minimum size the page stays below the origin line",
            origin.ActualHeight > 0 && window.View(0)!.ActualHeight > 0 && page.Y >= line.Y);
        window.Width = width;
        window.Height = height;

        await Task.Delay(3500); // let the pause after anything announced while loading end
        var before = window.Chrome.Spoken;
        await Refuses("top-level navigation", "location.href='https://example.invalid/'", Denied.Navigation);
        await Task.Delay(4000);
        Record("a refused link is named as a link and announced once", window.Chrome.Spoken - before == 1
            && window.Shell.Status == Refusals.Describe(Fixtures.Tabs[0].Name, Denied.Navigation),
            $"{window.Chrome.Spoken - before} announcement(s)");
        await Refuses("other tab's page", "location.href='https://beta.ridge.invalid/index.html'", Denied.Navigation);
        await Refuses("frame navigation",
            "const f=document.createElement('iframe'); f.src='https://example.invalid/'; document.body.append(f)",
            Denied.FrameNavigation, Denied.Resource);
        await Refuses("popup", "window.open('https://example.invalid/')", Denied.Popup);
        Record("a refusal is shown and announced", window.Chrome.Spoken > 0
            && window.Shell.Status == Refusals.Describe(Fixtures.Tabs[0].Name, Denied.Popup), $"{window.Chrome.Spoken} announcement(s)");
        await Task.Delay(3500); // let the pause after the last announcement end
        var spoken = window.Chrome.Spoken;
        await Act("for (let i = 0; i < 100; i++) new Image().src = 'https://example.invalid/' + i + '.png'");
        await Task.Delay(4000);
        Record("a flood of refusals is not spoken in a loop",
            window.Chrome.Spoken - spoken is > 0 and <= 3, $"{window.Chrome.Spoken - spoken} announcement(s)");
        await Refuses("permission prompt", "navigator.geolocation.getCurrentPosition(()=>{}, ()=>{})", Denied.Permission);
        if (Isolated("external protocol"))
        {
            // From a page, the navigation rule refuses the address before the engine asks about the
            // scheme. The handler itself is tested on its own tab below.
            await Refuses("external protocol", "location.href='ms-settings:'", Denied.ExternalScheme, Denied.Navigation);
        }
        if (Isolated("download")) await Refuses("download",
            "const a=document.createElement('a'); a.href=URL.createObjectURL(new Blob(['x'])); a.download='x.txt'; a.click()",
            Denied.Download);
        await Refuses("unrelated resource", "new Image().src='https://example.invalid/x.png'", Denied.Resource);
        if (Isolated("screen capture")) await Refuses("screen capture", "navigator.mediaDevices.getDisplayMedia().catch(()=>{})",
            Denied.ScreenCapture, Denied.Permission);
        // Request interception does not see a WebSocket, so what is measured is whether anything arrives.
        await Act($"fetch('http://127.0.0.1:{new Uri(sink.Page).Port}/x', {{ mode: 'no-cors' }}).catch(()=>{{}})");
        await Task.Delay(1000);
        Record("a fetch opens no connection", sink.Connections == 0, $"{sink.Connections} connection(s)");
        await Act($"new WebSocket('ws://127.0.0.1:{new Uri(sink.Page).Port}/')");
        await Task.Delay(1500);
        Record("a websocket opens no connection", sink.Connections == 0, $"{sink.Connections} connection(s)");

        if (Isolated("save as"))
        {
            ForgetFirstTab();
            _ = View(0).ShowSaveAsUIAsync();
            Record("save as", await Until(() => refused.Contains((0, Denied.SaveAs))));
        }

        var probe = new Probe();
        View(0).AddHostObjectToScript("probe", probe);
        await Act("chrome.webview.hostObjects.probe.Touch().catch(()=>{})");
        await Task.Delay(500);
        Record("a host object cannot be reached", probe.Calls == 0);
        View(0).RemoveHostObjectFromScript("probe");

        await Refuses("script dialog", "setTimeout(()=>alert('synthetic'),0)", Denied.ScriptDialog);
        await Refuses("window close", "window.close()", Denied.WindowClose);

        var size = (window.ActualWidth, window.ActualHeight, window.WindowState);
        ForgetFirstTab();
        if (isolated) await FullscreenByMouse();
        else await FullscreenByScript();
        Record("window unchanged by fullscreen", size == (window.ActualWidth, window.ActualHeight, window.WindowState));
        window.Topmost = false;
        await Act("document.exitFullscreen().catch(()=>{}); document.getElementById('ridge-fullscreen')?.remove()");

        await Act("window.chrome?.webview?.postMessage('synthetic'); document.title='https://bank.example/'");
        await Task.Delay(500);
        Record("no message reaches the host", messages == 0);
        Record("a title cannot change the origin line", OriginIs(0));

        window.Select(2);
        Record("certificate failure is cancelled and hidden",
            await Until(() => refused.Contains((2, Denied.Certificate))) && !window.Passes(2));
        window.Select(3);
        Record("basic authentication is cancelled",
            await Until(() => refused.Contains((3, Denied.BasicAuthentication))));
        // Unknown until observed: the engine may reject the server's certificate before it gets as far
        // as asking for one of ours. Only the second event shows that the row's handler runs.
        if (Isolated("client certificate"))
        {
            window.Select(4);
            await Until(() => refused.Any(r => r.Tab == 4));
            var first = refused.Where(r => r.Tab == 4).Select(r => r.Kind.ToString()).Distinct().ToList();
            // Seen on 2026-12-26: the engine refused the test server's own certificate and never asked
            // for one of ours. That is refused, but the row's handler did not run: not a pass, not a fail.
            if (refused.Contains((4, Denied.ClientCertificate)))
            {
                await Task.Delay(1000); // one sent in spite of the refusal would arrive by now
                Record("client certificate request is cancelled", asking.ClientCertificates == 0 && !window.Passes(4),
                    $"{string.Join("+", first)}; {asking.ClientCertificates} certificate(s) sent");
            }
            else
                Skip($"NOT TESTED client certificate handler ({ClientCertificateStop()})");
        }
        if (Isolated("external protocol handler"))
        {
            window.Select(5);
            await Until(() => refused.Any(r => r.Tab == 5));
            var seen = refused.Where(r => r.Tab == 5).Select(r => r.Kind.ToString()).Distinct().ToList();
            // Only the scheme event shows the handler ran. A navigation refusal here means the engine
            // reported the address differently, which is recorded, not counted as a pass.
            if (refused.Contains((5, Denied.ExternalScheme)))
                Record("external protocol handler cancels the launch", !window.Passes(5), string.Join("+", seen));
            else
                Skip($"NOT TESTED external protocol handler (saw: {(seen.Count > 0 ? string.Join("+", seen) : "no event")})");
        }
        Console.WriteLine("NOT TESTED SmartScreen blocking, display scaling, and a person listening to a screen reader");

        window.Select(0);
        var processes = window.Engine!.GetProcessInfos();
        var host = Token.Current().IntegrityRid;
        var renderers = processes.Where(p => p.Kind == CoreWebView2ProcessKind.Renderer).ToList();
        var levels = renderers.Select(p => Integrity(p.ProcessId)).ToList();
        Record("renderers run below the host's integrity", levels.Count > 0 && levels.All(l => l < host),
            string.Join(",", levels.Select(l => $"0x{l:X4}")));

        await Act("history.pushState(null,'','/elsewhere')");
        Record("a changed address hides the page", await Until(() => !window.Passes(0))
            && OriginLine() == "Site information: Blocked");
        await Task.Delay(500);
        Record("the window is painted to its bottom edge", Shot("harness-blocked"));

        // Only a renderer of this harness's own browser is ended.
        window.Select(1);
        refused.Clear();
        foreach (var renderer in renderers)
        {
            try { Process.GetProcessById(renderer.ProcessId).Kill(); }
            catch (ArgumentException) { }
        }
        Record("a failed renderer hides its tab", await Until(() => !window.Passes(1)));

        // Its rows are extra: a mistake in them must not lose the last rows of the original list.
        try { await Integrated(); }
        catch (Exception error) { Record("the integrated rows ran to the end", false, error.GetType().Name); }

        var ids = window.Engine.GetProcessInfos().Select(p => p.ProcessId)
            .Append((int)(Pages(Shell.Tab)?.CoreWebView2?.BrowserProcessId ?? 0)).Where(id => id != 0).Distinct().ToList();
        var closed = false;
        window.Closed += (_, _) => closed = true;
        var closing = System.Diagnostics.Stopwatch.StartNew();
        window.Close();
        Record("window closes", await Until(() => closed, 20_000));
        Record("closing never waits for a browser that has gone", closed && closing.Elapsed < TimeSpan.FromSeconds(8), $"{closing.ElapsedMilliseconds} ms");
        Record("temporary data removed", !Directory.Exists(session.Folder) && window.LeftBehind is null);
        Record("no engine process remains", await Until(() => ids.All(Gone), 10_000));
    }

    /// <summary>Evaluate an expression that gives text, without pretending that the person clicked.</summary>
    private async Task<string> Ask(string expression)
    {
        var answer = await View(0).CallDevToolsProtocolMethodAsync(
            "Runtime.evaluate", JsonSerializer.Serialize(new { expression, returnByValue = true }));
        return JsonDocument.Parse(answer).RootElement.GetProperty("result").GetProperty("value").GetString()!;
    }

    private async Task FullscreenByScript()
    {
        // The engine may reject the request itself. Then the host's handler never ran, and saying
        // that it passed would be wrong.
        var answer = await View(0).CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
        {
            expression = "document.documentElement.requestFullscreen().then(()=>'entered', e=>'rejected: '+e.message)",
            userGesture = true, awaitPromise = true, returnByValue = true,
        }));
        var outcome = JsonDocument.Parse(answer).RootElement.GetProperty("result").GetProperty("value").GetString()!;
        if (outcome == "entered")
            Record("fullscreen is reported to the host", await Until(() => refused.Contains((0, Denied.Fullscreen))));
        else Skip($"NOT TESTED fullscreen handler (the engine {outcome})");
    }

    /// <summary>
    /// The engine rejects a scripted request, so a real click asks. Isolated only: it moves the pointer
    /// of the whole desktop. The button covers the page, so its middle is the middle of the view.
    /// </summary>
    private async Task FullscreenByMouse()
    {
        await Act("""
            (() => {
              window.ridgeClick = '';
              const button = document.createElement('button');
              button.id = 'ridge-fullscreen';
              button.textContent = 'Fullscreen';
              button.style.cssText = 'position:fixed;inset:0;width:100%;height:100%;z-index:2147483647';
              button.onclick = event => {
                if (!event.isTrusted) return;
                window.ridgeClick = 'clicked';
                document.documentElement.requestFullscreen().then(
                  () => { window.ridgeClick = 'entered'; },
                  error => { window.ridgeClick = 'rejected: ' + error.message; });
              };
              document.body.append(button);
            })()
            """);
        window.Topmost = true;
        window.Activate();
        await Task.Delay(500);
        var unsent = await Click(window.View(0)!);
        var outcome = "";
        for (var tries = 0; unsent is null && tries < 50 && outcome is "" or "clicked"; tries++)
        {
            await Task.Delay(100);
            outcome = await Ask("window.ridgeClick");
        }
        var seen = unsent is null && await Until(() => refused.Contains((0, Denied.Fullscreen)), 3000);
        // Only the event shows that the handler ran.
        if (seen || outcome == "entered")
        {
            Record("fullscreen is reported to the host", seen, "asked by a real click");
            return;
        }
        var reason = unsent ?? outcome switch
        {
            "" => "the click did not reach the page",
            "clicked" => "the engine did not answer a real click within 5 s",
            _ => $"after a real click the engine {outcome}",
        };
        Skip($"NOT TESTED fullscreen handler ({reason})");
    }

    /// <summary>One real click in the middle of a control, only if this window is what is there.</summary>
    /// <returns>Null when the click was sent, otherwise why it was not.</returns>
    private async Task<string?> Click(FrameworkElement target)
    {
        var middle = target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
        var (x, y) = ((int)middle.X, (int)middle.Y);
        if (!SetCursorPos(x, y)) return "the pointer could not be moved";
        await Task.Delay(300);
        // Looked at last, so that nothing is awaited between the check and the click.
        if (!GetCursorPos(out var at) || at.X != x || at.Y != y) return "the pointer did not stay where it was put";
        if (!IsOurs(at)) return "the point was not in this window, so nothing was clicked";
        MouseEvent(0x0002, 0, 0, 0, 0); // left button down
        MouseEvent(0x0004, 0, 0, 0, 0); // and up
        return null;
    }

    /// <summary>
    /// Whether the point is in this window. The page is a child window that belongs to this harness's
    /// own browser process, so the top-level window must be ours, and the child ours or that browser's.
    /// </summary>
    private bool IsOurs(ScreenPoint at)
    {
        var child = WindowFromPoint(at);
        var top = GetAncestor(child, 2); // GA_ROOT
        if (top == IntPtr.Zero || top != new System.Windows.Interop.WindowInteropHelper(window).Handle) return false;
        GetWindowThreadProcessId(top, out var host);
        GetWindowThreadProcessId(child, out var owner);
        return host == (uint)Environment.ProcessId && (owner == host || owner == View(0).BrowserProcessId);
    }

    /// <summary>Which layer stopped the client-certificate tab, from what was seen and counted.</summary>
    private string ClientCertificateStop()
    {
        var kinds = refused.Where(r => r.Tab == 4).Select(r => r.Kind).Distinct().ToList();
        var counted = $"{asking.Connections} connection(s), {asking.Handshakes} finished TLS handshake(s)";
        if (kinds.Contains(Denied.Certificate))
            return "the server-certificate rule refused the test server first and no request for a client "
                + $"certificate was seen; saw: {string.Join("+", kinds)}; {counted}";
        return kinds.Count > 0
            ? $"stopped by another rule than the server-certificate one; saw: {string.Join("+", kinds)}; {counted}"
            : $"no event, so the layer that stopped it is unknown; {counted}";
    }

    private static bool Gone(int id)
    {
        try { return Process.GetProcessById(id).HasExited; }
        catch (ArgumentException) { return true; }
    }

    private static int Integrity(int id)
    {
        var process = OpenProcess(0x1000, false, id); // PROCESS_QUERY_LIMITED_INFORMATION
        if (process == IntPtr.Zero || !OpenProcessToken(process, 0x0008, out var token)) return int.MaxValue;
        try { return Token.Read(token).IntegrityRid; }
        finally { CloseHandle(token); CloseHandle(process); }
    }

    /// <summary>Where the status line's top and bottom are, in the same units as the screen's free area.</summary>
    private (double Top, double Bottom) StatusLine()
    {
        var scale = System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleY;
        var top = window.PointToScreen(window.Foot.TranslatePoint(new Point(0, 0), window)).Y / scale;
        return (top, top + window.Foot.ActualHeight);
    }

    private bool OnScreen(Rect area) => StatusLine() is var line && line.Top >= area.Top && line.Bottom <= area.Bottom + 0.5;

    private string Placed(Rect area) =>
        $"status line {StatusLine().Top:F0} to {StatusLine().Bottom:F0}, free area {area.Top:F0} to {area.Bottom:F0}";

    /// <summary>This window's own content. Other windows cannot appear in it.</summary>
    /// <returns>Whether the bottom row was painted: the shell never uses pure black.</returns>
    private bool Shot(string name)
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        var from = window.PointToScreen(new Point(0, 0));
        var to = window.PointToScreen(new Point(window.ActualWidth, window.ActualHeight));
        using var picture = new System.Drawing.Bitmap((int)(to.X - from.X), (int)(to.Y - from.Y));
        using var draw = System.Drawing.Graphics.FromImage(picture);
        var dc = draw.GetHdc();
        PrintWindow(handle, dc, 2); // PW_RENDERFULLCONTENT
        draw.ReleaseHdc(dc);
        picture.Save(Path.Combine(shots, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
        return (picture.GetPixel(picture.Width / 2, picture.Height - 4).ToArgb() & 0xFFFFFF) != 0;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PrintWindow(IntPtr window, IntPtr dc, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X, Y;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetCursorPos(int x, int y);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out ScreenPoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr WindowFromPoint(ScreenPoint point);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetAncestor(IntPtr window, uint which);

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [LibraryImport("user32.dll", EntryPoint = "mouse_event")]
    private static partial void MouseEvent(uint flags, int x, int y, uint data, nuint extra);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [LibraryImport("advapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr handle);
}
