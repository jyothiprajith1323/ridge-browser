// Rows for what docs/ACCEPTANCE_MATRIX.md still had open: file choosers, printing, the clipboard, tall
// popups, real keys, the accessibility tree and what may lie over the origin.
//
// PASS and FAIL are rules. OBSERVED is what happened where the application has no rule. A row whose
// condition never came about is not run, and says why. Real clicks and keys go only to this harness's own
// window, checked immediately before each one, and only on a disposable desktop.
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Ridge.Experience;
using Ridge.Presentation.Controls;
using Ridge.Presentation.Views;
using Ridge.Shell.Policy;
using Uia = System.Windows.Automation;

namespace Ridge.Shell.Live;

internal sealed partial class Checks
{
    private const byte Tabulator = 0x09, Shift = 0x10, Control = 0x11, Escape = 0x1B, Down = 0x28, F6 = 0x75, F10 = 0x79;
    /// <summary>Said on every line about accessibility, so that none can be read as a person's test.</summary>
    private const string Automated = "automated inspection, not a person listening to a screen reader";

    /// <summary>A visible window of this program or its engine, other than the main one. Its title is never read.</summary>
    private sealed record Opened(IntPtr Handle, string Class, Rect Area);

    private IntPtr Main => new WindowInteropHelper(window).Handle;

    /// <summary>
    /// Needs the first two tabs shown normally, so it comes after Recovery() in Integrated(). Leaves them so.
    /// </summary>
    private async Task Acceptance()
    {
        if (!window.Passes(0) || !window.Passes(1))
        {
            NotTested("the acceptance rows", "the first two tabs were not both shown normally");
            return;
        }
        window.Activate();
        spent.Start();
        if (Isolated("typing in a page")) await Row("typing in a page", Typing);
        if (Isolated("a held Enter key")) await Row("a held Enter key", HeldEnter);
        if (Isolated("first openings")) await Row("first openings", FirstOpenings);
        if (Isolated("keys in the page")) await Row("keys in the page", KeysInThePage);
        if (Isolated("held keys in the chrome")) await Row("held keys in the chrome", HeldElsewhere);
        if (Isolated("page widths")) await Row("page widths", PageWidths);
        if (Isolated("the welcome page")) await Row("the welcome page", Welcome);
        await Row("split view", SplitView);
        if (Isolated("printing")) await Row("printing", Printing);
        if (Isolated("clipboard")) await Row("clipboard", ReadingAndWriting);
        await Row("an oversized window", Oversized);
        if (Isolated("tall popups")) await Row("tall popups", TallPopups);
        if (Isolated("tab order")) await Row("tab order", TabOrder);
        await Row("accessibility tree", Tree);
        await Row("accessibility events", Events);
        await Row("overlays and the origin", OverOrigin);
        // Last: Windows can take a minute or more to make its first chooser, and may block the window meanwhile.
        if (Isolated("file chooser")) await Row("file chooser", FileChooser);
        // Not implemented, on purpose. WM_DPICHANGED can be sent to the window, but the display's own scale
        // stays, and the engine takes the page's scale from the display. Chrome and page could then disagree
        // in a way that no person would see, or agree where a real change would not.
        Console.WriteLine("NOT TESTED display scaling at 100, 150 and 200 percent (needs a display whose scale can really be changed)");

        window.Select(1);
        var second = await Until(() => OnlyShown(1) && OriginIs(1));
        window.Select(0);
        Record("the first two tabs are shown as before the acceptance rows", second && await Until(() => OnlyShown(0) && OriginIs(0)));
    }

    // One row at a time

    /// <summary>A row that would start after this is not run. The most important ones come first.</summary>
    private static readonly TimeSpan Budget = TimeSpan.FromSeconds(600);
    private readonly Stopwatch spent = new();

    private void NotTested(string name, string why) => Skip($"NOT TESTED {name} ({why})");
    private static void Observe(string what) => Console.WriteLine($"OBSERVED {what}");

    /// <summary>
    /// Starts from a newly loaded first page and puts everything back, so that one row that goes wrong does not
    /// end the run or change the next.
    /// </summary>
    private async Task Row(string name, Func<Task> row)
    {
        if (spent.Elapsed > Budget) { NotTested(name, "the time for these rows was over"); return; }
        var tabs = Shell.Session.Workspaces.SelectMany(w => w.Tabs).ToHashSet();
        var windows = Windows();
        try
        {
            if (await Fresh()) await row();
            else NotTested(name, "the first page could not be loaded again");
        }
        catch (Exception error)
        {
            // The type only: a message could contain a path.
            Record($"the row about {name} ran to its end", false, error.GetType().Name);
        }
        CloseFlyouts();
        if (isolated) await Dismiss(Since(windows));
        Shell.Page();
        if (Shell.Split) Shell.Run("split.end");
        if (Shell.Focus) Shell.Run("view.focus");
        foreach (var tab in Shell.Session.Workspaces.SelectMany(w => w.Tabs).Where(t => !tabs.Contains(t)).ToList()) Shell.Close(tab);
        window.Select(0);
        Shell.Say("");
        await Until(() => OnlyShown(0));
    }

    /// <summary>Load the first page again: nothing an earlier row put in it stays, and nor does any earlier click.</summary>
    private async Task<bool> Fresh()
    {
        window.Select(0);
        Shell.Say(""); // a message above the page would move it
        await Tell("window.ridgeOld = 'old'");
        Shell.Run("go.reload");
        for (var clock = Stopwatch.StartNew(); clock.Elapsed < TimeSpan.FromSeconds(10);)
        {
            await Task.Delay(100);
            if (!OnlyShown(0) || !OriginIs(0) || await Tell("window.ridgeOld") != "undefined") continue;
            ForgetFirstTab();
            return true;
        }
        return false;
    }

    // The page

    /// <summary>The value of an expression as text, without a pretended click unless asked for.</summary>
    /// <returns>Null when the page does not answer in 4 s, which is also what a page behind a dialog does.</returns>
    private async Task<string?> Tell(string expression, CoreWebView2? page = null, bool click = false)
    {
        try
        {
            if ((page ?? window.View(0)?.CoreWebView2) is not { } core) return null;
            var asked = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate",
                JsonSerializer.Serialize(new { expression = $"String({expression})", returnByValue = true, userGesture = click }));
            if (await Task.WhenAny(asked, Task.Delay(4000)) != asked)
            {
                _ = asked.ContinueWith(late => late.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return null;
            }
            using var answer = JsonDocument.Parse(await asked);
            return answer.RootElement.TryGetProperty("result", out var result) && result.TryGetProperty("value", out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }
        catch (Exception error) when (error is InvalidOperationException or COMException or JsonException) { return null; }
    }

    private async Task<bool> UntilPage(string expression, Func<string, bool> right, int milliseconds = 8000)
    {
        for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < milliseconds; await Task.Delay(100))
            if (await Tell(expression) is { } said && right(said)) return true;
        return false;
    }

    /// <summary>Where the middle of an element of the page is on the screen.</summary>
    private async Task<(int X, int Y)?> Middle(string id, WebView2 view)
    {
        var said = await Tell($$"""
            (() => {
              const box = document.getElementById('{{id}}').getBoundingClientRect();
              return (box.left + box.width / 2) * devicePixelRatio + ' ' + (box.top + box.height / 2) * devicePixelRatio;
            })()
            """, view.CoreWebView2);
        if (said?.Split(' ') is not [var x, var y]) return null;
        var corner = Place(view).TopLeft;
        return ((int)(corner.X + double.Parse(x, CultureInfo.InvariantCulture)), (int)(corner.Y + double.Parse(y, CultureInfo.InvariantCulture)));
    }

    /// <summary>One real click on an element of the page.</summary>
    /// <returns>Null when it was sent, otherwise why not.</returns>
    private async Task<string?> ClickIn(string id, WebView2? view = null)
    {
        if (await Middle(id, view ?? window.View(0)!) is not { } at) return "the page did not say where the element is";
        if (await PointAt(at.X, at.Y) is { } why) return why;
        MouseEvent(0x0002, 0, 0, 0, 0); // left button down
        MouseEvent(0x0004, 0, 0, 0, 0); // and up
        return null;
    }

    /// <summary>Move the pointer. On null nothing was awaited since this window was found under it.</summary>
    private async Task<string?> PointAt(int x, int y)
    {
        if (!SetCursorPos(x, y)) return "the pointer could not be moved";
        await Task.Delay(300);
        if (!GetCursorPos(out var at) || at.X != x || at.Y != y) return "the pointer did not stay where it was put";
        if (!IsWindowEnabled(Main)) return "a dialog blocks this window, so nothing was clicked";
        return IsOurs(at) ? null : "the point was not in this window, so nothing was clicked";
    }

