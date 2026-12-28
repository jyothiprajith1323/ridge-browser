using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Ridge.Experience;
using Ridge.Presentation.Controls;

namespace Ridge.Presentation.Views;

/// <summary>
/// The parts of the Profiles and Assistants settings that change while they are open. A control is made only for
/// something that works; what the window may not do is shown as the command to run.
/// </summary>
internal sealed class PeoplePages(ShellModel shell, Action<string[]> redraw)
{
    private const int HistoryShown = 40;
    /// <summary>What the person has opened, so that it stays open when the page is drawn again.</summary>
    private readonly HashSet<string> open = [];

    private static TextBlock Text(string text, string? style = null)
    {
        var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
        if (style is not null) block.SetResourceReference(FrameworkElement.StyleProperty, style);
        return block;
    }

    private static TextBlock Head(string text)
    {
        var head = Text(text, "Section");
        head.Margin = new(0, 24, 0, 8);
        return head;
    }

    /// <summary>Words on the left, what can be done on the right, or under them when there is no room.</summary>
    private static Border Line(FrameworkElement words, params UIElement[] tools)
    {
        var right = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var tool in tools) right.Children.Add(tool);
        var row = new Grid { Margin = new(0, 10, 0, 10) };
        row.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        row.RowDefinitions.Add(new() { Height = GridLength.Auto });
        row.RowDefinitions.Add(new() { Height = GridLength.Auto });
        words.VerticalAlignment = VerticalAlignment.Center;
        words.Margin = new(0, 0, 16, 0);
        row.Children.Add(words);
        row.Children.Add(right);
        row.SizeChanged += (_, _) =>
        {
            var under = row.ActualWidth is > 0 and < 480;
            Grid.SetRow(right, under ? 1 : 0);
            Grid.SetColumn(right, under ? 0 : 1);
            Grid.SetColumnSpan(right, under ? 2 : 1);
            right.Margin = new(0, under ? 8 : 0, 0, 0);
        };
        Grid.SetColumn(right, 1);
        var frame = new Border { BorderThickness = new(0, 1, 0, 0), Child = row };
        frame.SetResourceReference(Border.BorderBrushProperty, "Divider");
        return frame;
    }

    private static StackPanel Words(string title, string about, bool mono = false)
    {
        var name = Text(title);
        if (mono) name.SetResourceReference(TextBlock.FontFamilyProperty, "Mono");
        return about.Length == 0 ? new() { Children = { name } } : new() { Children = { name, Text(about, "Small") } };
    }

    private static Button Tool(string word, string name, string style = "Secondary")
    {
        var button = new Button { Content = word, Height = 30, MinHeight = 30, Margin = new(8, 2, 0, 2) };
        button.SetResourceReference(FrameworkElement.StyleProperty, style);
        AutomationProperties.SetName(button, name);
        return button;
    }

    /// <summary>
    /// One change. While it waits the button says so, keeps its name and stays enabled: a disabled one would lose the
    /// keyboard. A second press asks for nothing. The answer can come much later, so it never moves the focus here.
    /// </summary>
    private Button Change(string word, string name, Func<Task<string?>> run, string done, string style = "Secondary")
    {
        var button = Tool(word, name, style);
        if (shell.Waiting(name)) Wait(button, "Waiting…");
        button.Click += async (_, _) => await shell.Do(name, run, done);
        return button;
    }

    private static void Wait(Button button, string word)
    {
        button.Content = word;
        AutomationProperties.SetItemStatus(button, "Waiting for an answer");
    }

    /// <summary>What the window may not do itself: it hands over the command, and says so.</summary>
    private FrameworkElement Give(string word, string name, string? command)
    {
        if (command is null) return Text("In a terminal only", "Small");
        var button = Tool(word, name, "Quiet");
        button.ToolTip = $"Copies: {command}\nRidge asks you to type an answer there.";
        AutomationProperties.SetHelpText(button, $"Copies the command {command}. Run it in PowerShell.");
        button.Click += (_, _) =>
        {
            var copied = shell.Copier?.Invoke(command) == true;
            shell.Say(copied ? $"Copied “{command}”. Run it in PowerShell, where Ridge asks you to confirm." : $"The clipboard is not available. The command is: {command}");
        };
        return button;
    }

    // Welcome

    /// <summary>What is different here from other browsers, in the words that are true for this host.</summary>
    public IEnumerable<FrameworkElement> Welcome()
    {
        yield return Head("GOOD TO KNOW");
        yield return Line(Words("Find anything", "Tabs in every workspace, saved pages, notes and every command."), Text(shell.Settings.Keys.Shown("view.palette"), "Label"));
        yield return Line(Words("Workspaces", "Each has its own tabs, shortcuts and note. They separate work, not data: all of them share one profile."));
        yield return Line(Words("Which site you are on", "The name above the page comes from Ridge, never from the page. Look at it before you type anything private."));
        yield return Line(Words("What is kept", shell.Saves ? "Tabs, notes and saved pages, on this computer and unencrypted. History is not kept." : "Nothing. This version forgets everything when it closes, these choices too."));
        var start = Tool("Start", "Start using Ridge", "Primary");
        start.Click += (_, _) => shell.Page();
        yield return new WrapPanel { Margin = new(-8, 16, 0, 0), Children = { start } };
    }

    // Profiles

    private Button Asks(string word, string name, ProfileRow? to)
    {
        var button = Tool(word, name);
        button.Click += (_, _) => shell.AskSwitch(to);
        return button;
    }

    public IEnumerable<FrameworkElement> Profiles()
    {
        var profiles = shell.Profiles;
        var able = profiles.Abilities;
        if (able != ProfileAbility.None)
        {
            yield return Head("PROFILES");
            foreach (var profile in profiles.All)
            {
                var current = profile.Id == profiles.CurrentId;
                var about = profile.Damaged ? "Damaged. It cannot be opened, and nothing in it was changed." : profile.Temporary ? "Temporary. Removed when it closes." : "Kept on this computer.";
                var tools = new List<UIElement>();
                if (able.HasFlag(ProfileAbility.Rename) && !profile.Temporary && !profile.Damaged)
                {
                    var rename = Tool("Rename", $"Rename {profile.Name}", "Quiet");
                    rename.Click += (_, _) => shell.NameProfile(profile);
                    tools.Add(rename);
                }
                if (current)
                {
                    var here = Text("OPEN NOW", "Label");
                    here.Margin = new(12, 0, 0, 0);
                    tools.Add(here);
                }
                else if (able.HasFlag(ProfileAbility.Switch) && !profile.Damaged)
                    tools.Add(Asks("Switch", $"Switch to {profile.Name}", profile));
                yield return Line(Words(profile.Name, about), [.. tools]);
            }
            var actions = new WrapPanel { Margin = new(-8, 12, 0, 0) };
            if (able.HasFlag(ProfileAbility.Create))
            {
                var create = Tool("New profile", "New profile");
                create.Click += (_, _) => shell.NameProfile(null);
                actions.Children.Add(create);
            }
            if (able.HasFlag(ProfileAbility.Guest))
                actions.Children.Add(Asks("Guest session", "Start a guest session", null));
            yield return actions;
        }
        if (profiles.Move is { } move)
        {
            yield return Head("YOUR ACCOUNTS");
            yield return Line(Words($"{move.SignedIn} of {move.Total} signed in", "Your own checklist. Ridge counts what you ticked; it does not know your accounts."), Text($"{move.Left} left", "Small"));
            if (move.Skipped > 0) yield return Line(Words("Skipped", "You chose not to move these."), Text($"{move.Skipped}"));
            if (move.Failed > 0) yield return Line(Words("Did not work", "Try these again, or skip them."), Text($"{move.Failed}"));
        }
    }

    // Assistants

    public IEnumerable<FrameworkElement> Assistants()
    {
        var all = shell.Assistants;
        if (all.Unavailable is { } why)
        {
            yield return Head("CONNECTED ASSISTANTS");
            yield return Text(why, "Small");
            if (all.CanStop) yield return Stop(all);
            yield break;
        }
        yield return Head("CONNECTED ASSISTANTS");
        if (all.All.Count == 0) { yield return Text("No assistant is set up to keep drafts.", "Small"); yield break; }

        yield return Stop(all);
        foreach (var assistant in all.All)
            foreach (var part in One(assistant)) yield return part;

        yield return Head("ACTIVITY");
        if (all.History.Count == 0) { yield return Text("Nothing has happened yet.", "Small"); yield break; }
        yield return Text("What was done, never what was written. Titles, text and addresses are not recorded.", "Small");
        foreach (var row in Folded("activity", $"Last {Math.Min(HistoryShown, all.History.Count)} actions", () => all.History.Take(HistoryShown).Select(Happened))) yield return row;
    }

    private Border Stop(IAssistants all)
    {
        var stop = Tool(all.Off ? "Stopped" : "Stop now", "Stop assistants that use Ridge", "Danger");
        Act.SetId(stop, "assistant.stop");
        if (shell.Waiting("assistant.stop")) Wait(stop, "Stopping…");
        return Line(Words("Emergency stop", "Stops assistants that use Ridge on Windows. They stay off until you switch them on in a terminal."), stop);
    }

    private static string When(DateTimeOffset time)
    {
        var local = time.ToLocalTime();
        return local.Date == DateTimeOffset.Now.Date ? $"{local:t}" : $"{local:d MMM}, {local:t}";
    }

    private static FrameworkElement Happened(Activity row)
    {
        var item = row.Item is { } number ? $" {number}" : "";
        var outcome = Text(row.Outcome, "Small");
        if (row.Outcome != "ok") outcome.SetResourceReference(TextBlock.ForegroundProperty, "Alert");
        return Line(Words($"{row.Action}{item}", $"{When(row.Time)} · {(row.Who == "assistant" ? row.Name : row.Who == "owner" ? "You" : "Ridge")} · {row.Profile}", mono: true), outcome);
    }

    private IEnumerable<FrameworkElement> One(AssistantRow who)
    {
        var (name, profile) = (who.Name, who.Profile);
        var full = $"{name} in {profile}";
        var calls = shell.Assistants;
        var state = who.State switch { AssistantState.Connected => "Connected", AssistantState.Idle => "Not connected", _ => "Switched off" };
        var title = Words(name, $"{state} · profile {profile}{(who.LastUsed is { } used ? $" · last used {When(used)}" : "")}", mono: true);
        AutomationProperties.SetHeadingLevel(title.Children[0], AutomationHeadingLevel.Level2);
        var tools = new List<UIElement>();
        if (who.State == AssistantState.Connected)
            tools.Add(Change("Disconnect", $"Disconnect {full}", () => calls.Disconnect(name, profile), $"{full} is disconnected. Its drafts stay. It may start again by itself: to keep it out, switch it off."));
        tools.Add(who.State == AssistantState.Off
            ? Give("Copy command to switch on", $"Copy the command to switch on {name}", Widening.On(calls.Program, name))
            : Change("Switch off", $"Switch off {name}", () => calls.SwitchOff(name), $"{name} is off in every profile."));
        var head = Line(title, [.. tools]);
        head.Margin = new(0, 16, 0, 0);
        yield return head;

        yield return Line(Words("Read-only", who.ReadOnly ? "On. Tools that change something are hidden and refused." : "Off. It can use the tools below that change something."),
            who.ReadOnly ? Give("Copy command to end it", $"Copy the command to end read-only for {full}", Widening.Write(calls.Program, name, profile))
                : Change("Make read-only", $"Make {full} read-only", () => calls.MakeReadOnly(name, profile), $"{full} is read-only now."));

        var allowed = who.Permissions.Count(p => p.Allowed);
        foreach (var row in Folded($"{full}/permissions", $"Permissions: {allowed} of {who.Permissions.Count} given to {full}", () => who.Permissions.Select(p =>
            Line(Words(p.Title, p.About), p.Allowed
                ? Change("Take away", $"Take away {p.Title} from {full}", () => calls.Deny(name, profile, p.Id), $"{full} has no {p.Title.ToLowerInvariant()} permission now.")
                : Give("Copy command to give", $"Copy the command to give {p.Title} to {full}", Widening.Allow(calls.Program, name, profile, p.Id)))))) yield return row;

        var usable = who.Tools.Count(t => t.Usable);
        foreach (var row in Folded($"{full}/tools", $"Tools: {usable} of {who.Tools.Count} usable by {full}", () => who.Tools.Select(t =>
            Line(Words(t.Id, $"{(t.Writes ? "Changes something" : "Only reads")}. {(t.Usable ? "Usable now" : t.On ? "Not usable: a permission, read-only or the main switch stops it" : "Switched off")}.", mono: true), t.On
                ? Change("Switch off", $"Switch off {t.Id} for {full}", () => calls.ToolOff(name, profile, t.Id), $"{t.Id} is off for {full}.")
                : Give("Copy command to switch on", $"Copy the command to switch on {t.Id} for {full}", Widening.Tool(calls.Program, name, profile, t.Id)))))) yield return row;

        foreach (var row in Folded($"{full}/limits", $"Daily limits of {full}", () => who.Limits.Select(l => Limited(full, name, profile, l)))) yield return row;
    }

    private FrameworkElement Limited(string full, string name, string profile, Limit limit)
    {
        var field = new TextBox { Width = 84, Height = 30, MinHeight = 30, MaxLength = 7, Margin = new(8, 2, 0, 2) };
        field.SetResourceReference(FrameworkElement.StyleProperty, "Field");
        AutomationProperties.SetName(field, $"New daily {limit.Id} limit of {full}");
        AutomationProperties.SetHelpText(field, $"A whole number below {limit.Most}");
        var id = $"Lower the {limit.Id} limit of {full}";
        var lower = Tool("Lower", id);
        if (shell.Waiting(id)) Wait(lower, "Waiting…");
        async Task Run()
        {
            if (!int.TryParse(field.Text, System.Globalization.NumberStyles.None, null, out var most) || most >= limit.Most)
            {
                shell.Say($"Type a whole number below {limit.Most}. Raising a limit needs a terminal.", alert: true);
                field.Focus();
                return;
            }
            // A page with a number being typed is not drawn again, so the number goes once it is asked for.
            if (!shell.Waiting(id)) field.Clear();
            await shell.Do(id, () => shell.Assistants.Lower(name, profile, limit.Id, most), $"The {limit.Id} limit of {full} is {most} a day now.");
        }
        lower.Click += async (_, _) => await Run();
        field.PreviewKeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await Run(); } };
        return Line(Words(limit.Id, $"{limit.Used:N0} of {limit.Most:N0} used today", mono: true), field, lower);
    }

    /// <summary>A line that opens and closes what is under it.</summary>
    private IEnumerable<FrameworkElement> Folded(string id, string title, Func<IEnumerable<FrameworkElement>> inside)
    {
        var shown = open.Contains(id);
        var words = new StackPanel { Orientation = Orientation.Horizontal, Children = { new Icon { Kind = shown ? "down" : "right" }, new TextBlock { Text = title, Margin = new(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis } } };
        var fold = new Button { Content = words, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new(8, 0, 8, 0), Height = 36, Margin = new(-8, 0, 0, 0) };
        fold.SetResourceReference(FrameworkElement.StyleProperty, "Quiet");
        AutomationProperties.SetName(fold, $"{title}, {(shown ? "expanded" : "collapsed")}");
        fold.Click += (_, _) =>
        {
            if (!open.Remove(id)) open.Add(id);
            redraw([$"{title}, {(shown ? "collapsed" : "expanded")}"]);
        };
        yield return fold;
        if (!shown) yield break;
        var list = new StackPanel { Margin = new(24, 0, 0, 8) };
        foreach (var part in inside()) list.Children.Add(part);
        yield return list;
    }

    /// <summary>For the drawn scenes.</summary>
    internal void Open(string id) => open.Add(id);
}
