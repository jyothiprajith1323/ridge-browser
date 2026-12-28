using Ridge.Shell.Policy;

namespace Ridge.Shell.Tests;

/// <summary>Tabs without a browser: each case plays the host and reports what an engine would.</summary>
internal static class LifecycleCases
{
    public static readonly string[] Expected =
    [
        "only packaged pages are allowed", "no looser policy can be made", "a new tab starts nothing until selected",
        "a tab that is not packaged never starts", "a loaded tab shows its own origin", "at most one tab is visible",
        "rapid switching starts each view once", "closing twice does nothing more", "a tab closed while loading stays gone",
        "a stale view cannot speak for a restarted tab", "a superseded load is ignored", "a failed load waits for a person",
        "a failed process waits for a person", "a stopped engine stays stopped", "navigate leaves a refused page alone",
        "back, forward and reload cannot bypass the policy", "a refused redirect ends the load",
        "a source that moves away is hidden", "a stopped load stays hidden", "only a hidden idle loaded tab is suspended",
        "a resumed tab passes every rule again", "a discarded tab passes every rule again",
        "a failed tab is not discarded", "refusals carry a fixed kind", "events see the final state",
        "a popup over the origin moves down to the page",
    ];

    private const string Elsewhere = "https://example.org/";
    private static readonly string Page = Fixtures.Tabs[0].Page;
    private static readonly ProfileContext Profile = new(new Guid(1, 0, 0, new byte[8]), "Test", ProfileKind.Disposable);

    private static readonly string[] Foreign =
    [
        Elsewhere, Fixtures.Tabs[1].Page, Page + "?q=1", Page + "#x", Page.Replace("https", "http"), Page.ToUpperInvariant(),
        "https://user@alpha.ridge.invalid/index.html", "https://alpha.ridge.invalid.example.org/index.html",
        "https://127.0.0.1/index.html", "http://localhost/", "about:blank", "file:///index.html", "data:text/html,x",
        "javascript:alert(1)", "",
    ];

    private static void True(bool value, string what = "condition")
    {
        if (!value) throw new InvalidOperationException($"not true: {what}");
    }