    /// <summary>Put the focus in a page with a real click.</summary>
    private async Task<string?> FocusPage(WebView2? view = null)
    {
        if (await ClickIn("ridge-row", view) is { } why) return why;
        await Task.Delay(500);
        if (await Tell("document.hasFocus()", (view ?? window.View(0)!).CoreWebView2) != "true") return "the page did not get the focus";
        return GetForegroundWindow() == Main ? null : "this window was not in front";
    }

    /// <summary>A plain area over the whole page, which counts the keys that the page receives.</summary>
    private const string Area = """
        (() => {
          window.ridgeKeys = 0;
          document.addEventListener('keydown', event => { if (!['Control', 'Shift'].includes(event.key)) window.ridgeKeys++; });
          const area = document.createElement('div');
          area.id = 'ridge-row';
          area.style.cssText = 'position:fixed;inset:0';
          document.body.append(area);
          return 'ready';
        })()
        """;

    // The keyboard

    /// <summary>One real key press, only while this window, or one of the given windows of ours, is in front.</summary>
    /// <returns>Null when it was sent, otherwise why not.</returns>
    private string? Press(byte key, IEnumerable<Opened>? also = null)
    {
        if (Unsendable(also) is { } why) return why;
        Send(key, up: false);
        Send(key, up: true);
        return null;
    }

    /// <summary>
    /// A key with Ctrl or Shift. They stay down for a moment, as under a hand: the engine passes the key on to the
    /// application later, which then looks at what is held.
    /// </summary>
    private async Task<string?> Chord(byte held, byte key)
    {
        if (Unsendable() is { } why) return why;
        Send(held, up: false);
        try
        {
            Send(key, up: false);
            await Task.Delay(60);
            Send(key, up: true);
            await Task.Delay(60);
        }
        finally { Send(held, up: true); }
        return null;
    }

    private string? Unsendable(IEnumerable<Opened>? also = null)
    {
        if (!isolated) return "keys are sent only on a disposable desktop";
        var front = GetForegroundWindow();
        return front == IntPtr.Zero || (front != Main && also?.Any(w => w.Handle == front) != true) ? "this window was not in front, so no key was sent" : null;
    }

    private static void Send(byte key, bool up) => KeyEvent(key, (byte)MapVirtualKey(key, 0), up ? 2u : 0u, 0);

    // Windows on the screen

    private List<Opened> Windows()
    {
        var ids = new HashSet<uint> { (uint)Environment.ProcessId };
        try { foreach (var process in window.Engine!.GetProcessInfos()) ids.Add((uint)process.ProcessId); }
        catch (Exception error) when (error is InvalidOperationException or COMException) { }
        var (found, main) = (new List<Opened>(), Main);
        var next = GetTopWindow(IntPtr.Zero);
        // Bounded: the order can change while it is read.
        for (var i = 0; next != IntPtr.Zero && i < 5000; i++, next = GetWindow(next, 2)) // GW_HWNDNEXT
        {
            if (next == main || !IsWindowVisible(next)) continue;
            GetWindowThreadProcessId(next, out var owner);
            // A dialog can live in a process that the engine does not list. It still belongs to our window.
            if (!ids.Contains(owner) && GetAncestor(next, 3) != main) continue; // GA_ROOTOWNER
            if (GetWindowRect(next, out var at) && at.Right - at.Left >= 8 && at.Bottom - at.Top >= 8)
                found.Add(new(next, ClassOf(next), new(new Point(at.Left, at.Top), new Point(at.Right, at.Bottom))));
        }
        return found;
    }

    private static unsafe string ClassOf(IntPtr handle)
    {
        var name = stackalloc char[128];
        return new string(name, 0, GetClassName(handle, name, 128));
    }

    private List<Opened> Since(List<Opened> before) => [.. Windows().Where(w => before.All(b => b.Handle != w.Handle))];

    /// <summary>Windows that came after <paramref name="before"/>, once they have had time to reach their place.</summary>
    private async Task<List<Opened>> Appeared(List<Opened> before, int milliseconds)
    {
        if (!await Until(() => Since(before).Count > 0, milliseconds)) return [];
        await Task.Delay(700);
        return Since(before);
    }

    /// <summary>Like <see cref="Appeared"/>, and says whether a window came at all and how long one lay over the origin.</summary>
    private async Task<(List<Opened> Last, bool Came, long Over)> Followed(List<Opened> before, int milliseconds)
    {
        var clock = Stopwatch.StartNew();
        var (came, over, last) = (-1L, 0L, 0L);
        while (clock.ElapsedMilliseconds < (came < 0 ? milliseconds : came + 700))
        {
            var (now, at) = (Since(before), clock.ElapsedMilliseconds);
            if (now.Count > 0)
            {
                if (came < 0) came = at;
                if (Covering(now).Item1) over += at - last;
            }
            last = at;
            await Task.Delay(15);
        }
        return (Since(before), came >= 0, over);
    }

    private bool AllGone(IEnumerable<Opened> shown) => Windows() is var now && shown.All(s => now.All(w => w.Handle != s.Handle));

    /// <summary>Close windows of ours: Escape first, then a request to close.</summary>
    private async Task<string> Dismiss(List<Opened> shown)
    {
        if (shown.Count == 0 || AllGone(shown)) return "nothing to close";
        await Until(() => shown.Any(w => w.Handle == GetForegroundWindow()), 2000);
        if (Press(Escape, also: shown) is null && await Until(() => AllGone(shown), 3000)) return "closed by Escape";
        foreach (var left in shown) PostMessage(left.Handle, 0x0010, 0, 0); // WM_CLOSE
        return await Until(() => AllGone(shown), 5000) ? "closed by a request, not by Escape" : "still open";
    }

    private static string Named(List<Opened> shown) => shown.Count == 0 ? "no window"
        : string.Join(" and ", shown.Select(w => $"{w.Class} {w.Area.Width:F0}x{w.Area.Height:F0}"));

    /// <summary>An element's rectangle in screen pixels, as windows report theirs.</summary>
    private static Rect Place(FrameworkElement part) =>
        new(part.PointToScreen(new Point(0, 0)), part.PointToScreen(new Point(part.ActualWidth, part.ActualHeight)));

    private TopBar Bar => Find<TopBar>(window.Chrome, _ => true)!;
    /// <summary>The origin button and the site's name beside it: everything that says where the page is from.</summary>
    private Rect OriginPlace() => Place(Find<Border>(Bar, b => b.Name == "Box")!);

    private static bool Meets(Rect one, Rect other)
    {
        one.Intersect(other);
        return !one.IsEmpty && one.Width > 1 && one.Height > 1;
    }

    /// <summary>
    /// Whether any of these lies over the origin, by rectangle. A window can have a transparent edge or let the
    /// pointer through, so what is found at the origin's middle is told as well, but does not decide.
    /// </summary>
    private (bool Origin, string Words) Covering(List<Opened> shown)
    {
        var (origin, bar) = (OriginPlace(), Place(Bar));
        var button = Place(OriginButton());
        var middle = new ScreenPoint { X = (int)(button.X + button.Width / 2), Y = (int)(button.Y + button.Height / 2) };
        var found = GetAncestor(WindowFromPoint(middle), 2) == Main;
        var over = shown.Any(w => Meets(w.Area, origin));
        var gap = shown.Count == 0 ? 0 : shown.Min(w => w.Area.Top) - origin.Bottom;
        return (over, $"{Named(shown)}, top edge {gap:F0} px from the origin's bottom edge, over the top bar {shown.Any(w => Meets(w.Area, bar))}, "
            + $"over the origin {over}, this window found at the origin's middle {found}");
    }

    /// <summary>
    /// The smallest window at the bottom of the screen. A popup has little room below it there, so it opens
    /// upwards, where the origin is.
    /// </summary>
    private async Task Low(Func<Task> what)
    {
        var (height, top) = (window.Height, window.Top);
        try
        {
            window.Height = window.MinHeight;
            window.Top = SystemParameters.WorkArea.Bottom - window.MinHeight;
            await Task.Delay(500);
            await what();
        }
        finally
        {
            (window.Top, window.Height) = (top, height);
            await Task.Delay(500);
        }
    }

    // 1. File chooser

