using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ridge.Experience;
using Ridge.Presentation;
using Ridge.Presentation.Controls;
using Ridge.Presentation.Views;

namespace Ridge.Preview;

/// <summary>
/// Draws the real controls to PNG files. They sit in a window that is never shown, so nothing appears on the
/// desktop, no key is sent and nothing else on the screen can get into a picture. It also checks each scene:
/// every control has a name, is big enough to hit and is inside the window.
/// </summary>
internal static class Renderer
{
    private sealed record Scene(string Name, int Width, int Height, double Scale, Action<ShellModel> Set, Action<PreviewFrame>? Then = null, bool Saves = true);

    private static readonly List<string> Problems = [];

    private static Action<ShellModel> On(string address) => s =>
    {
        s.Pick(s.Session.Current.Tabs.First(t => t.IsHome));
        s.OpenIn(address);
    };

    private static IEnumerable<Scene> Scenes()
    {
        static void Home(ShellModel s) { }
        static Action<ShellModel> Run(string id) => s => s.Run(id);
        yield return new("home-1366x768", 1366, 768, 1, Home);
        yield return new("home-1920x1080", 1920, 1080, 1, Home);
        yield return new("home-2560x1440", 2560, 1440, 1, Home);
        yield return new("home-1366x768-125", 1366, 768, 1.25, Home);
        yield return new("home-1366x768-150", 1366, 768, 1.5, Home);
        yield return new("home-1366x768-200", 1366, 768, 2, Home);
        yield return new("home-1920x1080-150", 1920, 1080, 1.5, Home);
        yield return new("home-dots", 1366, 768, 1, s => s.Settings["appearance.background"] = "dots");
        yield return new("home-empty", 1366, 768, 1, s => { s.Session.Create("Garden", "heart", "green"); s.Session.Reading.Clear(); });
        yield return new("focus-mode", 1366, 768, 1, Run("view.focus"));
        yield return new("page-1366x768", 1366, 768, 1, On("https://docs.example/guides/layout?view=full#spacing"));
        yield return new("page-1920x1080", 1920, 1080, 1, On("https://docs.example/guides/layout?view=full#spacing"));
        yield return new("page-1366x768-200", 1366, 768, 2, On("https://docs.example/guides/layout"));
        yield return new("page-long-address", 1366, 768, 1, s =>
        {
            On("https://a-very-long-label-that-goes-on.and-another-long-label.accounts-and-billing.secure-login-portal.continue.verify-your-details.docs.example/a/deep/path/that/keeps/going/for/a/while?and=parameters&more=of-them")(s);
            s.Tab.Title = "A page title that is far longer than any sidebar could ever show without cutting it somewhere";
        });
        yield return new("page-hosts-compact", 1366, 768, 1, s =>
        {
            On("https://docs.example/")(s);
            s.Settings["appearance.density"] = "compact";
        });
        yield return new("page-rail", 1366, 768, 1, s => { On("https://docs.example/")(s); s.Run("view.sidebar"); });
        yield return new("page-small", 640, 480, 1, On("https://docs.example/guides"));
        yield return new("home-small", 640, 480, 1, Home);
        yield return new("page-smallest", 480, 360, 1, On("https://docs.example/guides"));
        yield return new("page-smallest-130", 480, 360, 1, s => { s.Settings["accessibility.scale"] = "130"; On("https://docs.example/guides")(s); });
        yield return new("delete-smallest-130", 480, 360, 1, s => { s.Settings["accessibility.scale"] = "130"; s.Run("workspace.delete"); });
        yield return new("settings-search-200", 1366, 768, 2, s => { s.ShowSettings("tabs"); s.SettingsQuery = "history"; });
        static Action<ShellModel> Across(Action<ShellModel> then) => s => { s.Settings["tabs.layout"] = "horizontal"; then(s); };
        static void Many(ShellModel s)
        {
            for (var i = 1; i <= 24; i++) s.OpenIn($"https://docs.example/part/{i}", $"Part {i} of the handbook");
        }
        yield return new("across-home", 1366, 768, 1, Across(Home));
        yield return new("across-page", 1366, 768, 1, Across(On("https://docs.example/guides/layout?view=full#spacing")));
        yield return new("across-1920x1080", 1920, 1080, 1, Across(On("https://docs.example/guides/layout")));
        yield return new("across-2560x1440", 2560, 1440, 1, Across(On("https://docs.example/guides/layout")));
        yield return new("across-125", 1366, 768, 1.25, Across(On("https://docs.example/guides/layout")));
        yield return new("across-150", 1366, 768, 1.5, Across(On("https://docs.example/guides/layout")));
        yield return new("across-200", 1366, 768, 2, Across(On("https://docs.example/guides/layout")));
        yield return new("across-compact", 1366, 768, 1, Across(s => { On("https://docs.example/")(s); s.Settings["appearance.density"] = "compact"; }));
        yield return new("across-many", 1366, 768, 1, Across(Many));
        // The open tab plays sound while the tabs are as narrow as they get: its site must still be readable.
        yield return new("across-many-sound", 1366, 768, 1, Across(s => { Many(s); s.Pick(s.Session.Current.Tabs.First(t => t.Host == "music.example")); }));
        yield return new("across-small", 640, 480, 1, Across(On("https://docs.example/guides")));
        yield return new("across-smallest-130", 480, 360, 1, Across(s => { s.Settings["accessibility.scale"] = "130"; On("https://docs.example/guides")(s); }));
        yield return new("across-focus-mode", 1366, 768, 1, Across(Run("view.focus")));
        yield return new("across-palette", 1366, 768, 1, Across(Run("view.palette")));
        yield return new("across-delete", 1366, 768, 1, Across(Run("workspace.delete")));
        yield return new("across-editor", 1366, 768, 1, Across(Run("workspace.edit")));
        yield return new("across-and-back", 1366, 768, 1, Across(s => { On("https://docs.example/guides")(s); s.Settings["tabs.layout"] = "vertical"; }));
        yield return new("across-states", 1366, 768, 1, Across(s =>
        {
            foreach (var a in new[] { "https://slow.example/", "https://blocked.example/" }) s.OpenIn(a);
            s.Pick(s.Session.Current.Tabs.First(t => t.Host == "music.example"));
            s.Session.Current.Groups[0].Collapsed = true;
            s.Session.Touch();
        }));
        yield return new("undo-delete", 1366, 768, 1, s => { s.AskDelete(s.Session.Workspaces[2]); s.ConfirmDelete(); });
        yield return new("tidy-offer", 1366, 768, 1, s =>
        {
            foreach (var t in s.Session.Workspaces.SelectMany(w => w.Tabs)) t.Used = DateTimeOffset.UtcNow.AddDays(-20);
            s.Settings["tabs.tidy"] = "14";
        });
        yield return new("palette-sum", 1366, 768, 1, s => s.Search("18*42"));
        yield return new("settings-shortcuts-changed", 1366, 768, 1, s => { s.Settings.Keys.Set("tab.new", "Ctrl+Shift+Y"); s.ShowSettings("shortcuts"); });
        yield return new("page-states", 1366, 768, 1, s =>
        {
            s.Settings["tabs.host"] = "on";
            foreach (var a in new[] { "https://slow.example/", "https://blocked.example/", "https://crash.example/", "https://offline.example/" }) s.OpenIn(a);
            foreach (var t in s.Session.Current.Tabs.ToList()) if (t.Host is "music.example" or "news.example" or "issues.example") s.Pick(t);
            s.Mute(s.Session.Current.Tabs.First(t => t.Host == "issues.example"));
            s.Sleep(s.Session.Current.Tabs.First(t => t.Host == "news.example"));
            s.Pick(s.Session.Current.Tabs.First(t => t.Host == "docs.example"));
        });
        yield return new("state-loading", 1366, 768, 1, On("https://slow.example/"));
        yield return new("state-blocked", 1366, 768, 1, On("https://blocked.example/"));
        yield return new("state-stopped", 1366, 768, 1, On("https://crash.example/"));
        yield return new("state-asleep", 1366, 768, 1, s => { On("https://docs.example/")(s); s.Run("tab.sleep"); });
        yield return new("refused-address", 1366, 768, 1, s => s.Go("https://elsewhere.test/"), f => All<TopBar>(f).First().Address.Text = "https://elsewhere.test/");
        yield return new("settings-over-page", 1366, 768, 1, s => { On("https://docs.example/guides/layout")(s); s.ShowSettings("privacy"); });
        yield return new("palette", 1366, 768, 1, Run("view.palette"));
        yield return new("palette-results", 1366, 768, 1, s => s.Search("re"));
        yield return new("palette-none", 1366, 768, 1, s => s.Search("weather tomorrow"));
        yield return new("palette-refused", 1366, 768, 1, s => s.Search("http://example.test"));
        yield return new("palette-200", 1366, 768, 2, s => s.Search("tab"));
        yield return new("tab-search", 1366, 768, 1, Run("tab.search"));
        yield return new("workspace-new", 1366, 768, 1, Run("workspace.new"));
        yield return new("workspace-edit-200", 1366, 768, 2, Run("workspace.edit"));
        yield return new("workspace-delete", 1366, 768, 1, Run("workspace.delete"));
        foreach (var section in SettingsSchema.Sections) yield return new($"settings-{section.Id}", 1366, 768, 1, s => s.ShowSettings(section.Id));
        static void Two(ShellModel s) { On("https://docs.example/guides/layout")(s); s.Beside(s.Session.Current.Tabs.First(t => t.Host == "code.example")); }
        static Action<ShellModel> Look(string address) => s => { On("https://docs.example/guides")(s); ((SyntheticEngine)s.Engine).Peek(s.Tab.Id, address); };
        yield return new("split", 1366, 768, 1, Two);
        yield return new("split-1920x1080", 1920, 1080, 1, Two);
        yield return new("split-150", 1920, 1080, 1.5, Two);
        yield return new("split-right-active", 1366, 768, 1, s => { Two(s); s.Run("split.other"); s.Share = 0.3; });
        yield return new("split-size-130", 1920, 1080, 1, s => { s.Settings["accessibility.scale"] = "130"; Two(s); });
        yield return new("split-narrow", 800, 600, 1, s => { Two(s); s.Run("split.swap"); });
        yield return new("split-too-narrow", 640, 480, 1, Two);
        yield return new("split-one-stopped", 1366, 768, 1, s => { Two(s); s.OpenIn("https://crash.example/"); var gone = s.Tab; s.Pick(s.Session.Current.Tabs.First(t => t.Host == "docs.example" && !t.Pinned)); s.Run("split.end"); s.Beside(gone); });
        yield return new("split-across", 1366, 768, 1, Across(Two));
        yield return new("split-palette", 1366, 768, 1, s => { Two(s); s.Run("view.palette"); });
        yield return new("split-choose", 1366, 768, 1, s => { On("https://docs.example/guides")(s); s.Run("split.open"); });
        static Action<PreviewFrame> Unfold(params string[] ids) => f =>
        {
            foreach (var id in ids) f.Chrome.SettingsScreen.People.Open(id);
            f.Chrome.Shell.ShowSettings("about");
            f.Chrome.Shell.ShowSettings("ai");
        };
        yield return new("assistants-permissions", 1366, 1600, 1, s => s.ShowSettings("ai"), Unfold("claude-code in personal/permissions", "claude-code in personal/limits"));
        yield return new("assistants-tools", 1366, 2000, 1, s => s.ShowSettings("ai"), Unfold("claude-code in personal/tools", "activity"));
        yield return new("assistants-waiting", 1366, 768, 1, s =>
        {
            s.Patience = TimeSpan.Zero;
            var never = new TaskCompletionSource<string?>().Task;
            _ = s.Do("Make claude-code in personal read-only", () => never, "");
            _ = s.Do("assistant.stop", () => never, "");
            s.ShowSettings("ai");
        });
        yield return new("assistants-small", 640, 480, 1, s => s.ShowSettings("ai"));
        yield return new("profile-name", 1366, 768, 1, s => { s.ShowSettings("profiles"); s.NameProfile(s.Profiles.All[0]); });
        yield return new("profile-switch", 1366, 768, 1, s => { s.ShowSettings("profiles"); s.AskSwitch(s.Profiles.All[1]); });
        yield return new("profile-switch-small", 480, 360, 1, s => { s.ShowSettings("profiles"); s.AskSwitch(null); });
        yield return new("welcome-small", 640, 480, 1, s => s.ShowSettings("welcome"));
        yield return new("width-phone", 1366, 768, 1, s => { On("https://docs.example/guides")(s); s.Run("dev.phone"); });
        yield return new("width-no-room", 1366, 768, 1.5, s => { On("https://docs.example/guides")(s); s.Run("dev.laptop"); });
        yield return new("width-small", 480, 360, 1, s => { On("https://docs.example/guides")(s); s.Run("dev.tablet"); });
        yield return new("width-stopped", 1366, 768, 1, s => { On("https://crash.example/")(s); s.Run("dev.phone"); });
        yield return new("quick-look", 1366, 768, 1, Look("https://papers.example/quiet"));
        yield return new("quick-look-narrow", 900, 600, 1, Look("https://papers.example/quiet"));
        yield return new("quick-look-loading", 1366, 768, 1, Look("https://slow.example/"));
        // What a host that saves nothing says, as the 0.11 prototype does.
        foreach (var section in new[] { "welcome", "startup", "tabs", "privacy", "profiles", "ai" }) yield return new($"unsaved-{section}", 1366, 768, 1, s => s.ShowSettings(section), Saves: false);
        yield return new("settings-1920x1080", 1920, 1080, 1, s => s.ShowSettings("appearance"));
        yield return new("settings-150", 1366, 768, 1.5, s => s.ShowSettings("appearance"));
        yield return new("settings-200", 1366, 768, 2, s => s.ShowSettings("appearance"));
        yield return new("settings-search", 1366, 768, 1, s => { s.ShowSettings("tabs"); s.SettingsQuery = "history"; });
        yield return new("settings-size-130", 1366, 768, 1, s => { s.Settings["accessibility.scale"] = "130"; s.ShowSettings("accessibility"); });
        yield return new("list-bookmarks", 1366, 768, 1, Run("view.bookmarks"));
        yield return new("list-reading", 1366, 768, 1, s => { s.Session.Reading[1].Done = true; s.Run("view.reading"); });
        yield return new("list-history-empty", 1366, 768, 1, Run("view.history"));
        yield return new("list-downloads", 1366, 768, 1, Run("view.downloads"));
        yield return new("list-closed", 1366, 768, 1, s => { s.Session.Close(s.Session.Current.Tabs[3]); s.Session.Close(s.Session.Current.Tabs[3]); s.Run("view.closed"); });
        // Keyboard focus cannot exist in a window that is never shown. The ring is drawn by hand from the same style.
        yield return new("focus-rings-forced", 1366, 768, 1, Home, f => Ring(f, "Ask", "WorkspaceButton", "OriginButton", "Fold", "MoreButton"));
        yield return new("focus-ring-forced-dialog", 1366, 768, 1, Run("workspace.new"), f => Ring(f, "Save"));
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    public static int Run(Application app, string folder)
    {
        Directory.CreateDirectory(folder);
        Theme.MotionWanted = false;
        HomeView.Now = () => new DateTime(2027, 3, 14, 9, 41, 0);
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-GB");
        var count = 0;
        foreach (var scene in Scenes())
        {
            Draw(folder, scene);
            count++;
        }
        Theme.Contrast(app, true);
        Draw(folder, new("contrast-home", 1366, 768, 1, _ => { }));
        Draw(folder, new("contrast-across", 1366, 768, 1, s => { s.Settings["tabs.layout"] = "horizontal"; On("https://docs.example/guides")(s); }));
        Draw(folder, new("contrast-settings", 1366, 768, 1, s => s.ShowSettings("appearance")));
        Theme.Contrast(app, false);
        Tooltips();
        Late();
        Panels(folder);
        Sheet(folder);
        File.WriteAllLines(Path.Combine(folder, "checks.txt"), [$"{count + 5} pictures", $"{Problems.Count} problems", .. Problems]);
        return Problems.Count == 0 ? 0 : 1;
    }

    private static void Draw(string folder, Scene scene)
    {
        try
        {
            var settings = new SettingValues();
            settings["accessibility.motion"] = "off";
            var shell = new ShellModel(Sample.Session(), new SyntheticEngine(instant: true), settings, scene.Saves) { Profiles = scene.Saves ? new SampleProfiles() : null!, Assistants = scene.Saves ? new SampleAssistants() : new NoAssistants() };
            var frame = new PreviewFrame(shell) { Width = scene.Width / scene.Scale, Height = scene.Height / scene.Scale };
            using var source = Host(frame, scene.Scale);
            Pump();
            scene.Set(shell);
            Pump();
            scene.Then?.Invoke(frame);
            Pump();
            Check(scene.Name, frame);
            Save(frame, Path.Combine(folder, scene.Name + ".png"), scene.Width, scene.Height, scene.Scale);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Problems.Add($"{scene.Name}: {error}");
        }
    }

    /// <summary>
    /// A window that starts with a page builds no other screen. Each one comes when it is first shown and then has
    /// its fixed place, whatever was opened first.
    /// </summary>
    private static void Late()
    {
        var session = Sample.Session();
        session.Select(session.Current.Tabs.First(t => !t.IsHome));
        var shell = new ShellModel(session, new SyntheticEngine(instant: true), new SettingValues());
        var frame = new PreviewFrame(shell) { Width = 1366, Height = 768 };
        using var source = Host(frame, 1);
        void Expect(string wanted)
        {
            Pump();
            var built = string.Join(" ", frame.Chrome.Cell.Children.Cast<UIElement>().Select(c => c.GetType().Name));
            if (built != wanted) Problems.Add($"late screens: {built}, not {wanted}");
        }
        Expect("PageStage Panes");
        shell.Run("view.palette");
        Expect("PageStage Panes Overlays");
        if (!All<Overlays>(frame).Any(o => o.IsVisible && o.Hits.Items.Count > 0)) Problems.Add("late screens: the first palette is empty");
        shell.Leave();
        shell.Run("view.closed");
        Expect("PageStage Panes LibraryView Overlays");
        shell.Run("view.settings");
        Expect("PageStage Panes SettingsView LibraryView Overlays");
        shell.Page();
        shell.Run("tab.new");
        Expect("PageStage Panes HomeView SettingsView LibraryView Overlays");
    }

    /// <summary>A tooltip has its own window, so the size of the interface has to reach it separately.</summary>
    private static void Tooltips()
    {
        static double Wide(string size)
        {
            var settings = new SettingValues();
            settings["accessibility.scale"] = size;
            _ = new BrowserShell(new ShellModel(Sample.Session(), new SyntheticEngine(instant: true), settings));
            var tip = new ToolTip();
            tip.BeginInit();
            tip.Content = "Reopen closed tab";
            tip.EndInit();
            tip.ApplyTemplate();
            tip.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            return tip.DesiredSize.Width;
        }
        var (normal, large) = (Wide("100"), Wide("130"));
        if (normal < 40 || Math.Abs(large / normal - 1.3) > 0.05) Problems.Add($"a tooltip is {normal:0} wide at 100 % and {large:0} at 130 %");
        Wide("100");
    }

    /// <summary>A window without the visible style. It is never shown, so it cannot take focus from anything.</summary>
    private static HwndSource Host(FrameworkElement content, double scale)
    {
        var source = new HwndSource(new HwndSourceParameters("ridge-render") { WindowStyle = unchecked((int)0x80000000), PositionX = 0, PositionY = 0 })
        {
            SizeToContent = SizeToContent.WidthAndHeight,
        };
        source.RootVisual = content;
        VisualTreeHelper.SetRootDpi(content, new DpiScale(scale, scale));
        return source;
    }

    private static void Save(FrameworkElement what, string path, int width, int height, double scale)
    {
        what.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(what);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var file = File.Create(path)) encoder.Save(file);
        // The label on a picture has been wrong before, so the file itself is measured.
        using var check = File.OpenRead(path);
        var frame = BitmapDecoder.Create(check, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        if (frame.PixelWidth != width || frame.PixelHeight != height) Problems.Add($"{Path.GetFileName(path)} is {frame.PixelWidth}x{frame.PixelHeight}");
    }

    private static IEnumerable<T> All<T>(DependencyObject from) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is UIElement { Visibility: not Visibility.Visible }) continue;
            if (child is T found) yield return found;
            foreach (var inside in All<T>(child)) yield return inside;
        }
    }

    private static bool Scrolls(DependencyObject element, FrameworkElement root)
    {
        for (var at = VisualTreeHelper.GetParent(element); at is not null && at != root; at = VisualTreeHelper.GetParent(at))
            if (at is ScrollViewer) return true;
        return false;
    }

    private static void Check(string scene, FrameworkElement root)
    {
        var whole = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
        foreach (var control in All<Control>(root).Where(c => c is ButtonBase or TextBox or ListBoxItem && c is not RepeatButton))
        {
            var id = $"{scene}: {control.GetType().Name} {control.Name}";
            var name = UIElementAutomationPeer.CreatePeerForElement(control)?.GetName();
            if (string.IsNullOrWhiteSpace(name)) Problems.Add($"{id} at {control.DataContext?.GetType().Name} has no accessible name");
            if (control.ActualWidth < 23.5 || control.ActualHeight < 21.5) Problems.Add($"{id} ({name}) is only {control.ActualWidth:0}x{control.ActualHeight:0}");
            if (Scrolls(control, root))
            {
                // What scrolls up and down may be out of view, but nothing may be cut at its sides.
                for (DependencyObject? at = control; at is not null; at = VisualTreeHelper.GetParent(at))
                    if (at is ScrollContentPresenter { ScrollOwner.ScrollableWidth: 0 } holder && holder.TemplatedParent != control)
                    {
                        var side = control.TransformToAncestor(holder).TransformBounds(new Rect(control.RenderSize));
                        if (side.Left < -0.5 || side.Right > holder.ActualWidth + 0.5) Problems.Add($"{id} ({name}) is cut at its side");
                        break;
                    }
                continue;
            }
            var box = control.TransformToAncestor(root).TransformBounds(new Rect(control.RenderSize));
            box.Inflate(-0.5, -0.5);
            if (!whole.Contains(box)) Problems.Add($"{id} ({name}) is outside the window: {box}");
        }
        // The window can always be moved out of the way or closed, whatever is asked in it.
        foreach (var name in new[] { "Minimise", "Maximise", "CloseWindow" })
            if (All<Button>(root).Count(b => b.Name == name && b.IsVisible && b.IsEnabled) != 1) Problems.Add($"{scene}: {name} does not work");
        // With tabs above the page: the tabs, then new tab, then search, then the window's buttons.
        foreach (var row in All<Ridge.Presentation.Views.Sidebar>(root).Where(s => s.Across && s.IsVisible))
        {
            var at = new FrameworkElement[] { row.WorkspaceButton, row.MoreBefore, row.Scroll, row.MoreAfter, row.NewButton, row.FindButton, row.End }
                .Where(p => p.Visibility != Visibility.Collapsed && p.ActualWidth > 0).Select(p => (p.Name, X: p.TranslatePoint(default, root).X)).ToList();
            for (var i = 1; i < at.Count; i++) if (at[i].X <= at[i - 1].X) Problems.Add($"{scene}: {at[i].Name} is before {at[i - 1].Name}");
        }
        // A site's name may lose its start, never its end. A name laid out wider than what holds it is cut at its end.
        foreach (var host in All<HostText>(root).Where(h => h.IsVisible && h.Text.Length > 0))
        {
            if (host.Drawn.Length < Math.Min(host.Text.Length, 8)) Problems.Add($"{scene}: only {host.Drawn} is left of {host.Text}");
            var right = host.TranslatePoint(new(host.ActualWidth, 0), root).X;
            for (var at = VisualTreeHelper.GetParent(host) as FrameworkElement; at is not null && at != root; at = VisualTreeHelper.GetParent(at) as FrameworkElement)
                // A tab scrolled half out of its row is not a name cut short.
                if (at is ScrollContentPresenter { ScrollOwner.ScrollableWidth: > 0 }) break;
                else if (at.ActualWidth > 0 && right > at.TranslatePoint(new(at.ActualWidth, 0), root).X + 1)
                {
                    Problems.Add($"{scene}: the end of {host.Text} is cut off by {at.GetType().Name} {at.Name}");
                    break;
                }
        }
        // Two toolbars or rows on top of each other would show here as overlapping buttons.
        var buttons = All<Button>(root).Where(b => b.IsVisible && b.IsHitTestVisible && !Scrolls(b, root) && !All<Overlays>(root).Any(o => o.IsAncestorOf(b)))
            .Select(b => (b, box: b.TransformToAncestor(root).TransformBounds(new Rect(b.RenderSize)))).ToList();
        for (var i = 0; i < buttons.Count; i++)
            for (var j = i + 1; j < buttons.Count; j++)
            {
                var cross = Rect.Intersect(buttons[i].box, buttons[j].box);
                if (!cross.IsEmpty && cross.Width > 2 && cross.Height > 2 && !buttons[i].b.IsAncestorOf(buttons[j].b))
                    Problems.Add($"{scene}: {UIElementAutomationPeer.CreatePeerForElement(buttons[i].b)?.GetName()} overlaps {UIElementAutomationPeer.CreatePeerForElement(buttons[j].b)?.GetName()}");
            }
    }

    private static void Ring(PreviewFrame frame, params string[] names)
    {
        var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(frame.Chrome);
        var rings = new Canvas { IsHitTestVisible = false };
        foreach (var control in All<Control>(frame).Where(c => names.Contains(c.Name)))
        {
            var box = control.TransformToAncestor(frame).TransformBounds(new Rect(control.RenderSize));
            var ring = new Control { Style = control.FocusVisualStyle, Width = box.Width, Height = box.Height };
            Canvas.SetLeft(ring, box.X);
            Canvas.SetTop(ring, box.Y);
            rings.Children.Add(ring);
        }
        _ = layer;
        // Laid over the frame by moving its content into a grid that holds both.
        var chrome = frame.Chrome;
        frame.Children.Remove(chrome);
        var both = new Grid();
        both.Children.Add(chrome);
        both.Children.Add(rings);
        frame.Children.Add(both);
    }

    /// <summary>Menus and small panels are separate windows in use, so they are drawn here side by side.</summary>
    private static void Panels(string folder)
    {
        var shell = new ShellModel(Sample.Session(), new SyntheticEngine(instant: true), new SettingValues());
        On("https://docs.example/")(shell);
        var row = new WrapPanel { Width = 1366, Height = 900, Orientation = Orientation.Horizontal };
        row.SetResourceReference(Panel.BackgroundProperty, "Bg");
        row.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Ink");
        System.Windows.Documents.TextElement.SetFontFamily(row, (FontFamily)Application.Current.Resources["Ui"]);
        void Add(FrameworkElement item) { item.Margin = new(20); item.VerticalAlignment = VerticalAlignment.Top; row.Children.Add(item); }
        Add(new SitePanel(shell, () => { }));
        foreach (var menu in new[] { Menus.ForTab(shell, shell.Tab, _ => { }), Menus.ForSaving(shell), Menus.ForWorkspaces(shell), Menus.ForGroup(shell, shell.Session.Current.Groups[0], _ => { }) })
        {
            // A menu cannot be put inside another element, so its items are shown in the same frame it would use.
            var items = new StackPanel();
            var frame = new Border { Child = items, Padding = new(4), MinWidth = 220 };
            frame.SetResourceReference(FrameworkElement.StyleProperty, "Flyout");
            foreach (var item in menu.Items.Cast<Control>().ToList())
            {
                menu.Items.Remove(item);
                if (item is Separator) item.SetResourceReference(FrameworkElement.StyleProperty, MenuItem.SeparatorStyleKey);
                items.Children.Add(item);
            }
            Add(frame);
        }
        var tip = new Border { Padding = new(8, 5, 8, 5), BorderThickness = new(1), Child = new TextBlock { Text = "Forward  (Alt+Right)\nNothing to go forward to.", FontSize = 12 } };
        tip.SetResourceReference(Border.BackgroundProperty, "Raised");
        tip.SetResourceReference(Border.BorderBrushProperty, "Edge");
        Add(tip);
        using var source = Host(row, 1);
        Pump();
        Save(row, Path.Combine(folder, "menus-and-panels.png"), 1366, 900, 1);
    }

    /// <summary>The logo, wordmark, pictograms and icons together, large enough to judge.</summary>
    private static void Sheet(string folder)
    {
        var page = new StackPanel { Width = 1366, Height = 900 };
        page.SetResourceReference(Panel.BackgroundProperty, "Bg");
        page.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Ink");
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new(32) };
        foreach (var size in new[] { 160, 96, 48, 32, 20, 16 })
        {
            var mark = new RidgeMark { Width = size, Height = size, Margin = new(0, 0, 28, 0), VerticalAlignment = VerticalAlignment.Bottom };
            mark.SetResourceReference(RidgeMark.AccentProperty, "Accent");
            top.Children.Add(mark);
        }
        var word = new DotText { Text = "RIDGE", Pitch = 9, VerticalAlignment = VerticalAlignment.Bottom };
        word.SetResourceReference(DotText.StopProperty, "Accent");
        top.Children.Add(word);
        page.Children.Add(top);
        WrapPanel Cells() => new() { Margin = new(24, 0, 24, 24) };
        void Cell(WrapPanel into, FrameworkElement what, string name)
        {
            var cell = new StackPanel { Width = 86, Margin = new(4, 8, 4, 8) };
            what.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Children.Add(what);
            var label = new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 8, 0, 0) };
            label.SetResourceReference(FrameworkElement.StyleProperty, "Label");
            cell.Children.Add(label);
            into.Children.Add(cell);
        }
        var glyphs = Cells();
        foreach (var name in Looks.Icons.Concat(["asleep", "blocked", "stopped", "offline", "empty", "loading", "download"])) Cell(glyphs, new DotGlyph { Glyph = name, Width = 42, Height = 42 }, name);
        page.Children.Add(glyphs);
        var icons = Cells();
        foreach (var name in Icon.Names) Cell(icons, new Icon { Kind = name, Width = 24, Height = 24 }, name);
        page.Children.Add(icons);
        using var source = Host(page, 1);
        Pump();
        Save(page, Path.Combine(folder, "identity.png"), 1366, 900, 1);
    }
}
