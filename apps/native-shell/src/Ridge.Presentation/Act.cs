using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using Ridge.Experience;

namespace Ridge.Presentation;

/// <summary>
/// Ties a button to a command: what it does, its accessible name, its tooltip with the key, and whether it can
/// be used now. A disabled button's tooltip says why.
/// </summary>
public static class Act
{
    public static readonly DependencyProperty ShellProperty = DependencyProperty.RegisterAttached("Shell", typeof(ShellModel), typeof(Act),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, (_, _) => CommandManager.InvalidateRequerySuggested()));
    public static ShellModel? GetShell(DependencyObject d) => (ShellModel?)d.GetValue(ShellProperty);
    public static void SetShell(DependencyObject d, ShellModel? value) => d.SetValue(ShellProperty, value);

    public static readonly DependencyProperty IdProperty = DependencyProperty.RegisterAttached("Id", typeof(string), typeof(Act),
        new PropertyMetadata(null, (d, e) => Attach((ButtonBase)d, (string)e.NewValue)));
    public static string GetId(DependencyObject d) => (string)d.GetValue(IdProperty);
    public static void SetId(DependencyObject d, string value) => d.SetValue(IdProperty, value);

    /// <summary>True on the button of the list or settings that is open now.</summary>
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(bool), typeof(Act), new PropertyMetadata(false));
    public static bool GetOn(DependencyObject d) => (bool)d.GetValue(OnProperty);
    public static void SetOn(DependencyObject d, bool value) => d.SetValue(OnProperty, value);

    private static readonly Dictionary<string, Surface> Opens = new()
    {
        ["view.settings"] = Surface.Settings, ["view.bookmarks"] = Surface.Bookmarks, ["view.reading"] = Surface.Reading,
        ["view.history"] = Surface.History, ["view.downloads"] = Surface.Downloads, ["view.closed"] = Surface.Closed,
    };

    private static void Attach(ButtonBase button, string id)
    {
        if (Opens.TryGetValue(id, out var surface))
            button.SetBinding(OnProperty, new Binding(nameof(ShellModel.Surface)) { Converter = new Controls.Is(), ConverterParameter = surface.ToString() });
        button.Command = new Runner(button, id);
        AutomationProperties.SetName(button, Commands.Get(id).Title);
    }

    private sealed class Runner(ButtonBase button, string id) : ICommand
    {
        private (string? Why, string Tip) told = (null, "");

        public bool CanExecute(object? parameter)
        {
            var shell = GetShell(button);
            var now = (Why: shell?.WhyNot(id), Tip: shell?.Settings.Keys.Tip(id) ?? Commands.Get(id).Title);
            var why = now.Why;
            if (now != told)
            {
                // The reason is for everyone, not only for a mouse that waits over the button.
                told = now;
                AutomationProperties.SetHelpText(button, why is null ? "" : why + ".");
                AutomationProperties.SetAcceleratorKey(button, shell?.Settings.Keys.Shown(id) ?? "");
                button.ToolTip = now.Tip + (why is null ? "" : $"\n{why}.");
            }
            return why is null;
        }

        public void Execute(object? parameter) => GetShell(button)?.Run(id);
        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }
    }
}

/// <summary>Key presses in the spelling of <see cref="KeyChoices"/>.</summary>
public static class Keys
{
    public static string Write(Key key, ModifierKeys held) => KeyChoices.Join(
        held.HasFlag(ModifierKeys.Control), held.HasFlag(ModifierKeys.Alt), held.HasFlag(ModifierKeys.Shift),
        // These two have a second name, and either can come back.
        key switch { Key.PageUp => "PageUp", Key.PageDown => "PageDown", _ => key.ToString() });

    /// <summary>The command for a key press, or null.</summary>
    public static string? Find(KeyChoices choices, Key key, ModifierKeys held) =>
        held.HasFlag(ModifierKeys.Windows) ? null : key == Key.F5 && held == ModifierKeys.None ? "go.reload" : choices.Find(Write(key, held));
}

/// <summary>Context menus. Each entry is also a command or a button somewhere else.</summary>
internal static class Menus
{
    /// <summary>The interface size. Menus are windows of their own, so they do not take it from the shell.</summary>
    internal static System.Windows.Media.Transform Larger { get; set; } = System.Windows.Media.Transform.Identity;

