using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ridge.Experience;

namespace Ridge.Presentation.Views;

/// <summary>What a new tab shows. Drawn by Ridge, so it loads nothing and contacts nobody.</summary>
public partial class HomeView : UserControl
{
    private readonly DispatcherTimer minute = new(DispatcherPriority.Background);
    private ShellModel? shell;
    private bool filling;
    private readonly ObservableCollection<Tab> recent = [];
    private readonly ObservableCollection<Link> reading = [];

    /// <summary>The time shown. Replaced when screenshots are taken, so that they are repeatable.</summary>
    public static Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public HomeView()
    {
        InitializeComponent();
        (Recent.ItemsSource, Reading.ItemsSource) = (recent, reading);
        minute.Tick += (_, _) => Tick();
        // One wake a minute, and none while the home screen is not on screen.
        IsVisibleChanged += (_, _) => { if (IsVisible) { Tick(); Fill(); } else minute.Stop(); };
        Unloaded += (_, _) => minute.Stop();
        SizeChanged += (_, _) => Shape();
        PreviewTextInput += OnType;
        DataContextChanged += (_, e) => Connect(e.NewValue as ShellModel);
    }

    private void Connect(ShellModel? model)
    {
        shell = model;
        if (model is null) return;
        Note.Tag = model.Saves ? "Kept with this workspace, unencrypted" : "For this workspace, until Ridge closes";
        void Keys() => AskKeys.Text = model.Settings.Keys.Shown("view.palette");
        model.Settings.Keys.Changed += Keys;
        Keys();
        // While it is hidden nothing is filled in: that is done when it is shown.
        model.Session.Changed += () => { if (IsVisible) Fill(); };
        model.Session.PropertyChanged += (_, e) => { if (IsVisible && e.PropertyName == nameof(Session.Current)) Fill(); };
        model.PropertyChanged += OnShell;
        model.Settings.Changed += _ => Shape();
        Fill();
        Tick();
        Shape();
    }

    private void OnShell(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellModel.Focus)) Shape();
    }

    private void Tick()
    {
        var now = Now();
        Clock.Text = now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        AutomationProperties.SetName(Clock, now.ToShortTimeString());
        Date.Text = now.ToString("dddd, d MMMM", System.Globalization.CultureInfo.CurrentCulture);
        minute.Interval = TimeSpan.FromSeconds(61 - now.Second);
        if (IsVisible) minute.Start();
    }

    private void Fill()
    {
        if (shell is null) return;
        var here = shell.Session.Current;
        // Kept in step, not replaced: a page loading behind this would otherwise take the focus from a row.
        Sidebar.Sync(recent, [.. here.Tabs.Reverse().Concat(here.Closed).Where(t => !t.IsHome).DistinctBy(t => t.Address).Take(4)]);
        NoRecent.Visibility = Recent.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Sidebar.Sync(reading, [.. shell.Session.Reading.Where(l => !l.Done).Take(3)]);
        NoReading.Visibility = Reading.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShortcutsLabel.Text = $"SHORTCUTS IN {here.Name.ToUpperInvariant()}";
        NoteLabel.Text = $"NOTE FOR {here.Name.ToUpperInvariant()}";
        if (Note.Text.Replace("\r\n", "\n") == here.Note) return;
        filling = true;
        Note.Text = here.Note;
        filling = false;
    }

    /// <summary>One column below 720 units, tighter margins below 560, and only the essentials in focus mode.</summary>
    private void Shape()
    {
        if (shell is null) return;
        var set = shell.Settings;
        var focus = shell.Focus;
        Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

        var small = ActualWidth is > 0 and < 560 || ActualHeight is > 0 and < 420;
        var one = ActualWidth is > 0 and < 720 || focus;
        Column.Margin = small ? new(20, 24, 20, 24) : new(40, 56, 40, 40);
        Column.MaxWidth = focus ? 640 : 920;
        Wordmark.Pitch = small ? 4 : 7;
        Clock.Pitch = focus ? 9 : small ? 3 : 4;
        Ask.Margin = new(0, small ? 20 : 32, 0, 0);

        Clock.Visibility = If(set.On("appearance.clock") || focus);
        Date.Visibility = If(set.On("appearance.date"));
        Wordmark.Visibility = If(!focus);
        Spaces.Visibility = Left.Visibility = If(!focus);
        Grid.SetColumn(Time, focus ? 0 : 1);
        Grid.SetColumnSpan(Time, focus ? 2 : 1);
        Clock.HorizontalAlignment = Date.HorizontalAlignment = focus ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        foreach (var part in new UIElement[] { ReadingLabel, Reading }) part.Visibility = If(!focus);
        NoReading.Visibility = If(!focus && Reading.Items.Count == 0);
        LeaveFocus.Visibility = If(focus);

        Gap.Width = new(one ? 0 : 32);
        Second.Width = one ? new(0) : new(1, GridUnitType.Star);
        Grid.SetColumn(Right, one ? 0 : 2);
        Grid.SetRow(Right, one ? 1 : 0);
        Right.Margin = new(0, one && !focus ? 28 : 0, 0, 0);
        Note.Height = focus ? 220 : 132;

        var background = set["appearance.background"];
        Drawn.Kind = background is "ridge" or "dots" && !focus ? background : "none";
        var picture = background == "image" && Picture.Source is not null && !focus;
        Picture.Visibility = Shade.Visibility = If(picture);
    }

    /// <summary>
    /// Show a picture behind the home screen, darkened so that text keeps its contrast. It is decoded once at
    /// screen size and is not copied or uploaded. False when it cannot be read as a picture.
    /// </summary>
    public bool ShowPicture(string path)
    {
        try
        {
            if (new FileInfo(path).Length > 40 * 1024 * 1024) return false;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.DecodePixelWidth = 2560;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            Picture.Source = image;
            Shape();
            return true;
        }
        catch (Exception error) when (error is IOException or NotSupportedException or UriFormatException or UnauthorizedAccessException or ArgumentException or FileFormatException)
        {
            return false;
        }
    }

    /// <summary>Typing with nothing focused starts a search.</summary>
    private void OnType(object sender, TextCompositionEventArgs e)
    {
        if (e.OriginalSource is TextBox || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
        e.Handled = true;
        shell!.Search(e.Text);
    }

    private void OnNote(object sender, TextChangedEventArgs e)
    {
        if (filling || shell is null) return;
        shell.Session.Current.Note = Note.Text.Replace("\r\n", "\n");
        shell.Session.Touch();
    }

    private void OnWorkspace(object sender, RoutedEventArgs e) => shell!.Switch((Workspace)((FrameworkElement)sender).DataContext);

    private void OnLink(object sender, RoutedEventArgs e)
    {
        switch (((FrameworkElement)sender).DataContext)
        {
            case Tab tab when shell!.Session.Home(tab) is not null: shell.Pick(tab); break;
            case Tab tab: shell!.Reopen(tab); break;
            case Link link: shell!.OpenIn(link.Address, link.Title); break;
        }
    }

    internal void FocusFirst() => Ask.Focus();
}
