using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ridge.Experience;
using Ridge.Presentation.Controls;

namespace Ridge.Presentation.Views;

/// <summary>
/// How wide the page is laid out, to see how it looks on another screen. It stands under the page, never over it. The
/// page is not told anything: only its edges move.
/// </summary>
internal sealed class WidthBar : Border
{
    private static readonly (string Word, int Width, string Command)[] Choices = [("Phone", 390, "dev.phone"), ("Tablet", 820, "dev.tablet"), ("Laptop", 1280, "dev.laptop"), ("Full", 0, "dev.full")];
    private readonly ShellModel shell;
    private readonly ListBox choice = new() { VerticalAlignment = VerticalAlignment.Center };
    private bool? wordy;
    private int told;
    private readonly TextBlock label = new() { Text = "PAGE WIDTH", Margin = new(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock size = new() { Margin = new(16, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };

    public WidthBar(ShellModel model)
    {
        shell = model;
        BorderThickness = new(0, 1, 0, 0);
        Padding = new(16, 4, 8, 4);
        SetResourceReference(BorderBrushProperty, "Divider");
        label.SetResourceReference(StyleProperty, "Label");
        size.SetResourceReference(StyleProperty, "Small");
        size.SetResourceReference(TextBlock.FontFamilyProperty, "Mono");
        choice.SetResourceReference(StyleProperty, "Segments");
        AutomationProperties.SetName(choice, "Page width");
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex >= 0 && Choices[choice.SelectedIndex] is var picked && picked.Width != shell.PageWidth) shell.Run(picked.Command);
        };
        var close = new Button { Content = new Icon { Kind = "close" }, Width = 28, Height = 28, MinHeight = 28 };
        close.SetResourceReference(StyleProperty, "IconButton");
        Act.SetId(close, "dev.bar");
        var row = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(close, Dock.Right);
        DockPanel.SetDock(size, Dock.Right);
        foreach (var part in new UIElement[] { close, size, label, choice }) row.Children.Add(part);
        Child = row;
        SizeChanged += (_, _) => Words();
        Words();
    }

    /// <summary>In a narrow window the choices are numbers only. How wide the page really is always stays.</summary>
    private void Words()
    {
        label.Visibility = ActualWidth >= 680 ? Visibility.Visible : Visibility.Collapsed;
        var words = ActualWidth is 0 or >= 520;
        if (words == wordy) return;
        wordy = words;
        choice.ItemsSource = Choices.Select(c => c.Width == 0 ? c.Word : words ? $"{c.Word} {c.Width}" : $"{c.Width}").ToList();
        Choose();
    }

    private void Choose() => choice.SelectedIndex = Array.FindIndex(Choices, c => c.Width == shell.PageWidth);

    public void FocusFirst() => (choice.ItemContainerGenerator.ContainerFromIndex(choice.SelectedIndex) as ListBoxItem)?.Focus();

    /// <param name="page">Where the page is now.</param>
    public void Show(Box page)
    {
        Visibility = shell.ShowsWidthBar ? Visibility.Visible : Visibility.Collapsed;
        Choose();
        size.Text = page.Width < shell.PageWidth ? $"{page.Width:0} of {shell.PageWidth}" : $"{page.Width:0} × {page.Height:0}";
        size.ToolTip = page.Width < shell.PageWidth ? "The window has no room for a wider page" : "Width and height of the page at 100%";
        var words = page.Width < shell.PageWidth ? $"The page is {page.Width:0} wide. The window has no room for {shell.PageWidth}." : $"The page is {page.Width:0} wide.";
        AutomationProperties.SetHelpText(choice, words);
        if (Visibility != Visibility.Visible || told == shell.PageWidth) return;
        told = shell.PageWidth;
        SettingsView.Tell(choice, words);
    }
}