    private static void Same<T>(T expected, T actual)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"expected {expected}, got {actual}");
    }

    private static TabState Of(TabSet set, Guid id) =>
        set.State(id) ?? throw new InvalidOperationException("the tab is gone");

    /// <summary>The engine loads the tab's page without trouble.</summary>
    private static void Load(TabSet set, Guid id, int view, ulong navigation = 1)
    {
        var page = Fixtures.Tabs.Single(tab => tab.Name == Of(set, id).Name).Page;
        True(set.Starting(id, view, navigation, page), "the page may load");
        set.Completed(id, view, navigation, true, page);
        Same(LoadingState.Shown, Of(set, id).Loading);
    }

    /// <summary>A new tab, selected and loaded by navigation 1.</summary>
    private static (Guid Id, int View) Open(TabSet set, FixtureTab? page = null)
    {
        var id = set.CreateTab(Profile, page);
        var answer = set.SelectTab(id);
        Same(ViewWork.Create, answer.Work);
        Load(set, id, answer.View);
        return (id, answer.View);
    }

    /// <summary>A loaded tab hidden behind another.</summary>
    private static (Guid Id, int View) Hidden(TabSet set)
    {
        var tab = Open(set);
        Open(set, Fixtures.Tabs[1]);
        return tab;
    }

    private static void Blocked(TabSet set, Guid id, LoadingState loading)
    {
        Same(loading, Of(set, id).Loading);
        Same(TabGate.Blocked, set.CurrentOrigin(id));
        True(!Of(set, id).OnScreen && set.Visible != id, "hidden");
    }

    public static IEnumerable<(string Name, Action Body)> All()
    {
        yield return ("only packaged pages are allowed", () =>
        {
            var policy = NavigationPolicy.PackagedOnly;
            foreach (var tab in Fixtures.Tabs)
            {
                True(tab.Host.EndsWith(".ridge.invalid", StringComparison.Ordinal), tab.Host);
                Same(Verdict.Allowed, policy.Decide(tab, tab.Page));
                Same(Verdict.OutsideTab, policy.Decide(tab, tab.Resources[0]));
                Same(Verdict.NoEntry, policy.Decide(tab, null));
            }
            foreach (var uri in Foreign) Same(Verdict.OutsideTab, policy.Decide(Fixtures.Tabs[0], uri));
            // Tabs that vouch for themselves.
            foreach (var forged in new[]
            {
                new FixtureTab("Alpha", Elsewhere, []), Fixtures.Tabs[0] with { Page = Elsewhere },
                Fixtures.Tabs[0] with { Resources = [Elsewhere] },
                new FixtureTab("Local", "https://127.0.0.1:4443/index.html", []),
            })
                Same(Verdict.NotPackaged, policy.Decide(forged, forged.Page));
        });

        yield return ("no looser policy can be made", () =>
        {
            Same(0, typeof(NavigationPolicy).GetConstructors().Length);
            Same("PackagedOnly", typeof(NavigationPolicy).GetProperties().Single().Name);
            True(!typeof(NavigationPolicy).GetProperties().Single().CanWrite, "fixed");
            // Nor can one be handed to the tabs.
            Same(0, typeof(TabSet).GetConstructors().Single().GetParameters().Length);
            True(!typeof(TabSet).GetProperty(nameof(TabSet.Policy))!.CanWrite, "read only");
            True(ReferenceEquals(NavigationPolicy.PackagedOnly, new TabSet().Policy));
            True(!default(TabAnswer).Allowed, "refused by default");
        });

        yield return ("a new tab starts nothing until selected", () =>
        {
            var set = new TabSet();
            var id = set.CreateTab(Profile);
            Same(null, set.Selected);
            Same(0, Of(set, id).View);
            Same(Profile, Of(set, id).Profile);
            Same(MemoryLifecycle.Hidden, Of(set, id).Memory);
            Blocked(set, id, LoadingState.NotStarted);
            // Not even when asked to load: that waits for the selection.
            foreach (var answer in new[] { set.Navigate(id, Page), set.Reload(id) })
                Same(new TabAnswer(Verdict.Allowed), answer);
            Same(0, Of(set, id).View);
            var first = set.SelectTab(id);
            Same(new TabAnswer(Verdict.Allowed, ViewWork.Create, Of(set, id).View, Page), first);
            True(first.View != 0);
            Same(MemoryLifecycle.Active, Of(set, id).Memory);
            Blocked(set, id, LoadingState.Loading);
        });

        yield return ("a tab that is not packaged never starts", () =>
        {
            var set = new TabSet();
            var id = set.CreateTab(Profile, new FixtureTab("Web", Elsewhere, []));
            Same(new TabAnswer(Verdict.NotPackaged), set.SelectTab(id));
            Same(new TabAnswer(Verdict.NotPackaged), set.Reload(id));
            Same(new TabAnswer(Verdict.NotPackaged), set.Navigate(id, Elsewhere));
            Same(0, Of(set, id).View);
            Blocked(set, id, LoadingState.Refused);
        });

        yield return ("a loaded tab shows its own origin", () =>
        {
            var set = new TabSet();
            var id = set.CreateTab(Profile);
            var view = set.SelectTab(id).View;
            True(set.Starting(id, view, 1, Page));
            Blocked(set, id, LoadingState.Loading);
            set.Completed(id, view, 1, true, Page);
            Same("LOCAL FIXTURE · alpha.ridge.invalid", set.CurrentOrigin(id));
            Same(id, set.Visible);
            // An allowed start with another source at the end is not enough.
            True(set.Starting(id, view, 2, Page));
            set.Completed(id, view, 2, true, Elsewhere);
            Blocked(set, id, LoadingState.Refused);
        });

        yield return ("at most one tab is visible", () =>
        {
            var set = new TabSet();
            var (first, _) = Open(set);
            var (second, _) = Open(set, Fixtures.Tabs[1]);
            Same(second, set.Visible);
            Blocked(set, first, LoadingState.Shown);
            Same(MemoryLifecycle.Hidden, Of(set, first).Memory);
            Same(ViewWork.None, set.SelectTab(first).Work);
            Same(first, set.Visible);
            Same("LOCAL FIXTURE · alpha.ridge.invalid", set.CurrentOrigin(first));
            Same(TabGate.Blocked, set.CurrentOrigin(second));
            Same(1, set.Tabs.Count(id => Of(set, id).OnScreen));
        });

        yield return ("rapid switching starts each view once", () =>
        {
            var set = new TabSet();
            var ids = new[] { set.CreateTab(Profile), set.CreateTab(Profile, Fixtures.Tabs[1]) };
            var started = new List<int>();
            for (var i = 0; i < 100; i++)
            {
                var answer = set.SelectTab(ids[i % 2]);
                if (answer.Work != ViewWork.None) started.Add(answer.View);
                Same(null, set.Visible);
            }
            Same(2, started.Count);
            True(started[0] != started[1], "each has its own view");
            // The last one selected is the second. The first finishing must not bring it forward.
            Load(set, ids[0], started[0]);
            Same(null, set.Visible);
            Load(set, ids[1], started[1]);
            Same(ids[1], set.Visible);
        });

        yield return ("closing twice does nothing more", () =>
        {
            var set = new TabSet();
            var (id, _) = Hidden(set);
            var shown = set.Selected!.Value;
            var changes = 0;
            set.Changed += _ => changes++;
            True(set.CloseTab(shown) && !set.CloseTab(shown));
            Same(1, changes);
            Same(null, set.Selected);
            Same(null, set.Visible);
            Same(id, set.Tabs.Single());
            Same(null, set.State(shown));
            Same(TabGate.Blocked, set.CurrentOrigin(shown));
            foreach (var answer in new[]
                     { set.SelectTab(shown), set.Navigate(shown, Page), set.Reload(shown), set.GoBack(shown), set.GoForward(shown) })
                Same(new TabAnswer(Verdict.NoTab), answer);
            True(!set.Stop(shown) && !set.Suspend(shown, true) && !set.Discard(shown, true) && !set.CloseTab(Guid.Empty));
            Same(1, changes);
        });

        yield return ("a tab closed while loading stays gone", () =>
        {
            foreach (var begun in new[] { false, true })
            {
                var set = new TabSet();
                var id = set.CreateTab(Profile);
                var view = set.SelectTab(id).View;
                if (begun) True(set.Starting(id, view, 1, Page));
                set.CloseTab(id);
                var events = 0;
                set.Changed += _ => events++;
                set.Refused += (_, _) => events++;
                True(!set.IsCurrent(id, view), "the host disposes it");
                True(!set.Starting(id, view, 2, Page));
                set.Completed(id, view, 1, true, Page);
                set.SourceChanged(id, view, Page);
                set.Deny(id, view, Denied.Popup);
                set.ProcessFailed(id, view);
                Same(0, events);
                Same(null, set.State(id));
                Same(null, set.Visible);
            }
        });

        yield return ("a stale view cannot speak for a restarted tab", () =>
        {
            var set = new TabSet();
            var (id, old) = Open(set);
            set.ProcessFailed(id, old);
            var fresh = set.Reload(id);
            Same(ViewWork.Create, fresh.Work);
            True(fresh.View != old && !set.IsCurrent(id, old) && set.IsCurrent(id, fresh.View));
            True(!set.Starting(id, old, 1, Page), "the old view may not navigate");
            // Both views count from 1, so the number alone would match.
            True(set.Starting(id, fresh.View, 1, Page));
            set.Completed(id, old, 1, true, Page);
            Blocked(set, id, LoadingState.Loading);
            set.ProcessFailed(id, old);
            Same(LoadingState.Loading, Of(set, id).Loading);
            set.Completed(id, fresh.View, 1, true, Page);
            Same(id, set.Visible);
            set.SourceChanged(id, old, Elsewhere);
            Same(id, set.Visible);
        });

        yield return ("a superseded load is ignored", () =>
        {
            var set = new TabSet();
            var (id, view) = Open(set);
            True(set.Starting(id, view, 2, Page));
            Same(ViewWork.Load, set.Reload(id).Work);
            Same(new TabAnswer(Verdict.Allowed), set.Reload(id)); // already on its way
            set.Completed(id, view, 2, true, Page);
            Blocked(set, id, LoadingState.Loading);
            True(set.Starting(id, view, 3, Page));
            set.Completed(id, view, 2, false, Page);
            Blocked(set, id, LoadingState.Loading);
            set.Completed(id, view, 3, true, Page);
            set.Completed(id, view, 3, false, Elsewhere);
            Same(id, set.Visible);
        });

        yield return ("a failed load waits for a person", () =>
        {
            var set = new TabSet();
            var id = set.CreateTab(Profile);
            var view = set.SelectTab(id).View;
            set.Starting(id, view, 1, Page);
            set.Completed(id, view, 1, false, Page);
            Blocked(set, id, LoadingState.Failed);
            Open(set, Fixtures.Tabs[1]);
            Same(new TabAnswer(Verdict.Allowed), set.SelectTab(id));
            True(!set.Starting(id, view, 2, Page), "the page may not retry");
            Blocked(set, id, LoadingState.Failed);
            // The view itself still works, so it is used again.
            Same(new TabAnswer(Verdict.Allowed, ViewWork.Load, view, Page), set.Reload(id));
            Load(set, id, view, 3);
            Same(id, set.Visible);
        });

        yield return ("a failed process waits for a person", () =>
        {
            var set = new TabSet();
            var (id, view) = Hidden(set);
            set.ProcessFailed(id, view);
            Same(0, Of(set, id).View);
            for (var i = 0; i < 3; i++) Same(new TabAnswer(Verdict.Allowed), set.SelectTab(id));
            Blocked(set, id, LoadingState.Failed);
            var fresh = set.Reload(id);
            Same(ViewWork.Create, fresh.Work);
            Blocked(set, id, LoadingState.Loading);
            Load(set, id, fresh.View);
            Same(id, set.Visible);
        });

        yield return ("a stopped engine stays stopped", () =>
        {
            var set = new TabSet();
            var (first, view) = Hidden(set);
            var second = set.Selected!.Value;
            var changed = new List<Guid>();
            set.Changed += changed.Add;
            set.EngineStopped();
            set.EngineStopped();
            True(changed.SequenceEqual([first, second]), "each tab is reported once");
            var late = set.CreateTab(Profile);
            foreach (var id in new[] { first, second, late })
            {
                set.SelectTab(id);
                foreach (var answer in new[] { set.Reload(id), set.Navigate(id, Page), set.GoBack(id) })
                    Same(new TabAnswer(Verdict.EngineStopped), answer);
                Blocked(set, id, LoadingState.Failed);
            }
            True(!set.Starting(first, view, 9, Page));
        });

        yield return ("navigate leaves a refused page alone", () =>
        {
            var set = new TabSet();
            var (id, view) = Open(set);
            var refused = 0;
            set.Refused += (_, kind) => { Same(Denied.Navigation, kind); refused++; };
            foreach (var uri in Foreign) Same(new TabAnswer(Verdict.OutsideTab), set.Navigate(id, uri));
            Same(Foreign.Length, refused);
            Same(id, set.Visible);
            Same(new TabAnswer(Verdict.Allowed, ViewWork.Load, view, Page), set.Navigate(id, Page));
            Blocked(set, id, LoadingState.Loading);
        });

        yield return ("back, forward and reload cannot bypass the policy", () =>
        {
            Func<TabSet, Guid, TabAnswer>[] steps =
                [(set, id) => set.GoBack(id), (set, id) => set.GoForward(id), (set, id) => set.Reload(id)];
            for (var i = 0; i < steps.Length; i++)
            {
                var set = new TabSet();
                var (id, view) = Open(set);
                var refused = 0;
                set.Refused += (_, _) => refused++;
                var answer = steps[i](set, id);
                var reload = i == 2;
                Guid? stillShown = reload ? null : id;
                Same(reload ? new TabAnswer(Verdict.Allowed, ViewWork.Load, view, Page) : new TabAnswer(Verdict.NoEntry), answer);
                Same(0, refused);
                Same(stillShown, set.Visible);
                // Whatever the engine then tries by itself gets the same decision.
                ulong navigation = 10;
                foreach (var uri in Foreign)
                {
                    True(!set.Starting(id, view, navigation, uri), uri);
                    set.Completed(id, view, navigation++, true, uri);
                    Same(stillShown, set.Visible);
                }
                Same(Foreign.Length, refused);
                Load(set, id, view, navigation);
                Same(id, set.Visible);
            }
        });

        yield return ("a refused redirect ends the load", () =>
        {
            var set = new TabSet();
            var id = set.CreateTab(Profile);
            var view = set.SelectTab(id).View;
            True(set.Starting(id, view, 1, Page));
            True(!set.Starting(id, view, 1, Elsewhere), "the same navigation, one hop later");
            Blocked(set, id, LoadingState.Refused);
            set.Completed(id, view, 1, true, Page);
            Blocked(set, id, LoadingState.Refused);
            True(!set.Starting(id, view, 2, Page), "it may not bring itself back");
            Same(ViewWork.None, set.SelectTab(id).Work);
            Same(ViewWork.Load, set.Reload(id).Work);
        });

        yield return ("a source that moves away is hidden", () =>
        {
            var set = new TabSet();
            var (id, view) = Open(set);
            var refused = 0;
            set.Refused += (_, _) => refused++;
            set.SourceChanged(id, view, Page);
            Same(id, set.Visible);
            set.SourceChanged(id, view, Elsewhere);
            Blocked(set, id, LoadingState.Refused);
            set.SourceChanged(id, view, Page);
            Blocked(set, id, LoadingState.Refused);
            Same(1, refused);
        });

        yield return ("a stopped load stays hidden", () =>
        {
            var set = new TabSet();
            var (id, view) = Open(set);
            True(!set.Stop(id), "nothing is loading");
            // Begun: the view is kept.
            set.Reload(id);
            set.Starting(id, view, 2, Page);
            True(set.Stop(id) && !set.Stop(id));
            set.Completed(id, view, 2, true, Page);
            Blocked(set, id, LoadingState.Failed);
            True(set.IsCurrent(id, view));
            // Not begun: the view is given up, so a late start from it is ignored.
            Same(ViewWork.Load, set.Reload(id).Work);
            True(set.Stop(id) && !set.IsCurrent(id, view));
            True(!set.Starting(id, view, 3, Page));
            Same(ViewWork.Create, set.Reload(id).Work);
        });

        yield return ("only a hidden idle loaded tab is suspended", () =>
        {
            var set = new TabSet();
            var (id, view) = Open(set);
            True(!set.Suspend(id, true) && !set.Discard(id, true), "selected");
            var other = set.CreateTab(Profile, Fixtures.Tabs[1]);
            True(!set.Suspend(other, true) && !set.Discard(other, true), "not started");
            set.SelectTab(other);
            True(!set.Suspend(id, false) && !set.Discard(id, false), "busy");
            True(set.Starting(id, view, 2, Page));
            True(!set.Suspend(id, true) && !set.Discard(id, true), "loading");
            set.Completed(id, view, 2, true, Page);
            True(set.Suspend(id, true) && !set.Suspend(id, true));
            Same(MemoryLifecycle.Suspended, Of(set, id).Memory);
            Same(LoadingState.Suspended, Of(set, id).Loading);
            True(set.IsCurrent(id, view), "the view is kept");
        });

        yield return ("a resumed tab passes every rule again", () =>
        {
            var set = new TabSet();
            var (id, view) = Hidden(set);
            True(set.Suspend(id, true));
            True(!set.Starting(id, view, 2, Page), "it may not wake itself");
            Same(new TabAnswer(Verdict.Allowed), set.Reload(id)); // waits for the selection
            Same(new TabAnswer(Verdict.Allowed, ViewWork.Load, view, Page), set.SelectTab(id));
            Same(MemoryLifecycle.Active, Of(set, id).Memory);
            Blocked(set, id, LoadingState.Loading);
            set.Completed(id, view, 1, true, Page); // from before it was suspended
            Blocked(set, id, LoadingState.Loading);
            True(!set.Starting(id, view, 3, Elsewhere));
            Load(set, id, view, 4);
            Same(id, set.Visible);
        });

        yield return ("a discarded tab passes every rule again", () =>
        {
            foreach (var suspended in new[] { false, true })
            {
                var set = new TabSet();
                var (id, view) = Hidden(set);
                if (suspended) True(set.Suspend(id, true));
                True(set.Discard(id, true) && !set.Discard(id, true));
                Same(MemoryLifecycle.Discarded, Of(set, id).Memory);
                Blocked(set, id, LoadingState.NotStarted);
                True(!set.IsCurrent(id, view), "the host disposes it");
                var again = set.SelectTab(id);
                Same(ViewWork.Create, again.Work);
                True(again.View != view);
                Blocked(set, id, LoadingState.Loading);
                set.Completed(id, view, 1, true, Page);
                Blocked(set, id, LoadingState.Loading);
                Load(set, id, again.View);
                Same(id, set.Visible);
            }
        });

        yield return ("a failed tab is not discarded", () =>
        {
            var set = new TabSet();
            var (id, view) = Hidden(set);
            True(set.Suspend(id, true));
            set.ProcessFailed(id, view);
            // Either would forget the failure, and selecting it would then reload it.
            True(!set.Suspend(id, true) && !set.Discard(id, true));
            Same(ViewWork.None, set.SelectTab(id).Work);
            Blocked(set, id, LoadingState.Failed);
        });

        yield return ("refusals carry a fixed kind", () =>
        {
            var set = new TabSet();
            var (id, view) = Open(set);
            var seen = new List<(Guid, Denied)>();
            set.Refused += (tab, kind) => seen.Add((tab, kind));
            var kinds = Enum.GetValues<Denied>();
            foreach (var kind in kinds)
            {
                set.Deny(id, view, kind);
                set.Deny(id, view + 1, kind);
                set.Deny(id, 0, kind);
            }
            True(seen.SequenceEqual(kinds.Select(kind => (id, kind))), "once each, from the current view only");
            Same(id, set.Visible);
        });

        yield return ("a popup over the origin moves down to the page", () =>
        {
            var bar = new Box(100, 50, 1380, 146);
            Same<int?>(146, PopupPlace.Moved(new(400, 10, 568, 780), bar)); // a tooltip as high as the screen
            Same<int?>(146, PopupPlace.Moved(new(0, 145, 101, 300), bar)); // one pixel over it
            Same<int?>(null, PopupPlace.Moved(new(400, 146, 568, 780), bar)); // right below it
            Same<int?>(null, PopupPlace.Moved(new(1380, 10, 1500, 780), bar)); // beside the window
            Same<int?>(null, PopupPlace.Moved(new(400, 0, 568, 50), bar)); // above the window
            Same<int?>(null, PopupPlace.Moved(new(400, 60, 400, 60), bar)); // nothing to see
            Same<int?>(null, PopupPlace.Moved(new(400, 10, 568, 780), default)); // no bar shown
        });

        yield return ("events see the final state", () =>
        {
            var set = new TabSet();
            var (id, view) = Open(set);
            var seen = new List<LoadingState>();
            set.Changed += tab => seen.Add(Of(set, tab).Loading);
            set.Reload(id);
            set.Starting(id, view, 2, Page);
            set.Completed(id, view, 2, true, Page);
            set.ProcessFailed(id, view);
            True(seen.SequenceEqual([LoadingState.Loading, LoadingState.Loading, LoadingState.Shown, LoadingState.Failed]));

            // A handler may close the tab it hears about.
            var closing = new TabSet();
            var (gone, itsView) = Open(closing);
            closing.Refused += (tab, _) => closing.CloseTab(tab);
            closing.SourceChanged(gone, itsView, Elsewhere);
            Same(0, closing.Tabs.Count);
        });
    }
}
