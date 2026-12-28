using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Ridge.Presentation.Controls;

/// <summary>One line drawing from Ridge's own set, on a 16-unit grid with a 1.25-unit line.</summary>
public sealed class Icon : FrameworkElement
{
    private const string Ring = "M13.5,8 A5.5,5.5 0 1 1 2.5,8 A5.5,5.5 0 1 1 13.5,8 Z ";
    private const string Speaker = "M2.5,6.2 H4.8 L8,3.5 V12.5 L4.8,9.8 H2.5 Z ";

    private static readonly Dictionary<string, string> Paths = new()
    {
        ["back"] = "M10,3 L5,8 L10,13",
        ["forward"] = "M6,3 L11,8 L6,13",
        ["reload"] = "M13,8 A5,5 0 1 1 11.5,4.46 M11.9,1.8 V4.9 H8.8",
        ["close"] = "M4,4 L12,12 M12,4 L4,12",
        ["plus"] = "M8,3 V13 M3,8 H13",
        ["lock"] = "M4,7.5 H12 V13.5 H4 Z M5.5,7.5 V5.5 A2.5,2.5 0 0 1 10.5,5.5 V7.5",
        ["blocked"] = Ring + "M4.2,4.2 L11.8,11.8",
        ["local"] = "M2.5,3.5 H13.5 V10.5 H2.5 Z M5.5,13 H10.5 M8,10.5 V13",
        ["shield"] = "M8,2 L13,4 V8 C13,11 11,13 8,14 C5,13 3,11 3,8 V4 Z",
        ["controls"] = "M2.5,5 H8 M11,5 H13.5 M11,5 A1.5,1.5 0 1 1 8,5 A1.5,1.5 0 1 1 11,5 Z M2.5,11 H5 M8,11 H13.5 M8,11 A1.5,1.5 0 1 1 5,11 A1.5,1.5 0 1 1 8,11 Z",
        ["download"] = "M8,2.5 V10 M4.8,7 L8,10.2 L11.2,7 M3,13 H13",
        ["profile"] = "M10.5,5.5 A2.5,2.5 0 1 1 5.5,5.5 A2.5,2.5 0 1 1 10.5,5.5 Z M3,13.5 C3,10.7 5,9.7 8,9.7 C11,9.7 13,10.7 13,13.5",
        ["settings"] = "M8,2 L13.2,5 V11 L8,14 L2.8,11 V5 Z M10,8 A2,2 0 1 1 6,8 A2,2 0 1 1 10,8 Z",
        ["minimise"] = "M3.5,8 H12.5",
        ["maximise"] = "M4,4 H12 V12 H4 Z",
        ["restore"] = "M3.5,6 H10 V12.5 H3.5 Z M6,6 V3.5 H12.5 V10 H10",
        ["sidebar"] = "M2.5,3.5 H13.5 V12.5 H2.5 Z M6.5,3.5 V12.5",
        ["history"] = Ring + "M8,5 V8 L10,9.5",
        ["bookmark"] = "M4.5,2.5 H11.5 V13.5 L8,10.5 L4.5,13.5 Z",
        ["reading"] = "M8,4.5 C6.5,3.3 4.5,3 2.5,3.3 V12.3 C4.5,12 6.5,12.3 8,13.5 C9.5,12.3 11.5,12 13.5,12.3 V3.3 C11.5,3 9.5,3.3 8,4.5 Z M8,4.5 V13.5",
        ["closed"] = "M3,6 H10 A3.5,3.5 0 0 1 10,13 H6 M5.5,3.5 L3,6 L5.5,8.5",
        ["search"] = "M11.5,7 A4.5,4.5 0 1 1 2.5,7 A4.5,4.5 0 1 1 11.5,7 Z M10.3,10.3 L13.5,13.5",
        ["pin"] = "M5.5,2.5 H10.5 M6.5,2.5 V7 L4.5,9.5 H11.5 L9.5,7 V2.5 M8,9.5 V13.5",
        ["sound"] = Speaker + "M10.5,6 A3,3 0 0 1 10.5,10 M12,4 A5.5,5.5 0 0 1 12,12",
        ["muted"] = Speaker + "M10.5,6.2 L14,9.8 M14,6.2 L10.5,9.8",
        ["asleep"] = "M12.8,9.6 A5.2,5.2 0 1 1 6.4,3.2 A4.2,4.2 0 0 0 12.8,9.6 Z",
        ["down"] = "M4,6 L8,10 L12,6",
        ["right"] = "M6,4 L10,8 L6,12",
        ["more"] = "M4.1,8 A0.6,0.6 0 1 1 2.9,8 A0.6,0.6 0 1 1 4.1,8 Z M8.6,8 A0.6,0.6 0 1 1 7.4,8 A0.6,0.6 0 1 1 8.6,8 Z M13.1,8 A0.6,0.6 0 1 1 11.9,8 A0.6,0.6 0 1 1 13.1,8 Z",
        ["check"] = "M3,8.5 L6.5,12 L13,4.5",
        ["unread"] = Ring.TrimEnd(),
        ["edit"] = "M3,13 L3.5,10.5 L10.5,3.5 L12.5,5.5 L5.5,12.5 Z",
        ["trash"] = "M3,4.5 H13 M6,4.5 V3 H10 V4.5 M4.5,4.5 L5,13.5 H11 L11.5,4.5",
        ["focus"] = "M3,6 V3 H6 M10,3 H13 V6 M13,10 V13 H10 M6,13 H3 V10 M9.5,8 A1.5,1.5 0 1 1 6.5,8 A1.5,1.5 0 1 1 9.5,8 Z",
        ["info"] = Ring + "M8,7.5 V11 M8,5 V5.2",
        ["power"] = "M8,2.5 V8 M5,4.3 A5,5 0 1 0 11,4.3",
        ["tabs"] = "M2.5,3.5 H13.5 V12.5 H2.5 Z M2.5,6.5 H13.5 M7,3.5 V6.5",
        ["workspaces"] = "M3,3 H7 V7 H3 Z M9,3 H13 V7 H9 Z M3,9 H7 V13 H3 Z M9,9 H13 V13 H9 Z",
        ["eye"] = "M1.8,8 C4,4.5 12,4.5 14.2,8 C12,11.5 4,11.5 1.8,8 Z M9.8,8 A1.8,1.8 0 1 1 6.2,8 A1.8,1.8 0 1 1 9.8,8 Z",
        ["keyboard"] = "M2,4.5 H14 V11.5 H2 Z M4.5,7 H4.7 M7,7 H7.2 M9.5,7 H9.7 M11.8,7 H12 M5.5,9.3 H10.5",
        ["gauge"] = "M3.2,12 A6,6 0 1 1 12.8,12 M8,9 L10.5,6",
        ["accessibility"] = "M9.2,3.4 A1.2,1.2 0 1 1 6.8,3.4 A1.2,1.2 0 1 1 9.2,3.4 Z M3.5,6.4 H12.5 M8,6.4 V9.5 L5.5,13.5 M8,9.5 L10.5,13.5",
        ["spark"] = "M8,2.5 L9.3,6.7 L13.5,8 L9.3,9.3 L8,13.5 L6.7,9.3 L2.5,8 L6.7,6.7 Z",
        ["appearance"] = Ring + "M8,2.5 V13.5 M10.2,3 V13",
        ["globe"] = Ring + "M2.5,8 H13.5 M8,2.5 C5.5,5 5.5,11 8,13.5 C10.5,11 10.5,5 8,2.5 Z",
        ["duplicate"] = "M5.5,5.5 H13 V13 H5.5 Z M3,10.5 V3 H10.5",
        ["group"] = "M2.5,4 H6.5 L8,5.5 H13.5 V12.5 H2.5 Z",
        ["ungroup"] = "M2.5,4 H6.5 L8,5.5 H13.5 V12.5 H2.5 Z M8,11 V7.4 M6.3,9 L8,7.3 L9.7,9",
        ["camera"] = "M2.5,4.5 H10 V11.5 H2.5 Z M10,7 L13.5,5 V11 L10,9 Z",
        ["warning"] = "M8,2.5 L14,13 H2 Z M8,6.5 V9.5 M8,11.2 V11.4",
        ["offline"] = "M2.5,6.5 C5.5,3.8 10.5,3.8 13.5,6.5 M5,9 C6.8,7.5 9.2,7.5 11,9 M8,11.8 V12 M3,13 L13,3",
        ["note"] = "M3.5,2.5 H12.5 V13.5 H3.5 Z M5.5,5.5 H10.5 M5.5,8 H10.5 M5.5,10.5 H8.5",
        ["up"] = "M4,10 L8,6 L12,10",
        ["split"] = "M2.5,3.5 H13.5 V12.5 H2.5 Z M8,3.5 V12.5",
        ["single"] = "M2.5,3.5 H13.5 V12.5 H2.5 Z",
        ["swap"] = "M3,5.5 H12.5 M10,3 L12.5,5.5 L10,8 M13,10.5 H3.5 M6,8 L3.5,10.5 L6,13",
        ["library"] = "M3,3 V13 M6,3 V13 M9,3.4 L13,12.6",
    };
    private static readonly Dictionary<string, Geometry> Shapes = [];

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Icon), new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(Icon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Brush? Foreground { get => (Brush?)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public static IReadOnlyCollection<string> Names => Paths.Keys;

    // Defaults, not values set in a constructor: those would win over what a template asks for.
    static Icon()
    {
        WidthProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(16d));
        HeightProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(16d));
        VerticalAlignmentProperty.OverrideMetadata(typeof(Icon), new FrameworkPropertyMetadata(VerticalAlignment.Center));
        IsHitTestVisibleProperty.OverrideMetadata(typeof(Icon), new UIPropertyMetadata(false));
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (Foreground is null || !Paths.TryGetValue(Kind, out var path)) return;
        if (!Shapes.TryGetValue(Kind, out var shape))
        {
            shape = Geometry.Parse(path);
            shape.Freeze();
            Shapes[Kind] = shape;
        }
        var scale = Math.Min(ActualWidth, ActualHeight) / 16;
        var pen = new Pen(Foreground, 1.25) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        drawing.PushTransform(new ScaleTransform(scale, scale));
        drawing.DrawGeometry(null, pen, shape);
        drawing.Pop();
    }
}