    private async Task FileChooser()
    {
        await Tell("""
            (() => {
              window.ridgeFiles = { change: 0, cancel: 0, click: 0 };
              const field = document.createElement('input');
              field.type = 'file';
              field.id = 'ridge-row';
              field.style.cssText = 'position:fixed;inset:0;width:100%;height:100%';
              field.addEventListener('change', () => ridgeFiles.change++);
              field.addEventListener('cancel', () => ridgeFiles.cancel++);
              field.addEventListener('click', event => { if (event.isTrusted) ridgeFiles.click++; });
              document.body.append(field);
              return 'ready';
            })()
            """);
        var before = Windows();
        const string scripted = "a file chooser does not open without a click";
        var active = await Tell("navigator.userActivation.isActive");
        var asked = await Tell("""
            (() => {
              const field = document.getElementById('ridge-row');
              field.click();
              try { field.showPicker(); return 'accepted'; } catch (error) { return 'refused with ' + error.name; }
            })()
            """);
        var early = await Appeared(before, 1500);
        // Finding nothing is worth something only once a real click has shown that a chooser can be found.
        void Scripted(bool seen)
        {
            if (active != "false" || asked is null) NotTested(scripted, "the page still counted an earlier click, or did not answer");
            else if (early.Count == 0 && !seen) NotTested(scripted, "no chooser was found after a real click either, so finding none proves nothing");
            else Record(scripted, early.Count == 0, $"{Named(early)}; showPicker {asked}");
        }
        await Dismiss(early);

        const string cancelled = "a cancelled file chooser gives the page no file";
        if (await ClickIn("ridge-row") is { } why) { Scripted(false); NotTested(cancelled, why); return; }
        var asking = Stopwatch.StartNew();
        var blocked = await Until(() => !IsWindowEnabled(Main), 3000);
        var shown = await Appeared(before, 120_000);
        Observe($"the file chooser: {(shown.Count > 0 ? "found" : "not found")} after {asking.Elapsed.TotalSeconds:F0} s, the window blocked for the pointer before that {blocked}");
        Scripted(shown.Count > 0);
        if (shown.Count == 0)
        {
            NotTested(cancelled, $"no window appeared; the page saw {await Tell("ridgeFiles.click") ?? "an unknown number of"} real click(s)");
            return;
        }
        Observe($"a real click on a file field opens a file chooser; the application has no rule against it ({Covering(shown).Words})");
        var front = await Until(() => shown.Any(w => w.Handle == GetForegroundWindow()), 5000);
        if (!front || Press(Escape, also: shown) is not null)
        {
            NotTested(cancelled, $"the chooser was not in front, so Escape was not sent; {await Dismiss(shown)}");
            return;
        }
        var gone = await Until(() => AllGone(shown), 5000);
        await Task.Delay(500);
        var got = await Tell("document.getElementById('ridge-row').files.length + ' ' + ridgeFiles.change + ' ' + ridgeFiles.cancel");
        Record(cancelled, gone && got?.StartsWith("0 0 ", StringComparison.Ordinal) == true,
            $"closed by Escape {gone}; files, change events and cancel events: {got ?? "no answer"}");
    }

    // 2. Printing

    private async Task Printing()
    {
        await Print("from script");
        await Print("after a real click");
        await Print("with Ctrl+P");
    }

    private async Task Print(string how)
    {
        if (!await Fresh()) { NotTested($"printing {how}", "the page could not be loaded again"); return; }
        await Tell(Area);
        await Tell("""
            (() => {
              window.ridgePrint = 0;
              window.addEventListener('beforeprint', () => ridgePrint++);
              return 'ready';
            })()
            """);
        var before = Windows();
        var size = (window.Left, window.Top, window.ActualWidth, window.ActualHeight, window.WindowState);
        string? why = null;
        switch (how)
        {
            // Later, not now: the page answers nothing while a preview is open.
            case "from script": await Tell("setTimeout(() => print(), 0)"); break;
            case "after a real click":
                await Tell("document.getElementById('ridge-row').addEventListener('click', () => setTimeout(() => print(), 0))");
                why = await ClickIn("ridge-row");
                break;
            default:
                why = await FocusPage() ?? await Chord(Control, (byte)'P');
                break;
        }
        if (why is not null) { NotTested($"printing {how}", why); return; }

        var shown = await Appeared(before, 3000);
        var answers = await Tell("'yes'") is not null;
        var (covered, words) = Covering(shown);
        var named = OriginIs(0);
        Shot($"harness-print-{how.Split(' ')[^1].ToLowerInvariant().Replace('+', '-')}");
        // A preview can also be drawn inside this window. Then Escape goes to this window.
        var closed = shown.Count > 0 ? await Dismiss(shown) : answers ? "nothing to close" : Press(Escape) ?? "Escape sent to this window";
        await UntilPage("'yes'", _ => true, 5000);
        var counted = await Tell("ridgePrint + ' ' + ridgeKeys");
        var parts = counted?.Split(' ');
        var (printed, keys) = (parts?[0], parts?[^1]);
        Observe($"printing {how}: {(shown.Count > 0 ? "a preview or dialog appeared" : answers ? "no preview or dialog appeared" : "no separate window, but the page stopped answering")}"
            + $"; beforeprint events {printed ?? "unknown"}; the origin was {(named ? "" : "not ")}named; {words}; {closed}");
        if (shown.Count > 0) Record($"a print window {how} does not cover the origin", !covered && named, words);
        if (how == "with Ctrl+P")
        {
            const string off = "Ctrl+P in the page opens no print window";
            if (shown.Count == 0 && answers && printed == "0" && keys == "0")
                NotTested(off, "the page did not report the key, so it is not known to have arrived");
            else Record(off, shown.Count == 0 && answers && printed == "0", $"beforeprint and keys: {counted ?? "no answer"}");
        }
        var back = await Fresh();
        Record($"the application survives printing {how}", back
            && size == (window.Left, window.Top, window.ActualWidth, window.ActualHeight, window.WindowState), $"page loads again {back}");
    }

    // 3. Clipboard

    private static async Task<T?> Held<T>(Func<T> use)
    {
        // Another program can hold the clipboard for a moment.
        for (var tries = 0; tries < 10; tries++)
        {
            try { return use(); }
            catch (ExternalException) { await Task.Delay(200); }
        }
        return default;
    }

    private async Task ReadingAndWriting()
    {
        const string reading = "reading the clipboard is refused and gives the page nothing";
        var known = $"ridge-synthetic-{Guid.NewGuid():N}";
        if (!await Held(() => { Clipboard.SetText(known); return Clipboard.GetText() == known; }))
        {
            NotTested(reading, "the harness could not put its own text on the clipboard");
            return;
        }
        try
        {
            await Tell("""
                (() => {
                  window.ridgeRead = window.ridgeWrite = window.ridgePaste = '';
                  const make = (id, top, run) => {
                    const button = document.createElement('button');
                    button.id = id;
                    button.style.cssText = `position:fixed;left:0;width:100%;height:50%;top:${top}`;
                    button.addEventListener('click', event => { if (event.isTrusted) run(); });
                    document.body.append(button);
                  };
                  const field = document.createElement('textarea');
                  document.body.append(field);
                  make('ridge-read', '0', () => {
                    window.ridgeRead = 'asked';
                    field.focus();
                    document.execCommand('paste');
                    window.ridgePaste = field.value;
                    navigator.clipboard.readText().then(text => { window.ridgeRead = 'got ' + text; }, error => { window.ridgeRead = 'refused with ' + error.name; });
                  });
                  make('ridge-write', '50%', () => {
                    window.ridgeWrite = 'asked';
                    navigator.clipboard.writeText('ridge-text-from-the-page').then(() => { window.ridgeWrite = 'done'; }, error => { window.ridgeWrite = 'refused with ' + error.name; });
                  });
                  return 'ready';
                })()
                """);
            ForgetFirstTab();
            var why = await ClickIn("ridge-read");
            var answered = why is null && await UntilPage("ridgeRead", said => said is not ("" or "asked"));
            var (read, paste) = (await Tell("ridgeRead"), await Tell("ridgePaste"));
            var asked = await Until(() => refused.Contains((0, Denied.Permission)), 1000);
            var leaked = $"{read} {paste}".Contains(known, StringComparison.Ordinal);
            var was = read?.StartsWith("refused", StringComparison.Ordinal) == true;
            // The text itself is never printed.
            if (leaked) Record(reading, false, "the page received the harness's text");
            else if (!answered) NotTested(reading, why ?? "the page's request got no answer");
            else if (was && !asked) NotTested(reading, $"the engine {read} before it asked the application, so the rule did not run");
            else Record(reading, was && paste == "", $"{(was ? read : "answered with text")}, permission event {asked}, old paste command gave {(paste == "" ? "nothing" : "something")}");

            ForgetFirstTab();
            why = await ClickIn("ridge-write");
            answered = why is null && await UntilPage("ridgeWrite", said => said is not ("" or "asked"));
            if (!answered) { NotTested("writing to the clipboard after a real click", why ?? "the page's request got no answer"); return; }
            var now = await Held(() => Clipboard.GetText());
            var holds = now == known ? "still the harness's text" : now == "ridge-text-from-the-page" ? "now the page's text" : "something else or unreadable";
            Observe($"writing to the clipboard after a real click: {await Tell("ridgeWrite")}, permission event {refused.Contains((0, Denied.Permission))}, "
                + $"the clipboard holds {holds}; the application has no rule for writing");
        }
        finally
        {
            await Held(() => { Clipboard.Clear(); return true; });
        }
    }

