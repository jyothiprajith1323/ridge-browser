using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Ridge.Presentation;

/// <summary>Loads the styles and follows Windows: contrast themes and reduced motion.</summary>
public static class Theme
{
    private static readonly string[] Backgrounds = ["Bg", "Surface", "Raised", "Scrim"];
    private static readonly string[] Inks =
        ["Ink", "Muted", "Edge", "Divider", "Accent", "Alert", "Tint.white", "Tint.amber", "Tint.green", "Tint.teal", "Tint.blue", "Tint.violet"];
    private static ResourceDictionary? contrast;

    /// <summary>The motion setting. Windows' own "show animations" switch always wins when it is off.</summary>
    public static bool MotionWanted { get; set; } = true;
    public static bool Moves => MotionWanted && SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;

    /// <summary>Add the styles to an application, once, and keep them in step with Windows.</summary>
    public static void Install(Application app)
    {
        foreach (var file in new[] { "Tokens", "Lists" })
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri($"pack://application:,,,/Ridge.Presentation;component/Theme/{file}.xaml", UriKind.Absolute),
            });
        SystemParameters.StaticPropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SystemParameters.HighContrast)) Follow(app);
        };
        // One contrast theme can follow another: the switch stays on and only the colours change.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is Microsoft.Win32.UserPreferenceCategory.Color or Microsoft.Win32.UserPreferenceCategory.Accessibility or Microsoft.Win32.UserPreferenceCategory.General)
                app.Dispatcher.BeginInvoke(() => { if (SystemParameters.HighContrast) Follow(app); });
        };
        Follow(app);
    }

    private static void Follow(Application app) => Contrast(app, SystemParameters.HighContrast);

    internal static void Contrast(Application app, bool on)
    {
        if (contrast is not null) app.Resources.MergedDictionaries.Remove(contrast);
        contrast = null;
        if (!on) return;
        contrast = [];
        foreach (var key in Backgrounds) contrast[key] = SystemColors.WindowBrush;
        foreach (var key in Inks) contrast[key] = SystemColors.WindowTextBrush;
        // A hovered or chosen row keeps the window's text colour, so its fill must stay the window's too.
        contrast["Hover"] = SystemColors.WindowBrush;
        contrast["OnAccent"] = SystemColors.WindowBrush;
        contrast["Pressed"] = SystemColors.WindowBrush;
        contrast["HoverEdge"] = SystemColors.WindowTextBrush;
        contrast["BackdropInk"] = Brushes.Transparent;
        app.Resources.MergedDictionaries.Add(contrast);
    }

    /// <summary>Written only when it changes: each write makes WPF look up every style again.</summary>
    public static void Density(Application app, bool compact)
    {
        var wanted = compact ? 28d : 36d;
        if (app.Resources["Row"] is not double now || now != wanted) app.Resources["Row"] = wanted;
    }
}

/// <summary>Short fades. With motion off the change is immediate, and nothing ever runs while idle.</summary>
public static class Motion
{
    private static readonly Duration Fast = new(TimeSpan.FromMilliseconds(120)), Base = new(TimeSpan.FromMilliseconds(160));

    /// <summary>Fades an element in when true and out when false. For hover fills.</summary>
    public static readonly DependencyProperty LitProperty = DependencyProperty.RegisterAttached(
        "Lit", typeof(bool), typeof(Motion), new PropertyMetadata(false, (d, e) => Fade((UIElement)d, (bool)e.NewValue ? 1 : 0, Fast)));
    public static bool GetLit(DependencyObject d) => (bool)d.GetValue(LitProperty);
    public static void SetLit(DependencyObject d, bool value) => d.SetValue(LitProperty, value);

    /// <summary>Fades an element in each time it becomes visible. For panels and surfaces.</summary>
    public static readonly DependencyProperty EntersProperty = DependencyProperty.RegisterAttached(
        "Enters", typeof(bool), typeof(Motion), new PropertyMetadata(false, (d, _) => ((UIElement)d).IsVisibleChanged += (s, e) =>
        {
            if (!(bool)e.NewValue || !Theme.Moves) return;
            ((UIElement)s).BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, Base) { FillBehavior = FillBehavior.Stop });
        }));
    public static bool GetEnters(DependencyObject d) => (bool)d.GetValue(EntersProperty);
    public static void SetEnters(DependencyObject d, bool value) => d.SetValue(EntersProperty, value);

    private static void Fade(UIElement element, double to, Duration time)
    {
        if (!Theme.Moves)
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = to;
            return;
        }
        element.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(to, time));
    }
}
