using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Ridge.Experience;

namespace Ridge.Presentation.Views;

/// <summary>The palette, tab search, workspace editor and delete question. One is open at a time.</summary>
public partial class Overlays : UserControl
{
    private ShellModel? shell;

    public Overlays()
    {
        InitializeComponent();
        Icons.ItemsSource = Looks.Icons;
        Colours.ItemsSource = Looks.Colours;
        DataContextChanged += (_, e) =>
        {
            shell = e.NewValue as ShellModel;
            if (shell is null) return;
            shell.PropertyChanged += OnShell;
            Fill();
        };
    }

    private void OnShell(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellModel.Overlay)) Fill();
        if (e.PropertyName == nameof(ShellModel.Switching) && shell!.Switching) Closing();
    }

    private void Fill()
    {
        var open = shell!.Overlay;
        Visibility If(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
        Visibility = If(open != Overlay.None);
        Finder.Visibility = If(open is Overlay.Palette or Overlay.TabSearch or Overlay.Beside);
        Editor.Visibility = If(open is Overlay.WorkspaceEditor or Overlay.ProfileName);
        foreach (var part in new UIElement[] { PictureName, Icons, ColourName, Colours }) part.Visibility = If(open == Overlay.WorkspaceEditor);
        Question.Visibility = If(open is Overlay.DeleteWorkspace or Overlay.SwitchProfile);
        switch (open)
        {
            case Overlay.Palette or Overlay.TabSearch or Overlay.Beside:
                Query.Tag = open switch
                {
                    Overlay.TabSearch => "Search open tabs in every workspace", Overlay.Beside => "Choose the tab to open beside this page",
                    _ => "Search tabs, saved pages, notes and commands",
                };
                AutomationProperties.SetName(Query, (string)Query.Tag);
                Query.Text = shell.Seed;
                Query.CaretIndex = Query.Text.Length;
                Find();
                break;
            case Overlay.WorkspaceEditor:
                var w = shell.Editing;
                AutomationProperties.SetName(WorkspaceName, "Workspace name");
                AutomationProperties.SetName(Editor, w is null ? "New workspace" : "Edit workspace");
                EditorTitle.Text = w is null ? "New workspace" : "Edit workspace";
                AutomationProperties.SetHelpText(WorkspaceName, EditorTitle.Text);
                Save.Content = w is null ? "Create" : "Save";
                Save.IsEnabled = true;
                WorkspaceName.Text = w?.Name ?? "";
                Icons.SelectedItem = w?.Icon ?? "star";
                Colours.SelectedItem = w?.Colour ?? "white";
                Problem.Text = "";
                break;
            case Overlay.ProfileName:
                AutomationProperties.SetName(WorkspaceName, "Profile name");
                AutomationProperties.SetName(Editor, shell.Renaming is null ? "New profile" : "Rename profile");
                EditorTitle.Text = shell.Renaming is null ? "New profile" : "Rename profile";
                AutomationProperties.SetHelpText(WorkspaceName, EditorTitle.Text);
                Save.Content = shell.Renaming is null ? "Create" : "Save";
                Save.IsEnabled = true;
                WorkspaceName.Text = shell.Renaming?.Name ?? "";
                Problem.Text = "";
                break;
            case Overlay.DeleteWorkspace:
                var doomed = shell.Editing!;
                var tabs = doomed.Tabs.Count;
                var lost = new List<string> { tabs == 1 ? "1 open tab" : $"{tabs} open tabs" };
                if (doomed.Shortcuts.Count > 0) lost.Add(doomed.Shortcuts.Count == 1 ? "1 shortcut" : $"{doomed.Shortcuts.Count} shortcuts");
                if (doomed.Note.Length > 0) lost.Add("its note");
                QuestionTitle.Text = $"Delete {doomed.Name}?";
                QuestionText.Text = $"This removes {(lost.Count == 1 ? lost[0] : string.Join(", ", lost[..^1]) + " and " + lost[^1])}. You can undo it until Ridge closes. Bookmarks and the reading list stay.";
                Ask("Delete workspace", "Keep workspace", "Delete workspace", "Danger");
                break;
            case Overlay.SwitchProfile:
                QuestionTitle.Text = shell.Target is { } to ? $"Switch to {to.Name}?" : "Start a guest session?";
                QuestionText.Text = shell.SwitchCost;
                Ask("Switch profile", "Stay here", shell.Target is null ? "Start guest session" : "Switch profile", "Primary");
                break;
        }
        FocusFirst();
    }

    private void Ask(string name, string keep, string agree, string style)
    {
        AutomationProperties.SetName(Question, name);
        (Keep.Content, Agree.Content, Keep.IsEnabled) = (keep, agree, true);
        Agree.SetResourceReference(StyleProperty, style);
        AutomationProperties.SetItemStatus(Agree, "");
        // The focus starts on the safe button, so the question is read with it.
        AutomationProperties.SetHelpText(Keep, $"{QuestionTitle.Text} {QuestionText.Text}");
    }

    /// <summary>The answer was yes. The button stays enabled and keeps the focus, and pressing it again does nothing.</summary>
    private void Closing()
    {
        Agree.Focus();
        (Agree.Content, Keep.IsEnabled) = ("Closing the open pages…", false);
        AutomationProperties.SetItemStatus(Agree, "Waiting until the open pages have closed");
    }

    internal void FocusFirst()
    {
        if (!IsVisible) return;
        UpdateLayout();
        switch (shell!.Overlay)
        {
            case Overlay.Palette or Overlay.TabSearch or Overlay.Beside: Query.Focus(); break;
            case Overlay.WorkspaceEditor or Overlay.ProfileName: WorkspaceName.Focus(); WorkspaceName.SelectAll(); break;
            // The safe answer has focus, so Enter by habit keeps the workspace.
            case Overlay.DeleteWorkspace or Overlay.SwitchProfile: Keep.Focus(); break;
        }
    }

    // Finder

    private void Find()
    {
        var hits = Palette.Find(Query.Text, shell!, shell!.Overlay is Overlay.TabSearch or Overlay.Beside);
        if (shell.Overlay == Overlay.Beside) hits = [.. hits.Where(h => h.Target is Tab tab && shell.Partners.Contains(tab))];
        Hits.ItemsSource = hits;
        Hits.SelectedIndex = hits.Count > 0 ? 0 : -1;
        if (hits.Count > 0) Hits.ScrollIntoView(hits[0]); else Foot.Text = "Esc closes";
        Nothing.Visibility = hits.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Nothing.Text = $"Nothing in Ridge matches “{TextRules.Clean(Query.Text, 60)}”. No search engine was asked.";
    }

    /// <summary>The foot promises Enter only when Enter would do something.</summary>
    private void OnPicked(object sender, SelectionChangedEventArgs e) => Foot.Text = Hits.SelectedItem switch
    {
        null => "Esc closes",
        Hit { Off: not null } => "Up and Down choose   Not available now   Esc closes",
        Hit { Kind: HitKind.Sum } => "Up and Down choose   Enter copies   Esc closes",
        _ => "Up and Down choose   Enter opens   Esc closes",
    };

    private void OnQuery(object sender, TextChangedEventArgs e)
    {
        if (shell?.Overlay is not (Overlay.Palette or Overlay.TabSearch or Overlay.Beside)) return;
        Find();
        Speak(Hits.Items.Count == 0 ? "No results" : $"{Hits.Items.Count} results. {((Hit)Hits.SelectedItem).Spoken}");
    }

    private void OnQueryKey(object sender, KeyEventArgs e)
    {
        var by = e.Key switch { Key.Down => 1, Key.Up => -1, Key.PageDown => 8, Key.PageUp => -8, _ => 0 };
        if (by != 0 && Hits.Items.Count > 0)
        {
            e.Handled = true;
            var count = Hits.Items.Count;
            Hits.SelectedIndex = Math.Abs(by) == 1 ? (Hits.SelectedIndex + by + count) % count : Math.Clamp(Hits.SelectedIndex + by, 0, count - 1);
            Hits.ScrollIntoView(Hits.SelectedItem);
            Speak(((Hit)Hits.SelectedItem).Spoken);
        }
        else if (e.Key == Key.Enter && Hits.SelectedItem is Hit hit)
        {
            e.Handled = true;
            shell!.Choose(hit);
        }
    }

    /// <summary>The caret stays in the field, so the chosen row has to be spoken.</summary>
    private void Speak(string text) => UIElementAutomationPeer.FromElement(Query)?.RaiseNotificationEvent(
        AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, "ridge.finder");

    private void OnHit(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        shell!.Choose((Hit)((FrameworkElement)sender).DataContext);
    }

    // Editor

    private void OnName(object sender, TextChangedEventArgs e) => Explain("");

    /// <summary>The field says what is wrong with it, also when the focus comes back to it.</summary>
    private void Explain(string problem)
    {
        Problem.Text = problem;
        AutomationProperties.SetHelpText(WorkspaceName, problem.Length > 0 ? problem : EditorTitle.Text);
    }

    private void OnLook(object sender, SelectionChangedEventArgs e)
    {
        // The pictures are shown in the chosen colour, so the two choices are seen together.
        // Their names as well: in a contrast theme the colours all look the same.
        PictureName.Text = $"Picture: {Icons.SelectedItem}";
        ColourName.Text = $"Colour: {Colours.SelectedItem}";
        if (Colours.SelectedItem is string colour) Icons.SetResourceReference(ForegroundProperty, $"Tint.{colour}");
    }

    private void OnNameKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        OnSave(sender, e);
    }

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (!Save.IsEnabled) return;
        string? problem;
        if (shell!.Overlay == Overlay.ProfileName)
        {
            // Another program does this, so it can take a moment. A second press must not make a second profile.
            var form = shell.Form;
            Save.IsEnabled = false;
            problem = await shell.SaveProfile(WorkspaceName.Text);
            // Another form has its own button state.
            if (shell.Overlay != Overlay.ProfileName || shell.Form != form) return;
            Save.IsEnabled = true;
        }
        else problem = shell.SaveWorkspace(WorkspaceName.Text, (string)Icons.SelectedItem, (string)Colours.SelectedItem);
        if (problem is null) return;
        Explain(problem);
        UIElementAutomationPeer.CreatePeerForElement(Problem)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        WorkspaceName.Focus();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => shell!.Leave();
    private async void OnAgree(object sender, RoutedEventArgs e)
    {
        if (shell!.Overlay == Overlay.SwitchProfile) await shell.ConfirmSwitch(); else shell.ConfirmDelete();
    }

    /// <summary>A click outside closes the palette. A form or a question needs an answer.</summary>
    private void OnOutside(object sender, MouseButtonEventArgs e)
    {
        if (shell!.Overlay is Overlay.Palette or Overlay.TabSearch or Overlay.Beside) shell.Leave();
    }
}