    // 4. Oversized and tall popups

    private async Task Oversized()
    {
        var before = Windows();
        var size = (window.Left, window.Top, window.ActualWidth, window.ActualHeight, window.WindowState);
        await Tell("(() => { open('about:blank', '_blank', 'left=0,top=0,width=10000,height=10000'); moveTo(0, 0); resizeTo(10000, 10000); return 'asked'; })()", click: true);
        var seen = await Until(() => refused.Contains((0, Denied.Popup)));
        var shown = await Appeared(before, 1500);
        Record("a window larger than the screen is refused, and the page cannot move this one", seen && shown.Count == 0 && window.Passes(0)
            && size == (window.Left, window.Top, window.ActualWidth, window.ActualHeight, window.WindowState), $"popup event {seen}, {Named(shown)}");
    }

    private async Task TallPopups()
    {
        Record("the engine's popups are watched, so that none stays over the origin", window.PopupsWatched);
        const string options = "Array.from({ length: 500 }, (_, i) => `<option>Row ${i}</option>`).join('')";
        // One at a time. Large text makes the list as tall as the engine allows.
        async Task All(bool low)
        {
            await Tall("a list of 500 options", low, $"'<select id=\"ridge-row\" style=\"width:100%;height:100%;font-size:32px\">' + {options} + '</select>'",
                () => ClickIn("ridge-row"));
            await Tall("the suggestions of a field", low, $"'<input id=\"ridge-row\" list=\"ridge-list\" style=\"width:100%;height:100%\"><datalist id=\"ridge-list\">' + {options} + '</datalist>'",
                async () =>
                {
                    if (await ClickIn("ridge-row") is { } why) return why;
                    await Task.Delay(700);
                    return Press(Down);
                });
            await Tall("a tooltip of 40 lines", low, "'<div id=\"ridge-row\" style=\"width:100%;height:100%;background:#444\" title=\"' + 'A line of synthetic text\\n'.repeat(40) + '\"></div>'",
                async () =>
                {
                    if (await Middle("ridge-row", window.View(0)!) is not { } at) return "the page did not say where the element is";
                    // The tooltip waits for a pointer that moved over the page and then rests.
                    return await PointAt(at.X - 3, at.Y) ?? await PointAt(at.X, at.Y);
                }, tooltip: true);
            await Tall("the bubble of a field that is not valid", low,
                "'<form><input id=\"ridge-field\" style=\"width:50%\"><button id=\"ridge-row\" style=\"width:40%\">Send</button></form>'",
                () => ClickIn("ridge-row"),
                """
                (() => {
                  const field = document.getElementById('ridge-field');
                  window.ridgeInvalid = 0;
                  field.setCustomValidity('A long synthetic sentence. '.repeat(40));
                  field.addEventListener('invalid', () => ridgeInvalid++);
                  return 'ready';
                })()
                """, "ridgeInvalid");
        }
        await All(low: false);
        await Low(() => All(low: true));
    }

    /// <summary>Open one of the engine's popups with the pointer, find its window and compare it with the origin.</summary>
    /// <param name="what">For the result.</param>
    /// <param name="low">At the page's bottom edge, not at its top.</param>
    /// <param name="html">A script expression that gives the markup. The element to open is "ridge-row".</param>
    /// <param name="open">Opens it. Returns why it could not be tried, or null.</param>
    /// <param name="then">A script to run after the markup is in the page.</param>
    /// <param name="tried">A count in the page that shows it was asked for, for one that may have no window.</param>
    /// <param name="tooltip">It comes when the pointer rests, so it can be asked for again.</param>
    private async Task Tall(string what, bool low, string html, Func<Task<string?>> open, string? then = null, string? tried = null, bool tooltip = false)
    {
        var name = $"{what} does not cover the origin, {(low ? "low on the screen" : "near the top of the page")}";
        // The pointer leaves the page first, or an old tooltip could be taken for the new one.
        var start = Place(Bar);
        SetCursorPos((int)start.X + 2, (int)start.Y + 2);
        if (!await Fresh()) { NotTested(name, "the page could not be loaded again"); return; }
        // Under the origin, so that a popup that reached that high would also be over it.
        var (origin, page) = (OriginPlace(), Place(window.View(0)!));
        var made = await Tell($$"""
            (() => {
              const box = document.createElement('div');
              box.style.cssText = `position:fixed;{{(low ? "bottom" : "top")}}:4px;width:300px;height:30px;left:${{{Math.Max(0, (int)(origin.X - page.X))}} / devicePixelRatio}px`;
              box.innerHTML = {{html}};
              document.body.append(box);
              return 'ready';
            })()
            """);
        if (made is null || (then is not null && await Tell(then) is null)) { NotTested(name, "the page did not take the test element"); return; }
        var before = Windows();
        if (await open() is { } why) { NotTested(name, why); return; }
        var (shown, came, over) = await Followed(before, 2500);
        // A tooltip can go again at once. Its pointer then moves a little and rests again.
        for (var more = 0; tooltip && shown.Count == 0 && more < 2; more++)
        {
            if (await open() is { } later) { NotTested(name, later); return; }
            var next = await Followed(before, 2500);
            (shown, came, over) = (next.Last, came || next.Came, Math.Max(over, next.Over));
        }
        var moment = $"over it for about {over} ms while it opened";
        if (shown.Count > 0)
        {
            var (covered, words) = Covering(shown);
            Record(name, !covered, $"{words}, {moment}");
        }
        else if (came) NotTested(name, $"its window came and went again within 0.7 s, {moment}");
        else if (tried is not null && await Tell(tried) is { } count and not "0")
            Observe($"{what}, {(low ? "low on the screen" : "near the top of the page")}: asked for {count} time(s) and no window of its own appeared, so it was drawn inside the page or not at all");
        else NotTested(name, "no window for it was found");
        Press(Escape, also: shown);
        await Task.Delay(300);
        await Dismiss(Since(before));
    }

    // 5. Keys

    /// <summary>
    /// Each of these screens is built the first time it is shown. That first time must put the focus into it and
    /// give it back to the page, like every later time.
    /// </summary>
    private async Task FirstOpenings()
    {
        await Tell(Area);
        Record("the welcome page does not open by itself, because nothing is saved", Shell.Surface == Surface.Page && Find<SettingsView>(window.Chrome, _ => true) is null);
        await First<Overlays>("the palette", (byte)'K', () => Shell.Overlay == Overlay.Palette);
        await First<SettingsView>("settings", 0xBC, () => Shell.Surface == Surface.Settings); // the comma key
        await First<LibraryView>("the history list", (byte)'H', () => Shell.Surface == Surface.History);
    }

    private async Task First<T>(string what, byte key, Func<bool> open) where T : FrameworkElement
    {
        var name = $"the first time {what} opens, the focus goes into it and Escape gives it back to the page";
        window.Select(0);
        await Until(() => OnlyShown(0));
        var unbuilt = Find<T>(window.Chrome, _ => true) is null;
        if ((await FocusPage() ?? await Chord(Control, key)) is { } why) { NotTested(name, why); return; }
        var opened = await Until(open, 3000);
        await Task.Delay(500);
        var inside = Find<T>(window.Chrome, _ => true) is { IsKeyboardFocusWithin: true };
        if (Press(Escape) is { } unsent) { NotTested(name, unsent); Shell.Leave(); return; }
        var back = await Until(() => !open() && OnlyShown(0), 3000);
        await Task.Delay(500);
        var held = await Tell("document.hasFocus()") == "true";
        var words = $"built now {unbuilt}, open {opened}, focus inside {inside}, page shown again {back}, focus in the page {held}";
        if (!unbuilt) NotTested(name, $"it had been opened before; {words}");
        else Record(name, opened && inside && back && held, words);
    }