    public static MenuItem Item(string title, string icon, Action run, string keys = "", bool enabled = true)
    {
        var item = new MenuItem { Header = title, InputGestureText = Commands.Shown(keys), IsEnabled = enabled };
        if (icon.Length > 0) item.Icon = new Controls.Icon { Kind = icon };
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>One place to keep a page, with a tick where it already is.</summary>
    public static ContextMenu ForSaving(ShellModel shell)
    {
        var menu = new ContextMenu { LayoutTransform = Larger };
        var (session, address) = (shell.Session, Entry.ForDisk(shell.Tab.Address));
        foreach (var (id, title, icon, list) in new[]
        {
            ("save.bookmark", "Bookmarks", "bookmark", session.Bookmarks), ("save.reading", "Reading list", "reading", session.Reading),
            ("save.shortcut", $"Shortcuts in {session.Current.Name}", "workspaces", session.Current.Shortcuts),
        })
        {
            var kept = list.Any(l => l.Address == address);
            var item = Item(title, kept ? "check" : icon, () => shell.Run(id), shell.Settings.Keys[id], shell.WhyNot(id) is null);
            AutomationProperties.SetName(item, kept ? $"{title}, already saved" : $"Save to {title}");
            menu.Items.Add(item);
        }
        return menu;
    }

    public static ContextMenu ForTab(ShellModel shell, Tab tab, Action<TabGroup> rename)
    {
        var session = shell.Session;
        var able = shell.Engine.Abilities;
        var menu = new ContextMenu { LayoutTransform = Larger };
        void Add(object item) => menu.Items.Add(item);
        Add(Item("Duplicate", "duplicate", () => shell.Copy(tab), shell.Settings.Keys["tab.duplicate"], !tab.IsHome));
        Add(Item(tab.Pinned ? "Unpin" : "Pin", "pin", () => session.SetPinned(tab, !tab.Pinned), shell.Settings.Keys["tab.pin"]));
        Add(Item(tab.Muted ? "Unmute" : "Mute", tab.Muted ? "sound" : "muted", () => shell.Mute(tab), shell.Settings.Keys["tab.mute"], able.HasFlag(Ability.Mute) && !tab.IsHome));
        Add(Item("Put to sleep", "asleep", () => shell.Sleep(tab), "", able.HasFlag(Ability.Suspend) && !tab.IsHome && !tab.Suspended));
        if (able.HasFlag(Ability.Split))
            Add(Item("Open beside this page", "split", () => shell.Beside(tab), "", shell.WhyNot("split.open") is null && shell.Partners.Contains(tab)));
        Add(new Separator());

        var groups = new MenuItem { Header = "Group", Icon = new Controls.Icon { Kind = "group" } };
        groups.Items.Add(Item("New group", "plus", () =>
        {
            if (shell.NewGroup(tab) is { } made) rename(made);
        }));
        foreach (var group in session.Current.Groups.Where(g => g.Id != tab.Group))
            groups.Items.Add(Item(group.Name, "", () => session.Group(tab, group.Name)));
        if (tab.Grouped) groups.Items.Add(Item("Remove from group", "ungroup", () => session.Ungroup(tab)));
        Add(groups);

        var move = new MenuItem { Header = "Move to workspace", Icon = new Controls.Icon { Kind = "workspaces" }, IsEnabled = session.Workspaces.Count > 1 };
        foreach (var w in session.Workspaces.Where(w => w != session.Current))
            move.Items.Add(Item(w.Name, "", () => session.MoveTo(tab, w)));
        Add(move);
        Add(Item("Move earlier", shell.Across ? "back" : "up", () => session.Step(tab, -1), shell.Settings.Keys["tab.up"]));
        Add(Item("Move later", shell.Across ? "forward" : "down", () => session.Step(tab, 1), shell.Settings.Keys["tab.down"]));
        Add(new Separator());
        Add(Item("Close", "close", () => shell.Close(tab), tab == shell.Tab ? shell.Settings.Keys["tab.close"] : ""));
        Add(Item("Close other tabs", "", () => shell.CloseOthers(tab)));
        return menu;
    }

    public static ContextMenu ForGroup(ShellModel shell, TabGroup group, Action<TabGroup> rename)
    {
        var menu = new ContextMenu { LayoutTransform = Larger };
        menu.Items.Add(Item("Rename", "edit", () => rename(group), "F2"));
        menu.Items.Add(Item("Ungroup tabs", "ungroup", () => shell.Session.Dissolve(group)));
        return menu;
    }

    public static ContextMenu ForWorkspaces(ShellModel shell)
    {
        var menu = new ContextMenu { LayoutTransform = Larger };
        var session = shell.Session;
        foreach (var w in session.Workspaces)
        {
            var glyph = new Controls.DotGlyph { Glyph = w.Icon, Width = 16, Height = 16 };
            glyph.SetResourceReference(Controls.DotGlyph.ForegroundProperty, $"Tint.{w.Colour}");
            var item = Item(w.Name, "", () => shell.Switch(w));
            item.Icon = glyph;
            item.InputGestureText = w.Current ? "Open now" : $"{w.Tabs.Count}";
            AutomationProperties.SetName(item, $"{w.Name}, {w.Tabs.Count} tabs{(w.Current ? ", open now" : "")}");
            menu.Items.Add(item);
        }
        var current = session.Current;
        var index = session.Workspaces.IndexOf(current);
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("New workspace", "plus", () => shell.Run("workspace.new"), shell.Settings.Keys["workspace.new"]));
        menu.Items.Add(Item($"Edit {current.Name}", "edit", () => shell.Run("workspace.edit")));
        menu.Items.Add(Item("Move up", "up", () => session.MoveWorkspace(current, index - 1), "", index > 0));
        menu.Items.Add(Item("Move down", "down", () => session.MoveWorkspace(current, index + 1), "", index < session.Workspaces.Count - 1));
        menu.Items.Add(Item($"Delete {current.Name}…", "trash", () => shell.Run("workspace.delete"), "", session.Workspaces.Count > 1));
        return menu;
    }

    /// <summary>What does not fit in a small window.</summary>
    public static ContextMenu Of(ShellModel shell, params (string Id, string Icon)[] commands)
    {
        var menu = new ContextMenu { LayoutTransform = Larger };
        foreach (var (id, icon) in commands)
            menu.Items.Add(Item(Commands.Get(id).Title, icon, () => shell.Run(id), shell.Settings.Keys[id], shell.WhyNot(id) is null));
        return menu;
    }

    public static void Open(ContextMenu menu, UIElement from)
    {
        menu.PlacementTarget = from;
        menu.Placement = PlacementMode.Bottom;
        menu.VerticalOffset = 4;
        menu.IsOpen = true;
    }
}
