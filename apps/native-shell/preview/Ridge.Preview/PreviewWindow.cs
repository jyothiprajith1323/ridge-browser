using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Ridge.Experience;
using Ridge.Presentation;

namespace Ridge.Preview;

/// <summary>The chrome above a strip that always says this is a preview. The strip cannot be closed.</summary>
internal sealed class PreviewFrame : DockPanel
{
    public BrowserShell Chrome { get; }

    public PreviewFrame(ShellModel shell)
    {
        Chrome = new BrowserShell(shell);
        ((SyntheticEngine)shell.Engine).Attach(Chrome.Stage);
        SetResourceReference(BackgroundProperty, "Bg");
        var strip = new Border { Height = 24, BorderThickness = new(0, 1, 0, 0), Padding = new(16, 0, 16, 0) };
        strip.SetResourceReference(Border.BackgroundProperty, "Bg");
        strip.SetResourceReference(Border.BorderBrushProperty, "Divider");
        var words = new TextBlock { Text = "DESIGN PREVIEW: pages, sound, sleep and loading are simulated. No page engine, no network.", TextTrimming = TextTrimming.CharacterEllipsis };
        words.SetResourceReference(StyleProperty, "Label");
        words.SetResourceReference(TextBlock.ForegroundProperty, "Alert");
        strip.Child = words;
        SetDock(strip, Dock.Bottom);
        Children.Add(strip);
        Children.Add(Chrome);
    }
}

/// <summary>What stands where a web page would be. It says so, and is drawn plainly so nobody takes it for one.</summary>
internal sealed class SamplePage : Border
{
    private readonly TextBlock title = new() { FontSize = 28, FontWeight = FontWeights.SemiBold, Margin = new(0, 12, 0, 24), TextWrapping = TextWrapping.Wrap };

    public string Title { set => title.Text = value; }

    /// <param name="follow">A link was used: its address, and whether Shift was held.</param>
    public SamplePage(Action<string, bool> follow)
    {
        SetResourceReference(BackgroundProperty, "Surface");
        Focusable = true;
        System.Windows.Automation.AutomationProperties.SetName(this, "Sample page");
        var page = new StackPanel { MaxWidth = 680, Margin = new(40, 48, 40, 40) };
        Child = new ScrollViewer { Content = page };
        var label = new TextBlock { Text = "SAMPLE PAGE, DRAWN BY THE PREVIEW" };
        label.SetResourceReference(StyleProperty, "Label");
        page.Children.Add(label);
        page.Children.Add(title);
        foreach (var width in new[] { 1, 0.94, 0.98, 0.6, 0, 0.97, 0.9, 0.99, 0.42 })
        {
            var line = new Border { Height = width == 0 ? 0 : 10, Margin = new(0, 0, 0, 14), CornerRadius = new(2), HorizontalAlignment = HorizontalAlignment.Left, Width = 680 * width };
            line.SetResourceReference(BackgroundProperty, "Hover");
            page.Children.Add(line);
        }
        foreach (var address in new[] { "https://papers.example/quiet", "https://news.example/releases" })
        {
            var link = new Button { Content = $"Sample link to {Entry.HostOf(address)}", HorizontalAlignment = HorizontalAlignment.Left, Margin = new(-12, 4, 0, 0) };
            link.SetResourceReference(StyleProperty, "Quiet");
            link.Click += (_, _) => follow(address, System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Shift);
            page.Children.Add(link);
        }
    }
}

internal sealed class PreviewWindow : Window
{
    private readonly PreviewFrame frame;

    public PreviewWindow(ShellModel shell, Action save)
    {
        Title = "Ridge design preview";
        (Width, Height, MinWidth, MinHeight) = (1280, 800, 480, 360);
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Bg");
        var chrome = new WindowChrome
        {
            CaptionHeight = 48, ResizeBorderThickness = new(6), GlassFrameThickness = new(0, 0, 0, 1), CornerRadius = new(0), UseAeroCaptionButtons = false,
        };
        WindowChrome.SetWindowChrome(this, chrome);
        // The part to drag the window by is as tall as the top row, whatever the size of the interface.
        void Tall() => chrome.CaptionHeight = 48 * double.Parse(shell.Settings["accessibility.scale"], System.Globalization.CultureInfo.InvariantCulture) / 100;
        shell.Settings.Changed += _ => Tall();
        Tall();
        Content = frame = new PreviewFrame(shell);
        // A maximised window without a system frame reaches past the screen by the frame's width.
        StateChanged += (_, _) => frame.Margin = new(WindowState == WindowState.Maximized ? 8 : 0);
        frame.Chrome.SettingsScreen.ChoosePicture = Choose;

        var later = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        later.Tick += (_, _) => { later.Stop(); save(); };
        shell.Session.Changed += () => { later.Stop(); later.Start(); };
        Closing += (_, _) => { later.Stop(); save(); };
    }

    private bool Choose()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Picture for the home screen", Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp", CheckFileExists = true };
        if (dialog.ShowDialog(this) != true) return false;
        if (frame.Chrome.HomeScreen.ShowPicture(dialog.FileName)) return true;
        frame.Chrome.Shell.Say("That file could not be read as a picture.", alert: true);
        return false;
    }
}