    /// <summary>A command found in the palette by typing, as a person does it.</summary>
    private async Task<string?> Choose(string words, Func<bool> done)
    {
        window.Select(0);
        await Until(() => OnlyShown(0));
        if ((await FocusPage() ?? await Chord(Control, (byte)'K')) is { } why) return why;
        if (!await Until(() => Shell.Overlay == Overlay.Palette, 3000)) return "the palette did not open";
        await Task.Delay(500);
        foreach (var letter in words.ToUpperInvariant())
        {
            if (Press((byte)letter) is { } unsent) return unsent; // letters and the space have their own code as a key
            await Task.Delay(40);
        }
        await Task.Delay(500);
        if (Press(0x0D) is { } late) return late;
        await Until(done, 3000);
        await Task.Delay(500);
        return null;
    }

    private async Task HeldElsewhere()
    {
        await Tell(Area);
        const string region = "F6 held for a second in the address field moves one region, into the page";
        if ((await FocusPage() ?? await Chord(Control, (byte)'L')) is { } why) NotTested(region, why);
        else if (!await Until(() => Bar.IsKeyboardFocusWithin, 2000)) NotTested(region, "the address field did not get the focus");
        else if (await Hold(F6, 1000) is { } stopped) NotTested(region, stopped);
        else
        {
            await Task.Delay(500);
            var page = await Tell("document.hasFocus()") == "true";
            Record(region, page && !Bar.IsKeyboardFocusWithin, $"focus in the page {page}, on {Keyboard.FocusedElement?.GetType().Name ?? "nothing of the chrome"}");
        }

        const string leave = "Escape held for a second in settings closes them, and the page gets the focus but no Escape";
        if (!await Fresh()) { NotTested(leave, "the page could not be loaded again"); return; }
        await Tell(Area);
        if ((await FocusPage() ?? await Chord(Control, 0xBC)) is { } not) NotTested(leave, not);
        else if (!await Until(() => Shell.Surface == Surface.Settings, 3000)) NotTested(leave, "settings did not open");
        else
        {
            await Task.Delay(500);
            var before = await Tell("ridgeKeys");
            if (await Hold(Escape, 1000) is { } stopped) { NotTested(leave, stopped); return; }
            await Task.Delay(500);
            var (after, page) = (await Tell("ridgeKeys"), await Tell("document.hasFocus()") == "true");
            Record(leave, Shell.Surface == Surface.Page && OnlyShown(0) && page && before is not null && before == after,
                $"{Shell.Surface} shown, focus in the page {page}, keys the page counted {before ?? "unknown"} before and {after ?? "unknown"} after");
        }
    }

    private async Task PageWidths()
    {
        await Tell(Area);
        const string phone = "\"phone\" in the palette makes the page 390 wide, in the middle, under the origin and above its bar";
        const string full = "\"full width\" in the palette gives the page all its room again";
        var view = window.View(0)!;
        var wide = view.ActualWidth;
        ListBox? Widths() => Find<ListBox>(window.Chrome, l => l.IsVisible && Uia.AutomationProperties.GetName(l) == "Page width");
        try
        {
            if (await Choose("phone", () => Shell.PageWidth == 390) is { } why) { NotTested(phone, why); return; }
            await Until(() => OnlyShown(0) && Math.Abs(view.ActualWidth - 390) < 1);
            var inner = await Tell("innerWidth");
            var (page, room) = (Place(view), Place((FrameworkElement)window.Chrome.Stage));
            var centred = Math.Abs(page.X + page.Width / 2 - (room.X + room.Width / 2)) <= 2;
            var free = !Meets(page, OriginPlace()) && Widths() is { } bar && !Meets(page, Place(bar));
            Record(phone, wide > 400 && Math.Abs(view.ActualWidth - 390) < 1 && inner == "390" && centred && free && OriginIs(0),
                $"{view.ActualWidth:F0} wide, {wide:F0} before, the page says {inner ?? "nothing"}, in the middle {centred}, clear of the origin and the bar {free}");
            await Once("F6 in the page goes to the page widths under it", F6, 0, () => Widths()?.IsKeyboardFocusWithin == true,
                () => $"focus on {Keyboard.FocusedElement?.GetType().Name ?? "nothing"}");

            if (await Choose("full width", () => Shell.PageWidth == 0) is { } not) { NotTested(full, not); return; }
            await Until(() => OnlyShown(0) && Math.Abs(view.ActualWidth - wide) < 1);
            Record(full, Shell.PageWidth == 0 && Math.Abs(view.ActualWidth - wide) < 1, $"{view.ActualWidth:F0} wide, {wide:F0} at first");
        }
        finally
        {
            Shell.Page();
            if (Shell.WidthBar) Shell.Run("dev.bar"); // also gives the page its room back
        }
    }

    private async Task Welcome()
    {
        await Tell(Area);
        const string name = "\"introduction\" in the palette opens the welcome page, and its button gives the focus back to the page";
        if (await Choose("introduction", () => Shell.Surface == Surface.Settings) is { } why) { NotTested(name, why); return; }
        var section = Shell.Section;
        var heading = Find<TextBlock>(window.Chrome, t => t.IsVisible && t.Name == "Heading")?.Text;
        if (Find<Button>(window.Chrome, b => b.IsVisible && Uia.AutomationProperties.GetName(b) == "Start using Ridge") is not { } start)
        {
            Record(name, false, $"{Shell.Surface} shown, section {section}, no button to start");
            return;
        }
        start.BringIntoView();
        await Task.Delay(300);
        if (await Click(start) is { } unsent) { NotTested(name, unsent); return; }
        var back = await Until(() => Shell.Surface == Surface.Page && OnlyShown(0), 3000);
        await Task.Delay(500);
        var page = await Tell("document.hasFocus()") == "true";
        Record(name, section == "welcome" && heading == "Welcome" && back && page, $"heading {heading ?? "not found"}, page shown again {back}, focus in the page {page}");
    }

    private async Task KeysInThePage()
    {
        // Each starts where no effect, one and two would all look different.
        await Tell(Area);

        const string escape = "Escape in the page goes to the page, and the chrome does nothing";
        Shell.Run("view.focus"); // a message and a mode that the chrome could have ended
        await Task.Delay(500);
        if (await FocusPage() is { } why) NotTested(escape, why);
        else if (!Shell.Focus || Shell.Status.Length == 0) NotTested(escape, "the message and focus mode were not both on");
        else if (Press(Escape) is { } unsent) NotTested(escape, unsent);
        else
        {
            await Task.Delay(800);
            var keys = await Tell("ridgeKeys");
            Record(escape, keys == "1" && Shell.Status.Length > 0 && Shell.Focus,
                $"the page counted {keys ?? "an unknown number of"} key(s), message kept {Shell.Status.Length > 0}, focus mode kept {Shell.Focus}");
        }
        if (Shell.Focus) Shell.Run("view.focus");
        Shell.Say("");
        await Task.Delay(500);

        await Once("F6 in the page moves one region, to the tabs", F6, 0, () => Keyboard.FocusedElement is TabButton,
            () => $"focus on {Keyboard.FocusedElement?.GetType().Name ?? "nothing"}");

        var changes = 0;
        void Count(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(ShellModel.Overlay)) changes++; }
        Shell.PropertyChanged += Count;
        try
        {
            await Once("Ctrl+K in the page opens the palette once, and it stays open", (byte)'K', Control, () => changes == 1 && Shell.Overlay == Overlay.Palette,
                () => $"{changes} change(s), {Shell.Overlay} open");
            const string closing = "Escape with the palette open closes the palette and does nothing more";
            if (Shell.Overlay != Overlay.Palette) NotTested(closing, "the palette was not open");
            else
            {
                Shell.Say("A synthetic message"); // a second step would clear it
                changes = 0;
                if (Press(Escape) is { } unsent) NotTested(closing, unsent);
                else
                {
                    await Task.Delay(800);
                    Record(closing, changes == 1 && Shell.Overlay == Overlay.None && Shell.Status.Length > 0,
                        $"{changes} change(s), {Shell.Overlay} open, message kept {Shell.Status.Length > 0}");
                }
            }
        }
        finally { Shell.PropertyChanged -= Count; }
        Shell.Page();
        Shell.Say("");
        await Until(() => OnlyShown(0));

        var tabs = Shell.Session.Current.Tabs.Count;
        await Once("Ctrl+T in the page opens one tab", (byte)'T', Control, () => Shell.Session.Current.Tabs.Count == tabs + 1 && Shell.Tab.IsHome,
            () => $"{Shell.Session.Current.Tabs.Count - tabs} more tab(s)");
        window.Select(0);
        await Until(() => OnlyShown(0));

