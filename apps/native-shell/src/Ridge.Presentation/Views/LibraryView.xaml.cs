using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ridge.Experience;

namespace Ridge.Presentation.Views;

/// <summary>Bookmarks, reading list, history, downloads and recently closed tabs: one list, five contents.</summary>
public partial class LibraryView : UserControl
{
    private ShellModel? shell;
    private readonly ObservableCollection<object> entries = [];

    public static readonly DependencyProperty IsReadingProperty = DependencyProperty.Register(nameof(IsReading), typeof(bool), typeof(LibraryView));
    public bool IsReading { get => (bool)GetValue(IsReadingProperty); set => SetValue(IsReadingProperty, value); }

    private sealed record Kind(string Title, string Summary, string Picture, string None, string How, string Clear);

    private static readonly Dictionary<Surface, Kind> Kinds = new()
    {
        [Surface.Bookmarks] = new("Bookmarks", "Saved on this computer, unencrypted. Every workspace shares them.", "star",
            "No bookmarks yet", "Use the save button in the address bar to keep a page here.", ""),
        [Surface.Reading] = new("Reading list", "Pages to come back to. Only the address is saved, not the page.", "book",
            "Nothing to read", "Use the save button in the address bar to keep a page for later.", ""),
        [Surface.History] = new("History", "Pages opened since Ridge started. It is never written to disk.", "empty",
            "No history", "Pages you open appear here until Ridge closes.", "save.clearhistory"),
        [Surface.Downloads] = new("Downloads", "Ridge refuses every download for now.", "download",
            "Downloads are refused", "Pages cannot save files to this computer, so there is nothing to list.", ""),
        [Surface.Closed] = new("Recently closed", "", "empty",
            "No closed tabs", "The last 25 tabs closed in this workspace appear here until Ridge closes.", "save.clearclosed"),
    };

    public LibraryView()
    {
        InitializeComponent();
        Entries.ItemsSource = entries;
        DataContextChanged += (_, e) =>
        {
            shell = e.NewValue as ShellModel;
            if (shell is null) return;
            shell.PropertyChanged += OnShell;
            shell.Session.Changed += () => { if (IsVisible) Fill(); };
            shell.Session.PropertyChanged += (_, _) => { if (IsVisible) Fill(); };
        };
        IsVisibleChanged += (_, _) => { if (IsVisible) Fill(); };
    }

    private void OnShell(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShellModel.Surface)) return;
        Filter.Text = "";
        if (IsVisible) Fill();
    }

    private ObservableCollection<Link>? List => shell!.Surface switch
    {
        Surface.Bookmarks => shell.Session.Bookmarks,
        Surface.Reading => shell.Session.Reading,
        Surface.History => shell.Session.History,
        _ => null,
    };

    private void Fill()
    {
        if (shell is null || !Kinds.TryGetValue(shell.Surface, out var kind)) return;
        IsReading = shell.Surface == Surface.Reading;
        AutomationProperties.SetName(this, kind.Title);
        AutomationProperties.SetName(Entries, kind.Title);
        Heading.Text = kind.Title;
        Summary.Text = shell.Surface == Surface.Closed ? $"In {shell.Session.Current.Name}. Kept until Ridge closes." : shell.Saves ? kind.Summary : shell.Surface switch
        {
            Surface.Bookmarks => "Every workspace shares them. Ridge forgets them when it closes.",
            Surface.Reading => "Pages to come back to. Ridge forgets them when it closes.",
            _ => kind.Summary,
        };
        var words = Palette.Words(Filter.Text);
        List<object> all = shell.Surface == Surface.Closed ? [.. shell.Session.Current.Closed] : [.. (IEnumerable<object>?)List ?? []];
        var shown = all.Where(o => Palette.Match(words, o is Tab t ? $"{t.Title} {t.Host}" : $"{((Link)o).Title} {((Link)o).Host}")).ToList();
        Sidebar.Sync(entries, shown);
        Filter.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Entries.Visibility = shown.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Empty.Tag = kind.Picture;
        Empty.Header = all.Count > 0 ? "No match" : kind.None;
        Empty.Content = all.Count > 0 ? "Nothing here has that name or site." : kind.How;
        ClearButton.Visibility = kind.Clear.Length > 0 && all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Content = shell.Surface == Surface.History ? "Clear history" : "Forget all";
    }

    private void OnClose(object sender, RoutedEventArgs e) => shell!.Leave();
    private void OnFilter(object sender, TextChangedEventArgs e)
    {
        Fill();
        if (Filter.Text.Length > 0) SettingsView.Tell(Filter, entries.Count switch { 0 => "No match", 1 => "1 match", var n => $"{n} matches" });
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        switch (((FrameworkElement)sender).DataContext)
        {
            case Tab tab: shell!.Reopen(tab); break;
            case Link link: shell!.OpenIn(link.Address, link.Title); break;
        }
    }

    private void OnRead(object sender, RoutedEventArgs e)
    {
        var link = (Link)((FrameworkElement)sender).DataContext;
        link.Done = !link.Done;
        shell!.Session.Touch();
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        var item = ((FrameworkElement)sender).DataContext;
        var at = Entries.Items.IndexOf(item);
        if (item is Tab tab) { shell!.Session.Current.Closed.Remove(tab); shell.Session.Touch(); }
        else if (item is Link link && List is { } list) shell!.Session.Remove(list, link);
        shell!.Say($"Removed {(item as Tab)?.Title ?? (item as Link)?.Title}.");
        // The button that had focus is gone, so the next row gets it, or the filter.
        UpdateLayout();
        var next = Entries.Items.Count > 0 ? Entries.ItemContainerGenerator.ContainerFromIndex(Math.Min(at, Entries.Items.Count - 1)) : null;
        if (next is not null && Sidebar.FindIn<Button>(next) is { } button) button.Focus(); else FocusFirst();
    }

    private void OnClear(object sender, RoutedEventArgs e)
    {
        shell!.Run(Kinds[shell.Surface].Clear);
        Fill();
        FocusFirst();
    }

    internal void FocusFirst()
    {
        if (Filter.IsVisible) Filter.Focus();
        else MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.First));
    }
}
