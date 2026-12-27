// Rows for what the window can do since the chrome and the engine are one program. They run after the
// first page was moved to a refused address and the second page's process was ended.
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using Ridge.Experience;
using Ridge.Shell.Policy;

namespace Ridge.Shell.Live;

internal sealed partial class Checks
{
    private ShellModel Shell => window.Shell;

    /// <summary>The tab is open, its page is on screen, and nothing else is.</summary>
    private bool OnlyShown(int tab) => Shell.Tab == window.First[tab] && window.Passes(tab)
        && window.View(tab)!.Visibility == Visibility.Visible
        && Enumerable.Range(0, window.First.Count).All(i => i == tab || window.View(i)?.Visibility != Visibility.Visible);

    private async Task Integrated()
    {
        await Recovery();
        await FocusInPage();
        await Acceptance();
        await History();
        await Addresses();
        await Overlays();
        await SwitchingWhileLoading();
        await Stopping();
        await Unloads();
        await AllClosed();
    }

    private async Task Recovery()
    {
        window.Select(1);
        await Task.Delay(1500);
        var waited = !window.Passes(1) && window.First[1].State == PageState.Failed;
        var old = window.View(1);
        Shell.Run("go.reload");
        var back = await Until(() => OnlyShown(1), 20_000);
        Record("a stopped page stays stopped until asked, then gets a new view", waited && back
            && !ReferenceEquals(old, window.View(1)) && OriginIs(1), $"waited {waited}, back {back}");
        var settings = back ? View(1).Settings : null;
        Record("the new view has every rule again", settings is { AreDevToolsEnabled: false, IsWebMessageEnabled: false, AreHostObjectsAllowed: false }
            && await RefusedIn(1, "location.href='https://example.invalid/'", Denied.Navigation));
        window.Select(0);
        Shell.Run("go.reload");
        Record("a blocked page can be opened again", await Until(() => OnlyShown(0) && OriginIs(0)));
    }

    /// <summary>Not a rule: what WPF says about the focus while a page has it, for the keyboard work.</summary>
    private async Task FocusInPage()
    {
        if (!Isolated("the focus inside a page")) return;
        var view = window.View(0)!;
        var missed = await Click(view);
        foreach (var wait in new[] { 300, 1000 })
        {
            await Task.Delay(wait);
            Console.WriteLine($"OBSERVED focus in the page after a click{(missed is null ? "" : ", which missed")}: "
                + $"FocusedElement {System.Windows.Input.Keyboard.FocusedElement?.GetType().Name ?? "null"}, IsFocused {view.IsFocused}, "
                + $"within {view.IsKeyboardFocusWithin}, page {await Ask("String(document.hasFocus())")}");
        }
    }

    private async Task<bool> RefusedIn(int tab, string script, Denied kind)
    {
        refused.Clear();
        await View(tab).ExecuteScriptAsync(script);
        return await Until(() => refused.Contains((tab, kind))) && window.Passes(tab);
    }

    private async Task History()
    {
        var (first, second) = (Fixtures.Tabs[0].Page, Fixtures.Tabs[0].More[0]);
        bool At(string page) => OnlyShown(0) && View(0).Source == page && Shell.Tab.Address == page && OriginIs(0);
        // As a click: the engine leaves out of the history an entry that no person asked for.
        await Act($"location.href='{second}'");
        var moved = await Until(() => At(second) && Shell.Tab.CanGoBack);
        Shell.Run("go.back");
        var back = await Until(() => At(first) && Shell.Tab.CanGoForward);
        Shell.Run("go.forward");
        var forward = await Until(() => At(second));
        Record("back and forward move between a site's own pages", moved && back && forward,
            $"moved {moved}, back {back}, forward {forward}");
        Shell.Run("go.reload");
        await Task.Delay(300);
        Record("reload keeps the page and its place", await Until(() => At(second) && Shell.Tab.CanGoBack));
    }

    private async Task Addresses()
    {
        var source = View(0).Source;
        var gone = Shell.Go("example.com");
        await Task.Delay(500);
        Record("an ordinary website is refused in the address field", !gone && Shell.Alert && Shell.Status.Length > 0
            && View(0).Source == source && OnlyShown(0));
        window.Select(1);
        await Until(() => OnlyShown(1));
        var old = window.View(1);
        Shell.Go(Fixtures.Tabs[0].Host);
        var other = await Until(() => OnlyShown(1) && OriginLine().EndsWith(Fixtures.Tabs[0].Host, StringComparison.Ordinal), 20_000);
        Record("another site in the same tab gets a new view", other && !ReferenceEquals(old, window.View(1)));
        Shell.Go(Fixtures.Tabs[1].Host);
        await Until(() => OnlyShown(1) && OriginIs(1), 20_000);
    }