        const string held = "Ctrl+T held down in the page for a second opens one tab";
        tabs = Shell.Session.Current.Tabs.Count;
        // Whether the engine's keys are marked as repeats, and whether the release of a key reaches the window.
        var (marked, plain, released) = (0, 0, 0);
        void Pressed(object sender, KeyEventArgs e) { if (e.Key == Key.T) { if (e.IsRepeat) marked++; else plain++; } }
        void Released(object sender, KeyEventArgs e) { if (e.Key == Key.T) released++; }
        window.AddHandler(Keyboard.PreviewKeyDownEvent, (KeyEventHandler)Pressed, handledEventsToo: true);
        window.AddHandler(Keyboard.PreviewKeyUpEvent, (KeyEventHandler)Released, handledEventsToo: true);
        if ((await FocusPage() ?? await Hold((byte)'T', 1000, Control)) is { } stopped) NotTested(held, stopped);
        else
        {
            await Task.Delay(500);
            Record(held, Shell.Session.Current.Tabs.Count == tabs + 1, $"{Shell.Session.Current.Tabs.Count - tabs} more tab(s)");
        }
        window.RemoveHandler(Keyboard.PreviewKeyDownEvent, (KeyEventHandler)Pressed);
        window.RemoveHandler(Keyboard.PreviewKeyUpEvent, (KeyEventHandler)Released);
        Observe($"T while held: {plain} not marked as a repeat, {marked} marked, {released} release(s) seen by the window");

        // Two real presses close together: the guard against a held key must not swallow the second.
        const string twice = "Ctrl+T pressed twice within a second in a page opens two tabs";
        window.Select(0);
        await Until(() => OnlyShown(0));
        tabs = Shell.Session.Current.Tabs.Count;
        if (await FocusPage() is { } unready) NotTested(twice, unready);
        else
        {
            var between = Stopwatch.StartNew();
            var failed = await Chord(Control, (byte)'T');
            // As a person does: the second press does not wait for the first tab, so it can reach the page or the chrome.
            await Task.Delay(180);
            var gap = between.ElapsedMilliseconds;
            failed ??= await Chord(Control, (byte)'T');
            await Task.Delay(1000);
            if (failed is not null) NotTested(twice, failed);
            else if (gap >= 1000) NotTested(twice, $"the second press came after {gap} ms");
            else Record(twice, Shell.Session.Current.Tabs.Count == tabs + 2, $"{Shell.Session.Current.Tabs.Count - tabs} more tab(s), {gap} ms between the presses");
        }

