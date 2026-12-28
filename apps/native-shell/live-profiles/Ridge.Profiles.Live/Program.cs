// Profile separation with a real WebView2, through ProfileService and with made-up values only. It runs
// inside the disposable Windows Sandbox, as the throwaway user that sandbox-run-profiles.ps1 makes, and
// refuses to run as anyone else. It uses no network and opens no port: the host answers every request.
//
// Exit: 0 everything passed, 1 something failed, 2 could not run, 3 nothing failed but a row proves nothing.
using System.IO;
using System.Text;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Ridge.Profiles;
using Ridge.Profiles.Live;
using Ridge.Profiles.Tool;
using Ridge.Shell.Policy;
using Ridge.Windows;
// Ridge.Shell.Policy has a type of the same name, for the rules about unloading.
using ProfileKind = Ridge.Profiles.ProfileKind;

internal static class LiveProfiles
{
    private const string ThrowawayUser = "ridgelive";
    private static readonly TimeSpan Whole = TimeSpan.FromMinutes(15);

    private static int passed, failed, unproven;

    [STAThread]
    private static int Main()
    {
        if (Environment.UserName != ThrowawayUser) return Blocked("only for the disposable Sandbox's own test user");
        if (Privilege.Refusal(Token.Current()) is { } reason) return Blocked(reason);
        // These variables can change engine flags. They are removed from this process only.
        foreach (var name in Environment.GetEnvironmentVariables().Keys.Cast<string>().ToArray())
            if (name.StartsWith("WEBVIEW2_", StringComparison.OrdinalIgnoreCase)) Environment.SetEnvironmentVariable(name, null);
        string? runtime = null;
        try { runtime = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (WebView2RuntimeNotFoundException) { }
        if (!RuntimeFloor.Accepts(runtime)) return Blocked($"WebView2 Runtime {runtime ?? "not found"}");

        // Ends a hang. The Sandbox is discarded, so what it leaves behind goes too.
        new Thread(() => { Thread.Sleep(Whole); Console.WriteLine("FAIL the checks did not finish in time"); Environment.Exit(1); })
        { IsBackground = true }.Start();

        var dispatcher = Dispatcher.CurrentDispatcher;
        dispatcher.InvokeAsync(async () =>
        {
            try { await Run(); }
            catch (Exception error)
            {
                // The type and code only: a message can carry a path.
                Record("the checks completed", false, error is ProfileException known ? known.Problem.ToString() : error.GetType().Name);
            }
            finally { dispatcher.InvokeShutdown(); }
        });
        Dispatcher.Run();
        Console.WriteLine($"{passed} passed, {failed} failed, {unproven} not proven, runtime {runtime}");
        return failed > 0 ? 1 : unproven > 0 ? 3 : 0;
    }

    private static int Blocked(string why)
    {
        Console.WriteLine($"BLOCKED profile checks: {why}");
        return 2;
    }

    private static void Record(string name, bool ok, string detail = "")
    {
        if (ok) passed++; else failed++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {name}{(detail.Length > 0 ? $" ({detail})" : "")}");
    }

    private static async Task Run()
    {
        // Not the temporary folder: its path can be a short 8.3 name, which would not match later.
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ridge-profiles-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var (guest, a, b, robot) = (Marks.For("guest"), Marks.For("A"), Marks.For("B"), Marks.For("automation"));
        ProfileService Service() => new(root, Ownership.Mine);

        // A guest first, as the shell starts.
        var service = Service();
        await service.StartAsync();
        var guestData = service.Current!.BrowserData;
        var engine = await Engine.Open(service.Current);
        await engine.Write(guest);
        Record("the guest keeps values while it is open", await engine.Read() == guest.Seen);
        var idA = service.Create("Synthetic A", ProfileKind.Personal).Id;
        var idB = service.Create("Synthetic B", ProfileKind.Company).Id;

        // Guest to A.
        var switched = await service.SwitchAsync(idA, engine.Stop);
        Record("the guest's engine has gone after the switch", !engine.Running);
        Record("the guest's folder has gone after the switch", !switched.LeftFiles && !Directory.Exists(Path.GetDirectoryName(guestData)));
        var dataA = switched.Current.BrowserData;
        engine = await Engine.Open(switched.Current);
        Record("A starts empty after the guest", await engine.Read() == "");
        await engine.Write(a);
        Record("A sees its own values", await engine.Read() == a.Seen);

        // Automation beside A, both engines running.
        var session = service.StartAutomation();
        var second = await Engine.Open(session);
        Record("automation has its own browser process", second.ProcessId != engine.ProcessId && second.Running && engine.Running);
        Record("automation starts empty beside A", await second.Read() == "");
        await second.Write(robot);
        Record("A does not see what automation wrote", await engine.Read() == a.Seen);
        Record("automation is closed and its folder has gone",
            await service.CloseAutomationAsync(session.Id, second.Stop) && !Directory.Exists(Path.GetDirectoryName(session.BrowserData)));
        Record("A goes on after automation closed", engine.Running && await engine.Read() == a.Seen);

        // A to B while A's engine is still shutting down.
        var early = await Refusal(() => service.SwitchAsync(idB, () => { engine.BeginClose(); return Task.FromResult(false); }));
        Record("a switch is refused while the engine is still closing", early == Problem.EngineRunning && service.Current!.Id == idA.Value);
        Console.WriteLine($"NOTE the closing engine was {(engine.Running ? "still running" : "already gone")} when the next switch began");
        Problem? overlapping = null;
        switched = await service.SwitchAsync(idB, async () =>
        {
            var stopping = engine.Stop();
            overlapping = await Refusal(() => service.SwitchToGuestAsync(engine.Stop));
            return await stopping;
        });
        Record("a second switch meanwhile is refused", overlapping == Problem.Changing);
        Record("B is handed over only after A's engine has gone", !engine.Running && switched.Current.Id == idB.Value);
        var dataB = switched.Current.BrowserData;
        engine = await Engine.Open(switched.Current);
        Record("B starts empty after A", await engine.Read() == "");
        await engine.Write(b);
        Record("B sees its own values", await engine.Read() == b.Seen);

        // Back and forth: each keeps its own.
        engine = await Engine.Open((await service.SwitchAsync(idA, engine.Stop)).Current);
        Record("A kept its values and sees none of B's", await engine.Read() == a.Seen);
        var window = Service();
        Record("a second window cannot open A", (await window.StartAsync(idA)).NotOpened == Problem.InUse);
        await window.ExitAsync(() => Task.FromResult(true)); // it never had an engine
        engine = await Engine.Open((await service.SwitchAsync(idB, engine.Stop)).Current);
        Record("B kept its values and sees none of A's", await engine.Read() == b.Seen);

        // A new start, and a guest after both.
        Record("the exit is clean", await service.ExitAsync(engine.Stop) && !engine.Running);
        service = Service();
        engine = await Engine.Open((await service.StartAsync(idA)).Current);
        Record("A kept its values over a restart", await engine.Read() == a.Seen);
        engine = await Engine.Open((await service.SwitchToGuestAsync(engine.Stop)).Current);
        Record("a guest sees nothing of either profile", await engine.Read() == "");
        Record("the second exit is clean", await service.ExitAsync(engine.Stop));

        // On disk, with every engine stopped.
        var own = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Record("the profiles are inside the searched area", dataA.StartsWith(own, StringComparison.OrdinalIgnoreCase));
        var (filesA, filesB) = (Path.GetDirectoryName(dataA)!, Path.GetDirectoryName(dataB)!);
        foreach (var (marks, mine, other) in new[] { (a, filesA, filesB), (b, filesB, filesA) })
        {
            foreach (var (what, value) in Named(marks))
            {
                // Without this, not finding a value elsewhere would show nothing.
                if (Holding(mine, [value]).Found > 0) Record($"{marks.Who}'s {what} is found in its own files", true);
                else { unproven++; Console.WriteLine($"NOT PROVEN {marks.Who}'s {what} is not readable in its own files, so its search elsewhere shows nothing"); }
            }
            Absent($"{marks.Who}'s values are not in the other profile's files", other, marks);
        }
        Absent("nothing of the guest is left in the user's local data", own, guest);
        Absent("nothing of automation is left in the user's local data", own, robot);
        Record("no temporary session is left", !Directory.EnumerateFileSystemEntries(Path.Combine(root, "guests")).Any()
            && !Directory.EnumerateFileSystemEntries(Path.Combine(root, "agents")).Any());

        // Deleting B.
        service = Service();
        await service.StartAsync(idA);
        Record("the current profile is not deleted", await Refusal(() => service.DeleteAsync(idA, "Synthetic A")) == Problem.InUse);
        Record("a wrong name deletes nothing", await Refusal(() => service.DeleteAsync(idB, "synthetic b")) == Problem.NotConfirmed && Directory.Exists(filesB));
        Record("B is deleted", await service.DeleteAsync(idB, "Synthetic B") && !Directory.Exists(filesB));
        Absent("nothing of B is left in the user's local data", own, b);
        engine = await Engine.Open(service.Current!);
        Record("A is whole after B was deleted", await engine.Read() == a.Seen);
        Record("the last exit is clean", await service.ExitAsync(engine.Stop));
        Directory.Delete(root, recursive: true);
    }

    private static async Task<Problem?> Refusal(Func<Task> body)
    {
        try { await body(); return null; }
        catch (ProfileException error) { return error.Problem; }
    }

    /// <summary>The cookie's value is encrypted on disk, so its name, which is also random, stands for it.</summary>
    private static (string What, string Value)[] Named(Marks m) =>
        [("cookie name", m.CookieName), ("localStorage value", m.Local), ("IndexedDB value", m.Indexed)];

    private static void Absent(string name, string folder, Marks marks)
    {
        var (found, searched, unread) = Holding(folder, [.. Named(marks).Select(n => n.Value), marks.Cookie]);
        Record(name, found == 0 && searched > 0, $"{searched} files searched, {unread} not readable");
    }

    /// <summary>How many files under the folder hold one of the values, as plain or two-byte text. A compressed copy is not seen.</summary>
    private static (int Found, int Searched, int Unread) Holding(string folder, string[] values)
    {
        var wanted = values.SelectMany(v => new[] { Encoding.ASCII.GetBytes(v), Encoding.Unicode.GetBytes(v) }).ToArray();
        int found = 0, searched = 0, unread = 0;
        foreach (var file in Directory.EnumerateFiles(folder, "*", new EnumerationOptions
        { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true }))
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var bytes = new byte[stream.Length];
                stream.ReadExactly(bytes);
                searched++;
                if (wanted.Any(w => bytes.AsSpan().IndexOf(w) >= 0)) found++;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { unread++; }
        }
        return (found, searched, unread);
    }
}