    private async Task Overlays()
    {
        window.Select(0);
        await Until(() => OnlyShown(0));
        var kept = true;
        foreach (var command in new[] { "view.palette", "tab.search", "workspace.new" })
        {
            Shell.Run(command);
            await Task.Delay(300);
            kept &= Shell.Overlay != Overlay.None && OriginIs(0) && window.View(0)!.Visibility == Visibility.Hidden && window.Passes(0);
            Shell.Leave();
            await Task.Delay(200);
            kept &= OnlyShown(0);
        }
        Record("under a dialog the page is hidden and its origin stays in view", kept);
        Shell.Run("view.settings");
        await Task.Delay(300);
        var covered = window.View(0)!.Visibility == Visibility.Hidden && OriginLine().Length == 0;
        Record("settings hide the page and never show its origin as theirs", covered);
        Record("the open tab does not sleep behind settings", !await window.Sleep(0) && !View(0).IsSuspended);
        Shell.Leave();
    }

    private async Task SwitchingWhileLoading()
    {
        var right = true;
        for (var i = 0; i < 20; i++)
        {
            window.Select(0);
            Shell.Run("go.reload");
            window.Select(1);
            Shell.Run("go.reload");
            if (i % 3 == 0) window.Select(0);
            await Task.Delay(15 * (i % 5));
            // At no moment may the other page be on screen, or the origin name the other site.
            var (at, line) = (window.First[0] == Shell.Tab ? 0 : 1, OriginLine());
            right &= window.View(1 - at)!.Visibility == Visibility.Hidden && !line.Contains(Fixtures.Tabs[1 - at].Host);
        }
        window.Select(1);
        var one = await Until(() => OnlyShown(1) && OriginIs(1));
        window.Select(0);
        var two = await Until(() => OnlyShown(0) && OriginIs(0));
        Record("switching during a load never shows the wrong page or origin", right && one && two, $"during {right}, after {one} and {two}");
    }

    private async Task Stopping()
    {
        Shell.OpenIn(Fixtures.Tabs[1].Page, "Stopped");
        var tab = Shell.Tab;
        var loading = tab.Loading;
        Shell.Run("go.stop");
        await Task.Delay(4000); // long enough for the load to have finished by itself
        var stopped = tab.State == PageState.Failed && Pages(tab)?.Visibility != Visibility.Visible;
        Shell.Run("go.reload");
        var back = await Until(() => tab.State == PageState.Ready && Pages(tab)?.Visibility == Visibility.Visible, 20_000);
        Record("a stopped load shows nothing until it is asked for again", loading && stopped && back,
            $"loading {loading}, stopped {stopped}, back {back}");
        Shell.Close(tab);
        Record("closing a tab removes its view", window.Pages.View(tab.Id) is null);
        // Closed while its view is starting, with another page open: nothing of it may be left to wait for.
        for (var i = 0; i < 3; i++)
        {
            Shell.OpenIn(Fixtures.Tabs[1].Page, "Closed early");
            var early = Shell.Tab;
            await Task.Delay(i * 40);
            Shell.Close(early);
        }
        await Task.Delay(3000);
        window.Select(0);
        Record("closing a tab that is starting leaves the rest working", await Until(() => OnlyShown(0) && OriginIs(0)) && window.ExitCode == Program.Ok);
    }

    private Microsoft.Web.WebView2.Wpf.WebView2? Pages(Tab tab) => window.Pages.View(tab.Id);

    private async Task Unloads()
    {
        // The first tab has a history by now, so it must stay. The second was opened afresh.
        window.Select(1);
        await Until(() => OnlyShown(1));
        Record("the open page is not unloaded", window.Unload(1) == Kept.OnScreen);
        Record("a page with a history is not unloaded", window.Unload(0) == Kept.NotKnownSafe && window.View(0) is not null, $"{window.Unload(0)}");
        window.Select(0);
        await Until(() => OnlyShown(0));
        var kept = window.Unload(1);
        var away = window.View(1) is null && window.First[1].Suspended;
        window.Select(1);
        Record("an unloaded page is loaded again when chosen", kept is null && away && await Until(() => OnlyShown(1) && OriginIs(1), 20_000),
            $"kept {kept?.ToString() ?? "no"}, away {away}");
    }

    /// <summary>With no page left the browser process ends by itself. A page opened later starts another.</summary>
    private async Task AllClosed()
    {
        var browser = (int)View(1).BrowserProcessId;
        foreach (var tab in Shell.Session.Workspaces.SelectMany(w => w.Tabs).ToList()) Shell.Close(tab);
        var ended = await Until(() => Gone(browser), 15_000);
        Shell.Go(Fixtures.Tabs[0].Host);
        var again = await Until(() => Shell.Tab.State == PageState.Ready && Pages(Shell.Tab)?.Visibility == Visibility.Visible, 30_000);
        Record("a page opens after every page was closed", ended && again, $"browser ended {ended}, opened again {again}");
    }
}