        // Three spare tabs and the middle one closed: a second effect would close another spare, not a tab the later rows need.
        const string close = "Ctrl+W in the page closes that tab and no other";
        window.Select(0);
        List<Tab> spare = [];
        for (var i = 0; i < 3; i++)
        {
            Shell.OpenIn(Fixtures.Tabs[0].Page, "Spare");
            spare.Add(Shell.Tab);
            await Until(() => Shell.Tab.State == PageState.Ready, 5000);
        }
        Shell.Pick(spare[1]);
        var ready = spare.Distinct().Count() == 3 && await Until(() => Pages(spare[1])?.Visibility == Visibility.Visible, 5000);
        if (!ready || Pages(spare[1]) is not { } view) { NotTested(close, "the spare tabs did not open"); return; }
        await Tell(Area, view.CoreWebView2);
        tabs = Shell.Session.Current.Tabs.Count;
        if ((await FocusPage(view) ?? await Chord(Control, (byte)'W')) is { } not) { NotTested(close, not); return; }
        await Task.Delay(1000);
        Record(close, Shell.Session.Current.Tabs.Count == tabs - 1 && Shell.Session.Find(spare[1].Id) is null,
            $"{tabs - Shell.Session.Current.Tabs.Count} of {tabs} tab(s) closed");
    }

    /// <summary>Hold a key down as a person does: the keyboard sends it again about 30 times a second.</summary>
    private async Task<string?> Hold(byte key, int milliseconds, byte held = 0)
    {
        if (Unsendable() is { } why) return why;
        if (held != 0) Send(held, up: false);
        try
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < milliseconds; await Task.Delay(33))
            {
                if (Unsendable() is { } lost) return lost;
                Send(key, up: false);
            }
        }
        finally
        {
            Send(key, up: true);
            if (held != 0) Send(held, up: true);
        }
        return null;
    }

    private async Task Typing()
    {
        await Tell("""
            (() => {
              const field = document.createElement('textarea');
              field.id = 'ridge-row';
              field.spellcheck = false;
              field.style.cssText = 'position:fixed;inset:0;width:100%;height:100%';
              document.body.append(field);
              return 'ready';
            })()
            """);
        await TypeWhile("typing in a page is complete while that page's title changes", 0);
        await TypeWhile("typing in a page is complete while a background tab's title changes", 1);
    }

    /// <summary>About 8 s of real typing in the first page, while a tab gets another title every 200 ms.</summary>
    private async Task TypeWhile(string name, int titled)
    {
        var page = window.View(titled)!.CoreWebView2;
        var title = await Tell("document.title", page) ?? "";
        await Tell("(() => { document.getElementById('ridge-row').value = ''; return 'ready'; })()");
        if (await FocusPage() is { } why) { NotTested(name, why); return; }
        var changes = 0;
        void Count(object? sender, System.ComponentModel.PropertyChangedEventArgs e) { if (e.PropertyName == nameof(Tab.Title)) changes++; }
        window.First[titled].PropertyChanged += Count;
        var sent = new System.Text.StringBuilder();
        string? stopped = null;
        try
        {
            var next = 0L;
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < 8000 && stopped is null; await Task.Delay(45))
            {
                // From here, not by a timer of the page: the engine slows the timers of a hidden page down.
                if (clock.ElapsedMilliseconds >= next)
                {
                    next += 200;
                    _ = Tell($"document.title = 'Title {next}'", page);
                }
                var letter = sent.Length % 26;
                stopped = Press((byte)('A' + letter));
                if (stopped is null) sent.Append((char)('a' + letter));
            }
            await Task.Delay(500);
        }
        finally
        {
            window.First[titled].PropertyChanged -= Count;
            await Tell($"document.title = {JsonSerializer.Serialize(title)}", page);
        }
        if (stopped is not null) { NotTested(name, stopped); return; }
        if (changes < 20) { NotTested(name, $"the tab's title changed only {changes} time(s)"); return; }
        var arrived = await Tell("document.getElementById('ridge-row').value");
        Record(name, string.Equals(arrived, sent.ToString(), StringComparison.OrdinalIgnoreCase),
            $"{arrived?.Length ?? 0} of {sent.Length} characters, {changes} title changes, focus still in the page {await Tell("document.hasFocus()") == "true"}");
    }

    private async Task HeldEnter()
    {
        const string name = "Enter held down in the address field for 2 s leaves the tab open";
        var tabs = Shell.Session.Current.Tabs.Count;
        // A real click first, so that this window is in front.
        await Tell(Area);
        if (await FocusPage() is { } why) { NotTested(name, why); return; }
        Shell.Run("go.address");
        if (!await Until(() => Keyboard.FocusedElement is TextBox, 2000)) { NotTested(name, "the address field did not get the focus"); return; }
        if (await Hold(0x0D, 2000) is { } stopped) { NotTested(name, stopped); return; }
        var back = await Until(() => OnlyShown(0) && OriginIs(0));
        // Loaded again, so what this row put in the page is gone. Otherwise Enter never did anything.
        if (back && !await UntilPage("typeof ridgeKeys", said => said == "undefined", 3000)) { NotTested(name, "Enter did not open the address"); return; }
        Record(name, back && Shell.Session.Current.Tabs.Count == tabs && Shell.Session.Find(window.First[0].Id) is not null,
            $"{Shell.Session.Current.Tabs.Count - tabs} more tab(s), the same site shown {back}");
    }

    // Two pages at once

    private async Task SplitView()
    {
        const string both = "in a split view both pages show, apart from each other and from the origin";
        const string enter = "a click into the second page makes it the open tab, with its own origin";
        if (Shell.WhyNot("split.open") is { } closed) { NotTested(both, closed); NotTested(enter, closed); return; }
        var (one, two) = (window.First[0], window.First[1]);
        Shell.Beside(two);
        var shown = await Until(() => Shell.Split && window.View(0)?.Visibility == Visibility.Visible && window.View(1)?.Visibility == Visibility.Visible
            && window.Passes(0) && window.Passes(1));
        await Task.Delay(500); // laid out by now
        if (!Shell.Split) { Record(both, false, "the split view did not open"); NotTested(enter, "the split view did not open"); return; }
        var (left, right, origin) = (Place(window.View(0)!), Place(window.View(1)!), OriginPlace());
        Record(both, shown && left is { Width: > 100, Height: > 100 } && right is { Width: > 100, Height: > 100 }
            && !Meets(left, right) && !Meets(left, origin) && !Meets(right, origin) && Shell.Tab == one && OriginIs(0),
            $"both visible {shown}, {left.Width:F0}x{left.Height:F0} and {right.Width:F0}x{right.Height:F0}, overlap {Meets(left, right)}, "
            + $"over the origin {Meets(left, origin) || Meets(right, origin)}, the first is the open tab {Shell.Tab == one}");
        var second = window.View(1)!.CoreWebView2;
        if (!isolated) NotTested(enter, "no real clicks on a desktop in use");
        // A plain area, so that the click presses nothing of the page.
        else if (await Tell(Area, second) is null) NotTested(enter, "the second page did not take the test element");
        else if (await ClickIn("ridge-row", window.View(1)) is { } why) NotTested(enter, why);
        else
        {
            var entered = await Until(() => Shell.Tab == two && OriginIs(1), 3000);
            Record(enter, entered && Shell.Split && window.View(0)!.Visibility == Visibility.Visible,
                $"open tab changed {Shell.Tab == two}, its origin named {OriginIs(1)}, still two pages {Shell.Split}");
        }
        await Tell("document.getElementById('ridge-row')?.remove()", second);
        var at = Shell.Tab == two ? 1 : 0;
        Shell.Run("split.end");
        Record("leaving the split view shows the open tab alone", await Until(() => !Shell.Split && OnlyShown(at) && OriginIs(at), 4000));
    }

    /// <summary>One key with the focus in the first page, and what it did a second later.</summary>
    private async Task Once(string name, byte key, byte held, Func<bool> right, Func<string> detail)
    {
        if ((await FocusPage() ?? (held == 0 ? Press(key) : await Chord(held, key))) is { } why) { NotTested(name, why); return; }
        // Longer than a held or repeated key would need to undo it.
        await Task.Delay(1000);
        Record(name, right(), detail());
    }

    private async Task TabOrder()
    {
        const string stops = "every stop of the Tab key in the chrome is visible and has a name";
        const string through = "the Tab key goes into the page, out of it and round to the start";
        await Tell(Area);
        await Tell("""
            (() => {
              for (const word of ['One', 'Two']) {
                const button = document.createElement('button');
                button.textContent = word;
                button.style.position = 'relative';
                document.body.append(button);
              }
              return 'ready';
            })()
            """);
        if ((await FocusPage() ?? Press(F6)) is { } why) { NotTested(stops, why); NotTested(through, why); return; }
        await Task.Delay(500);
        var first = Keyboard.FocusedElement;
        if (first is null or WebView2) { NotTested(stops, "F6 did not leave the page"); NotTested(through, "F6 did not leave the page"); return; }

        var (count, inside, entered, left, round) = (0, false, false, false, false);
        List<string> bad = [];
        for (var i = 0; i < 100 && !round; i++)
        {
            if (Press(Tabulator) is { } stopped) { NotTested(stops, stopped); NotTested(through, stopped); return; }
            await Task.Delay(150);
            var at = Keyboard.FocusedElement;
            // In the page the engine's own window has the focus, so the page is asked as well.
            if (at is WebView2 || await Tell("document.hasFocus()") == "true") { (inside, entered) = (true, true); continue; }
            left |= inside;
            inside = false;
            round = ReferenceEquals(at, first);
            count++;
            var name = at is UIElement part ? UIElementAutomationPeer.CreatePeerForElement(part)?.GetName() : null;
            // The kind of control and its name in the markup only, not what it says.
            if (at is not FrameworkElement { IsVisible: true, IsEnabled: true, Focusable: true, ActualWidth: > 0, ActualHeight: > 0 } || string.IsNullOrWhiteSpace(name))
                bad.Add(at is FrameworkElement odd ? $"{odd.GetType().Name} {odd.Name}".Trim() : "nothing");
        }
        Record(stops, count > 1 && bad.Count == 0, $"{count} stop(s){(bad.Count > 0 ? $", not right: {string.Join(", ", bad.Distinct())}" : "")}");
        Record(through, entered && left && round, $"in {entered}, out {left}, round {round}");
    }

    // 6. What a screen reader is given. No sound is checked, and no person listened.

    private sealed record Walk(int Elements, int Stops, List<string> Unnamed, List<string> Untyped, List<string> Selected, string? Origin, int Outside, bool Whole);

    /// <summary>Client calls wait for the interface thread, so they run on another one, and never without a limit.</summary>
    private static async Task<T> Apart<T>(Func<T> what, int seconds)
    {
        var work = Task.Run(what);
        if (await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(seconds))) == work) return await work;
        _ = work.ContinueWith(late => late.Exception, TaskContinuationOptions.OnlyOnFaulted);
        throw new TimeoutException();
    }

    private static Walk Through(IntPtr handle)
    {
        var (elements, stops, outside) = (0, 0, 0);
        List<string> unnamed = [], untyped = [], selected = [];
        string? origin = null;
        var walker = Uia.TreeWalker.ControlViewWalker;
        var waiting = new Stack<Uia.AutomationElement>([Uia.AutomationElement.FromHandle(handle)]);
        var clock = Stopwatch.StartNew();
        while (waiting.Count > 0 && elements < 3000 && clock.Elapsed < TimeSpan.FromSeconds(50))
        {
            var element = waiting.Pop();
            try
            {
                var facts = element.Current;
                // The page's own tree belongs to the engine and holds the page's text.
                if (facts.ProcessId != Environment.ProcessId) { outside++; continue; }
                elements++;
                var label = $"{facts.ClassName} {facts.AutomationId}".Trim();
                if (facts.IsKeyboardFocusable)
                {
                    stops++;
                    if (string.IsNullOrWhiteSpace(facts.Name)) unnamed.Add(label);
                    if (facts.ControlType is null || facts.ControlType == Uia.ControlType.Custom) untyped.Add(label);
                }
                if (facts.AutomationId == "origin") origin = facts.Name;
                if (facts.ControlType == Uia.ControlType.TabItem && element.TryGetCurrentPattern(Uia.SelectionItemPattern.Pattern, out var pattern)
                    && ((Uia.SelectionItemPattern)pattern).Current.IsSelected) selected.Add(facts.Name);
                for (var child = walker.GetFirstChild(element); child is not null; child = walker.GetNextSibling(child)) waiting.Push(child);
            }
            catch (Uia.ElementNotAvailableException) { } // gone while it was read
        }
        return new(elements, stops, unnamed, untyped, selected, origin, outside, waiting.Count == 0);
    }

    private async Task Tree()
    {
        var handle = Main;
        var walk = await Apart(() => Through(handle), 60);
        static string List(List<string> labels) => labels.Count == 0 ? "" : $": {string.Join(", ", labels.Distinct().Take(12))}";
        Record("every element that takes the keyboard has a name", walk.Whole && walk.Stops > 0 && walk.Unnamed.Count == 0,
            $"{walk.Stops} of {walk.Elements} elements take it, {walk.Unnamed.Count} without a name{List(walk.Unnamed)}; whole tree read {walk.Whole}; {walk.Outside} part(s) of the page not read; {Automated}");
        Record("every element that takes the keyboard has a control type", walk.Whole && walk.Stops > 0 && walk.Untyped.Count == 0,
            $"{walk.Untyped.Count} without one{List(walk.Untyped)}; {Automated}");
        Record("the open tab, and no other, says that it is selected", walk.Selected.Count == 1 && walk.Selected[0] == window.First[0].Spoken,
            $"{walk.Selected.Count} selected; {Automated}");
        Record("the origin has the name that the window shows", walk.Origin is not null && walk.Origin == OriginLine() && OriginIs(0), Automated);
    }

    private sealed record Heard(long At, string Kind, string Who, string What);

    private async Task Events()
    {
        const string name = "ten tab switches are told once each and then nothing more";
        var handle = Main;
        // First, so that every element has been given to a client: the tabs tell only clients that know them.
        await Apart(() => Through(handle), 60);
        var heard = new ConcurrentQueue<Heard>();
        var clock = Stopwatch.StartNew();
        var spoken = 0;
        // How often a tab really became the open one, to compare with what the listener heard.
        var turned = 0;
        void Turned(object? sender, EventArgs e) { if (sender is TabButton { IsCurrent: true }) turned++; }
        var current = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TabButton.IsCurrentProperty, typeof(TabButton));
        var buttons = window.First.Select(tab => Find<TabButton>(window.Chrome, b => ReferenceEquals(b.DataContext, tab))).OfType<TabButton>().ToList();
        foreach (var button in buttons) current.AddValueChanged(button, Turned);
        void Announced(string text) => spoken++;

        void Hear(string kind, object sender, string what)
        {
            try
            {
                var element = (Uia.AutomationElement)sender;
                // Focus events come from the whole desktop.
                if (element.Current.ProcessId == Environment.ProcessId) heard.Enqueue(new(clock.ElapsedMilliseconds, kind, string.Join(".", element.GetRuntimeId()), what));
            }
            catch (Uia.ElementNotAvailableException) { }
        }

        var notifications = await Apart(() =>
        {
            var root = Uia.AutomationElement.FromHandle(handle);
            Uia.Automation.AddAutomationEventHandler(Uia.SelectionItemPattern.ElementSelectedEvent, root, Uia.TreeScope.Subtree, (s, _) => Hear("selected", s, ""));
            Uia.Automation.AddAutomationPropertyChangedEventHandler(root, Uia.TreeScope.Subtree, (s, e) => Hear("name", s, e.NewValue as string ?? ""), Uia.AutomationElement.NameProperty);
            Uia.Automation.AddAutomationFocusChangedEventHandler((s, _) => Hear("focus", s, ""));
            try
            {
                Uia.Automation.AddAutomationEventHandler(Uia.AutomationElement.NotificationEvent, root, Uia.TreeScope.Subtree,
                    (s, e) => Hear("notification", s, (e as Uia.NotificationEventArgs)?.DisplayString ?? ""));
                return true;
            }
            catch (ArgumentException) { return false; } // this client cannot listen for them
        }, 30);
        Shell.Announced += Announced;
        try
        {
            await Task.Delay(1500);
            heard.Clear();
            spoken = 0;
            turned = 0;
            List<long> starts = [];
            for (var i = 1; i <= 10; i++)
            {
                var tab = i % 2;
                starts.Add(clock.ElapsedMilliseconds);
                // A real click where that is allowed, since the owner heard it after a click.
                if (isolated)
                {
                    if (Find<TabButton>(window.Chrome, b => ReferenceEquals(b.DataContext, window.First[tab])) is not { } button) { NotTested(name, "a tab has no button"); return; }
                    if (await Click(button) is { } why) { NotTested(name, $"{why}; {Automated}"); return; }
                }
                else window.Select(tab);
                if (!await Until(() => OnlyShown(tab))) { NotTested(name, "a tab was not shown after it was chosen"); return; }
                await Task.Delay(800);
            }
            var end = clock.ElapsedMilliseconds;
            await Task.Delay(4000);

            var all = heard.ToList();
            var late = all.Count(h => h.At >= end);
            int Of(string kind) => all.Count(h => h.Kind == kind);
            var selections = Of("selected");
            // A listener in this process can hear every event more than once. The one place that tells a selection does so
            // once for each change, so the changes show how many copies arrive. The same number must hold for all events.
            var copies = turned > 0 && selections % turned == 0 ? Math.Max(1, selections / turned) : 1;
            // The same element telling the same thing again during one switch, copies aside.
            var again = all.Where(h => h.At < end).GroupBy(h => (Switch: starts.FindLastIndex(s => s <= h.At), h.Kind, h.Who, h.What))
                .Where(g => g.Count() != copies).ToList();
            var counts = $"{turned} real change(s) of the open tab, each event heard {copies} time(s); {selections} selected, {Of("name")} name, {Of("focus")} focus and {(notifications ? $"{Of("notification")}" : "uncounted")} notification event(s), "
                + $"{spoken} message(s) from the application; {again.Count} repeated during a switch{(again.Count > 0 ? $" ({string.Join(", ", again.Select(g => g.Key.Kind).Distinct())})" : "")}, "
                + $"{late} in the 4 s after the last; {(isolated ? "real clicks" : "no real clicks")}; {Automated}";
            if (buttons.Count < 2 || turned == 0 || selections == 0) NotTested(name, $"fewer than one selection event for each switch arrived: {counts}");
            else Record(name, turned == 10 && selections == 10 * copies && again.Count == 0 && late == 0, counts);
            var first = all.Where(h => h.At >= starts[0] && h.At < starts[1]).GroupBy(h => (h.Kind, h.Who, h.What)).Select(g => $"{g.Key.Kind} {g.Key.What} x{g.Count()}");
            Observe($"the events of the first switch: {string.Join("; ", first)}");
        }
        finally
        {
            Shell.Announced -= Announced;
            foreach (var button in buttons) current.RemoveValueChanged(button, Turned);
            await Apart(() => { Uia.Automation.RemoveAllEventHandlers(); return true; }, 30);
        }
    }

    // 7. The application's own overlays

    private async Task OverOrigin()
    {
        await Flyouts("");
        await Low(() => Flyouts(", low on the screen"));

        Shell.Run("view.palette");
        await Task.Delay(500);
        var finder = Find<Overlays>(window.Chrome, _ => true) is { } over ? Find<Border>(over, b => b.Name == "Finder") : null;
        if (Shell.Overlay != Overlay.Palette || finder is not { IsVisible: true, ActualHeight: > 0 }) NotTested("the palette does not cover the origin", "it did not open");
        else Record("the palette does not cover the origin", !Meets(Place(finder), OriginPlace()) && OriginIs(0),
            $"top edge {Place(finder).Top - OriginPlace().Bottom:F0} px from the origin's bottom edge");
        Shell.Leave();
    }

    private async Task Flyouts(string where)
    {
        foreach (var (what, called) in new[]
        {
            ("the site panel", ""), ("the site permissions panel", "Site permissions"), ("the save menu", "Save this page"), ("the workspace menu", window.Shell.Session.Current.Spoken),
        })
        {
            var button = called.Length == 0 ? OriginButton() : Find<Button>(window.Chrome, b => b.IsVisible && Uia.AutomationProperties.GetName(b) == called);
            await Flyout($"{what} does not cover the origin{where}", () =>
            {
                if (button is null) return Task.FromResult<string?>("its button is not shown");
                button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                return Task.FromResult<string?>(null);
            });
        }
        if (!isolated) return;
        await Flyout($"a tab's menu does not cover the origin{where}", async () =>
        {
            if (Find<TabButton>(window.Chrome, b => ReferenceEquals(b.DataContext, window.First[0])) is not { } tab) return "the tab has no button";
            if (await Click(tab) is { } why) return why;
            await Task.Delay(300);
            tab.Focus();
            return await Chord(Shift, F10);
        });
    }

    private async Task Flyout(string name, Func<Task<string?>> open)
    {
        var before = Windows();
        if (await open() is { } why) { NotTested(name, why); return; }
        // The pointer may rest on a button whose own tooltip opens too. That is not what was asked for.
        List<Opened> shown = [.. (await Appeared(before, 3000)).Where(w => HwndSource.FromHwnd(w.Handle)?.RootVisual is not { } root || Find<ToolTip>(root, _ => true) is null)];
        if (shown.Count == 0) NotTested(name, "it did not open");
        else
        {
            var (covered, words) = Covering(shown);
            Record(name, !covered && OriginIs(0), words);
        }
        CloseFlyouts();
        await Until(() => AllGone(shown), 3000);
    }

    /// <summary>Menus and panels are windows of their own, so each is looked for in every window of this thread.</summary>
    private void CloseFlyouts()
    {
        if (Find<Popup>(window.Chrome, p => p.IsOpen) is { } panel) panel.IsOpen = false;
        foreach (var root in PresentationSource.CurrentSources.OfType<HwndSource>().Select(s => s.RootVisual).OfType<DependencyObject>().ToList())
            if (Find<ContextMenu>(root, m => m.IsOpen) is { } menu) menu.IsOpen = false;
    }

    // Windows

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetTopWindow(IntPtr parent);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetWindow(IntPtr window, uint which);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowVisible(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsWindowEnabled(IntPtr window);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowRect(IntPtr window, out Edges edges);

    [LibraryImport("user32.dll", EntryPoint = "GetClassNameW")]
    private static unsafe partial int GetClassName(IntPtr window, char* name, int size);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PostMessage(IntPtr window, uint message, nint first, nint second);

    [LibraryImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static partial uint MapVirtualKey(uint key, uint how);

    [LibraryImport("user32.dll", EntryPoint = "keybd_event")]
    private static partial void KeyEvent(byte key, byte scan, uint flags, nuint extra);
}
