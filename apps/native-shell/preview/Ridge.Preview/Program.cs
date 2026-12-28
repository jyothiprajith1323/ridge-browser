using System.IO;
using System.Windows;
using Ridge.Experience;
using Ridge.Presentation;

namespace Ridge.Preview;

internal static class Program
{
    /// <summary>
    /// No argument: the interactive preview. <c>--fresh</c>: the same with sample data, saving nothing.
    /// <c>--render folder</c>: draw every scene to PNG files without opening a window, check them, and exit.
    /// </summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        Theme.Install(app);
        if (args is ["--render", var folder]) return Renderer.Run(app, folder);

        var fresh = args is ["--fresh"];
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RidgeDesignPreview", "session.json");
        var refused = false;
        var saved = fresh ? null : StateFile.Load(path, out refused);
        var session = saved?.Session ?? Sample.Session();
        var settings = saved?.Settings ?? new SettingValues();
        var shell = new ShellModel(session, new SyntheticEngine(), settings, saves: !fresh) { Profiles = new SampleProfiles(), Assistants = new SampleAssistants() };
        if (settings["startup.open"] == "home") shell.NewTab();
        // The picture itself is not remembered, only that one was chosen.
        if (settings["appearance.background"] == "image") settings["appearance.background"] = "ridge";
        shell.Wake();
        shell.OfferTidy();
        // The first start: nothing was saved yet. A host that saves nothing would show this each time, so it does not.
        if (saved is null && !refused && !fresh) shell.Run("view.welcome");
        if (refused) shell.Say("The saved session could not be read. It was set aside and Ridge started with sample tabs.", alert: true);
        app.Run(new PreviewWindow(shell, () => { if (!fresh) StateFile.Save(path, StateFile.Write(session, settings)); }));
        return 0;
    }
}

/// <summary>Made-up content. Every address uses a name reserved for examples.</summary>
internal static class Sample
{
    private static Tab Page(string title, string address, bool pinned = false) => new() { Address = address, Title = title, Pinned = pinned };

    public static Session Session()
    {
        var all = Experience.Session.Defaults().ToList();
        var (personal, development, research, study) = (all[0], all[1], all[2], all[3]);
        personal.Tabs.Add(Page("Mail", "https://mail.example/inbox"));
        personal.Tabs.Add(Page("Trail map", "https://maps.example/ridge-loop"));
        personal.Shortcuts.Add(new("Calendar", "https://calendar.example/"));

        development.Tabs.Add(Page("Handbook", "https://docs.example/", true));
        development.Tabs.Add(Page("Open issues", "https://issues.example/", true));
        development.Tabs.Add(Page("Calendar", "https://calendar.example/", true));
        var review = new TabGroup("Review");
        development.Groups.Add(review);
        development.Tabs.Add(Page("Repository: field-notes", "https://code.example/field-notes"));
        development.Tabs.Add(Page("Build 1482 passed", "https://build.example/runs/1482"));
        development.Tabs[^1].Group = development.Tabs[^2].Group = review.Id;
        development.Tabs.Add(new Tab());
        development.Tabs.Add(Page("Evening playlist", "https://music.example/evening"));
        development.Tabs.Add(Page("Release notes", "https://news.example/releases"));
        development.Shortcuts.Add(new("Handbook", "https://docs.example/"));
        development.Shortcuts.Add(new("Repository: field-notes", "https://code.example/field-notes"));
        development.Shortcuts.Add(new("Open issues", "https://issues.example/"));
        development.Note = "Check the empty states at 200 %.\nAsk about the icon for sleeping tabs.";

        research.Tabs.Add(Page("A survey of quiet interfaces", "https://papers.example/quiet"));
        research.Tabs.Add(Page("Library catalogue", "https://library.example/search"));
        study.Tabs.Add(Page("Linear algebra, week 4", "https://learn.example/algebra/4"));

        var session = new Session(all, development.Id);
        session.Select(development.Tabs.First(t => t.IsHome));
        session.Add(session.Bookmarks, "Trail map", "https://maps.example/ridge-loop");
        session.Add(session.Bookmarks, "Library catalogue", "https://library.example/search");
        session.Add(session.Bookmarks, "Handbook", "https://docs.example/");
        session.Add(session.Reading, "Linear algebra, week 4", "https://learn.example/algebra/4");
        session.Add(session.Reading, "Release notes", "https://news.example/releases");
        session.Add(session.Reading, "A survey of quiet interfaces", "https://papers.example/quiet");
        return session;
    }
}
