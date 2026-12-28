using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Media;

namespace Ridge.Presentation.Controls;

/// <summary>
/// Text in 5 by 7 dot letters. Lower case is drawn as capitals; a character without a glyph is a space.
/// The element is always seven dots tall and exactly as wide as its columns, with no space around it.
/// </summary>
public sealed class DotText : FrameworkElement
{
    private const int Rows = 7;
    // The stop is this much wider than a dot.
    private const double StopScale = 1.3;

    // Rows from the top, joined. The width is the length divided by seven.
    private static readonly Dictionary<char, string> Glyphs = new()
    {
        ['A'] = "01110100011000111111100011000110001",
        ['B'] = "11110100011000111110100011000111110",
        ['C'] = "01110100011000010000100001000101110",
        ['D'] = "11110100011000110001100011000111110",
        ['E'] = "11111100001000011110100001000011111",
        ['F'] = "11111100001000011110100001000010000",
        ['G'] = "01110100011000010111100011000101110",
        ['H'] = "10001100011000111111100011000110001",
        ['I'] = "11111001000010000100001000010011111",
        ['J'] = "00111000100001000010000101001001100",
        ['K'] = "10001100101010011000101001001010001",
        ['L'] = "10000100001000010000100001000011111",
        ['M'] = "10001110111010110101100011000110001",
        ['N'] = "10001110011010110011100011000110001",
        ['O'] = "01110100011000110001100011000101110",
        ['P'] = "11110100011000111110100001000010000",
        ['Q'] = "01110100011000110001101011001001101",
        ['R'] = "11110100011000111110101001001010001",
        ['S'] = "01111100001000001110000010000111110",
        ['T'] = "11111001000010000100001000010000100",
        ['U'] = "10001100011000110001100011000101110",
        ['V'] = "10001100011000110001100010101000100",
        ['W'] = "10001100011000110101101011101110001",
        ['X'] = "10001100010101000100010101000110001",
        ['Y'] = "10001100010101000100001000010000100",
        ['Z'] = "11111000010001000100010001000011111",
        ['0'] = "01110100011000110101100011000101110",
        ['1'] = "00100011000010000100001000010001110",
        ['2'] = "01110100010000100010001000100011111",
        ['3'] = "11111000100010000010000011000101110",
        ['4'] = "00010001100101010010111110001000010",
        ['5'] = "11111100001111000001000011000101110",
        ['6'] = "00110010001000011110100011000101110",
        ['7'] = "11111000010001000100010000100001000",
        ['8'] = "01110100011000101110100011000101110",
        ['9'] = "01110100011000101111000010001001100",
        [':'] = "0010100",
        ['.'] = "0000001",
        ['-'] = "000000000111000000000",
        [' '] = "000000000000000000000",
    };

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(DotText), Sized(""));
    public static readonly DependencyProperty PitchProperty = DependencyProperty.Register(
        nameof(Pitch), typeof(double), typeof(DotText), Sized(4d), Positive);
    public static readonly DependencyProperty DotProperty = DependencyProperty.Register(
        nameof(Dot), typeof(double), typeof(DotText), Sized(0.8), Positive);
    public static readonly DependencyProperty StopProperty = DependencyProperty.Register(
        nameof(Stop), typeof(Brush), typeof(DotText), Sized(null));
    public static readonly DependencyProperty ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner(typeof(DotText));

    public DotText() => IsHitTestVisible = false;

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    /// <summary>Distance between the centres of two dots.</summary>
    public double Pitch { get => (double)GetValue(PitchProperty); set => SetValue(PitchProperty, value); }
    /// <summary>A dot's diameter as a fraction of the pitch.</summary>
    public double Dot { get => (double)GetValue(DotProperty); set => SetValue(DotProperty, value); }
    /// <summary>When set, a round full stop in this brush follows the text.</summary>
    public Brush? Stop { get => (Brush?)GetValue(StopProperty); set => SetValue(StopProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = Columns();
        if (columns == 0 && Stop is null) return new Size();
        var dot = Dot * Pitch;
        var width = Stop is null ? (columns - 1) * Pitch + dot : StopLeft(columns) + dot * StopScale;
        return new Size(width, Math.Max((Rows - 1) * Pitch + dot, Stop is null ? 0 : dot * StopScale));
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var dot = Dot * Pitch;
        var column = 0;
        drawingContext.DrawGeometry(Foreground, null, Dots.Build(context =>
        {
            foreach (var letter in Text ?? "")
            {
                var glyph = Find(letter);
                var width = glyph.Length / Rows;
                for (var cell = 0; cell < glyph.Length; cell++)
                    if (glyph[cell] == '1')
                        Dots.Round(context, (column + cell % width) * Pitch + dot / 2, cell / width * Pitch + dot / 2, dot / 2);
                column += width + 1;
            }
        }));
        if (Stop is null) return;
        // It stands on the same line as the letters' lowest dots.
        var radius = dot * StopScale / 2;
        var bottom = Math.Max((Rows - 1) * Pitch + dot, radius * 2);
        drawingContext.DrawGeometry(Stop, null, Dots.Build(context =>
            Dots.Round(context, StopLeft(Columns()) + radius, bottom - radius, radius)));
    }

    protected override AutomationPeer? OnCreateAutomationPeer() =>
        IdentityPeer.For(this, AutomationControlType.Text);

    private static string Find(char letter) =>
        Glyphs.GetValueOrDefault(char.ToUpperInvariant(letter), Glyphs[' ']);

    private int Columns()
    {
        var columns = 0;
        foreach (var letter in Text ?? "") columns += Find(letter).Length / Rows + 1;
        return Math.Max(0, columns - 1);
    }

    // One empty column between the last letter and the stop.
    private double StopLeft(int columns) => columns == 0 ? 0 : (columns + 1) * Pitch;

    private static FrameworkPropertyMetadata Sized(object? value) => new(value,
        FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender);

    private static bool Positive(object value) => value is double number && double.IsFinite(number) && number > 0;
}

/// <summary>
/// The Ridge mark: one ridgeline, repeated below itself like a contour line, with the summit in the accent.
/// It fills the largest square that fits, so set Width and Height.
/// </summary>
public sealed class RidgeMark : FrameworkElement
{
    // 'A' is the summit. logo.svg draws the same dots.
    private static readonly string[] Shape =
    [
        ".....A..",
        "....#.#.",
        ".#.#...#",
        "#.#..#..",
        "....#.#.",
        ".#.#...#",
        "#.#.....",
    ];

    public static readonly DependencyProperty ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner(typeof(RidgeMark));
    public static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
        nameof(Accent), typeof(Brush), typeof(RidgeMark),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public RidgeMark() => IsHitTestVisible = false;

    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    /// <summary>The summit's brush. Without one the summit is drawn in the foreground.</summary>
    public Brush? Accent { get => (Brush?)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.DrawGeometry(Foreground, null, Dots.Picture(Shape, '#', RenderSize));
        drawingContext.DrawGeometry(Accent ?? Foreground, null, Dots.Picture(Shape, 'A', RenderSize));
    }

    protected override AutomationPeer? OnCreateAutomationPeer() =>
        IdentityPeer.For(this, AutomationControlType.Image);
}

/// <summary>A 7 by 7 dot picture for a workspace or a state. An unknown name draws nothing.</summary>
public sealed class DotGlyph : FrameworkElement
{
    private static readonly Dictionary<string, string[]> Pictures = new()
    {
        // Workspaces: every name in Looks.Icons.
        ["home"] = ["...#...", "..#.#..", ".#...#.", "#.....#", "#..#..#", "#..#..#", "#######"],
        ["code"] = ["#......", ".#.....", "..#....", ".#.....", "#......", ".......", "...####"],
        ["search"] = [".###...", "#...#..", "#...#..", "#...#..", ".####..", ".....#.", "......#"],
        ["book"] = ["##...##", "#.#.#.#", "#..#..#", "#..#..#", "#..#..#", "##.#.##", "..###.."],
        ["grid"] = ["###.###", "#.#.#.#", "###.###", ".......", "###.###", "#.#.#.#", "###.###"],
        ["bolt"] = ["....#..", "...##..", "..##...", ".#####.", "...##..", "..##...", "..#...."],
        ["chart"] = ["......#", "......#", "...#..#", "...#..#", "#..#..#", "#..#..#", "#..#..#"],
        ["heart"] = [".##.##.", "#..#..#", "#.....#", "#.....#", ".#...#.", "..#.#..", "...#..."],
        ["music"] = ["..#####", "..#####", "..#...#", "..#...#", "..#...#", "###.###", "###.###"],
        ["flag"] = ["#######", "#....#.", "#...#..", "#....#.", "#######", "#......", "#......"],
        ["mail"] = [".......", "#######", "##...##", "#.#.#.#", "#..#..#", "#######", "......."],
        ["star"] = ["...#...", "...#...", "#######", ".#####.", "..###..", ".##.##.", ".#...#."],
        // States.
        ["asleep"] = ["..##...", ".##....", "##.....", "##.....", "###...#", ".#####.", "..###.."],
        ["blocked"] = ["..###..", ".#...#.", "#.#...#", "#..#..#", "#...#.#", ".#...#.", "..###.."],
        ["stopped"] = [".......", ".#####.", ".#####.", ".#####.", ".#####.", ".#####.", "......."],
        ["offline"] = [".#####.", "#.....#", "..###..", ".......", "..#.#..", "...#...", "..#.#.."],
        ["empty"] = ["##.#.##", "#.....#", ".......", "#.....#", ".......", "#.....#", "##.#.##"],
        ["loading"] = ["#######", ".#...#.", "..#.#..", "...#...", "..#.#..", ".#####.", "#######"],
        ["download"] = ["...#...", "...#...", ".#.#.#.", "..###..", "...#...", "#.....#", "#######"],
    };

    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(DotGlyph),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner(typeof(DotGlyph));

    public DotGlyph() => IsHitTestVisible = false;

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Pictures.TryGetValue(Glyph ?? "", out var picture))
            drawingContext.DrawGeometry(Foreground, null, Dots.Picture(picture, '#', RenderSize));
    }

    // Decoration: the control around it carries the name.
    protected override AutomationPeer? OnCreateAutomationPeer() => null;
}

/// <summary>
/// A quiet dotted background: "ridge", "dots" or "none". The same size always gives the same picture.
/// The shapes are kept until the size, the kind or the display scale changes; a new ink only recolours them.
/// </summary>
public sealed class Backdrop : FrameworkElement
{
    // At this opacity the brightest intended ink, the control-border token, stays below 1.6:1 on the background.
    private const double Strongest = 0.42;
    private const double DotSize = 2;
    private const double RidgePitch = 6;
    private const double FieldPitch = 20;
    private const int FieldLevels = 5;
    // The dots between two ridgelines, relative to the line above them.
    private const double SlopeShare = 0.50;

    // Nearest first: height above the lower edge, swing (both as a share of the area's height), shift, opacity.
    private static readonly (double Base, double Swing, double Shift, double Opacity)[] Ridges =
    [
        (0.10, 0.08, 0.15, Strongest),
        (0.20, 0.10, 0.62, 0.34),
        (0.30, 0.11, 0.37, 0.27),
        (0.39, 0.12, 0.81, 0.20),
    ];

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(string), typeof(Backdrop),
        new FrameworkPropertyMetadata("none", FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty InkProperty = DependencyProperty.Register(
        nameof(Ink), typeof(Brush), typeof(Backdrop),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private readonly List<(Geometry Shape, double Opacity)> layers = [];
    private (string Kind, Size Size, double Scale) built = ("none", new Size(), 1);

    public Backdrop() => IsHitTestVisible = false;

    public string Kind { get => (string)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    public Brush? Ink { get => (Brush?)GetValue(InkProperty); set => SetValue(InkProperty, value); }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var wanted = (Kind ?? "none", RenderSize, VisualTreeHelper.GetDpi(this).DpiScaleX);
        if (wanted != built)
        {
            layers.Clear();
            built = wanted;
            if (built.Kind == "ridge") BuildRidges();
            else if (built.Kind == "dots") BuildField();
        }
        if (Ink is not { } ink) return;
        foreach (var (shape, opacity) in layers)
        {
            var brush = ink.CloneCurrentValue();
            brush.Opacity *= opacity;
            if (brush.CanFreeze) brush.Freeze();
            drawingContext.DrawGeometry(brush, null, shape);
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        InvalidateVisual();
    }

    protected override AutomationPeer? OnCreateAutomationPeer() => null;

    private void BuildRidges()
    {
        var (pitch, dot) = (Snap(RidgePitch), Snap(DotSize));
        var (width, height) = (built.Size.Width, built.Size.Height);
        var (columns, rows) = ((int)(width / pitch), (int)(height / pitch));
        if (columns == 0 || rows == 0) return;

        // The highest row already taken in each column. A ridge further back stops above it, so dots never overlap.
        var taken = new int[columns];
        Array.Fill(taken, rows + 1);
        var top = new int[columns];
        foreach (var ridge in Ridges)
        {
            for (var column = 0; column < columns; column++)
                top[column] = rows - 1 - (int)(rows * (ridge.Base + ridge.Swing * Profile(column * pitch / height, ridge.Shift)));

            var line = Dots.Build(context => Each((column, row, end) =>
            {
                // On a steep part the line runs down to its neighbour, so it has no gaps.
                for (; row <= end && row < taken[column] - 1; row++) Place(context, column, row);
            }));
            var slope = Dots.Build(context => Each((column, _, end) =>
            {
                for (var row = end + 2; row < taken[column] - 1; row++)
                    if (row % 2 == 0 && (column + row) % 4 == 0) Place(context, column, row);
            }));
            layers.Add((line, ridge.Opacity));
            layers.Add((slope, ridge.Opacity * SlopeShare));
            for (var column = 0; column < columns; column++) taken[column] = Math.Min(taken[column], top[column]);
        }

        void Each(Action<int, int, int> visit)
        {
            for (var column = 0; column < columns; column++)
            {
                var lower = Math.Max(top[Math.Max(0, column - 1)], top[Math.Min(columns - 1, column + 1)]);
                visit(column, top[column], Math.Max(top[column], lower - 1));
            }
        }

        // Rows count from the lower edge, so the ridges stand on it at any height.
        void Place(StreamGeometryContext context, int column, int row)
        {
            if (row >= 0 && row < rows)
                Dots.Square(context, column * pitch, Snap(height) - (rows - row) * pitch, dot);
        }
    }

    // Straight slopes and sharp turns, like the mark. The result is between -1 and 1.
    private static double Profile(double x, double shift) =>
        0.85 * Zigzag(x / 0.75 + shift) + 0.15 * Zigzag(x / 0.31 + shift * 3);

    private static double Zigzag(double x) => 4 * Math.Abs(x - Math.Floor(x) - 0.5) - 1;

    private void BuildField()
    {
        var (pitch, dot) = (Snap(FieldPitch), Snap(DotSize));
        var (width, height) = (built.Size.Width, built.Size.Height);
        for (var level = 1; level <= FieldLevels; level++)
        {
            var wanted = level;
            layers.Add((Dots.Build(context =>
            {
                for (var y = Snap(pitch / 2); y + dot <= height; y += pitch)
                    for (var x = Snap(pitch / 2); x + dot <= width; x += pitch)
                        if (Level(x / width * 2 - 1, y / height * 2 - 1) == wanted) Dots.Square(context, x, y, dot);
            }), Strongest * level / FieldLevels));
        }

        // Nothing in the middle, full strength towards the corners.
        static int Level(double x, double y) =>
            Math.Clamp((int)Math.Floor((Math.Sqrt(x * x + y * y) - 0.4) / 0.7 * FieldLevels) + 1, 0, FieldLevels);
    }

    // Whole device pixels, so every dot has the same weight at 125 and 150 percent.
    private double Snap(double value) => Math.Max(1, Math.Round(value * built.Scale)) / built.Scale;
}

/// <summary>Many dots in one frozen shape.</summary>
internal static class Dots
{
    public static Geometry Build(Action<StreamGeometryContext> draw)
    {
        var shape = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var context = shape.Open()) draw(context);
        shape.Freeze();
        return shape;
    }

    // Two half circles: one arc cannot end where it starts.
    public static void Round(StreamGeometryContext context, double x, double y, double radius)
    {
        var (left, right, size) = (new Point(x - radius, y), new Point(x + radius, y), new Size(radius, radius));
        context.BeginFigure(left, isFilled: true, isClosed: true);
        context.ArcTo(right, size, 0, false, SweepDirection.Clockwise, false, false);
        context.ArcTo(left, size, 0, false, SweepDirection.Clockwise, false, false);
    }

    // For dots of about two pixels, where a circle looks the same and costs more.
    public static void Square(StreamGeometryContext context, double x, double y, double side)
    {
        context.BeginFigure(new Point(x, y), isFilled: true, isClosed: true);
        context.LineTo(new Point(x + side, y), false, false);
        context.LineTo(new Point(x + side, y + side), false, false);
        context.LineTo(new Point(x, y + side), false, false);
    }

    /// <summary>The cells holding <paramref name="ink"/>, centred in the largest square that fits.</summary>
    public static Geometry Picture(string[] rows, char ink, Size area)
    {
        var columns = rows[0].Length;
        var pitch = Math.Min(area.Width, area.Height) / Math.Max(columns, rows.Length);
        // Small pictures need touching dots, or they turn grey.
        var radius = pitch * (pitch < 3 ? 1 : 0.8) / 2;
        var left = (area.Width - columns * pitch) / 2;
        var top = (area.Height - rows.Length * pitch) / 2;
        return Build(context =>
        {
            if (pitch <= 0) return;
            for (var row = 0; row < rows.Length; row++)
                for (var column = 0; column < columns; column++)
                    if (rows[row][column] == ink)
                        Round(context, left + (column + 0.5) * pitch, top + (row + 0.5) * pitch, radius);
        });
    }
}

/// <summary>Shows a picture or dotted text to assistive technology, but only when it has been given a name.</summary>
internal sealed class IdentityPeer : FrameworkElementAutomationPeer
{
    private readonly AutomationControlType type;

    private IdentityPeer(FrameworkElement owner, AutomationControlType type) : base(owner) => this.type = type;

    public static AutomationPeer? For(FrameworkElement owner, AutomationControlType type) =>
        string.IsNullOrEmpty(AutomationProperties.GetName(owner)) ? null : new IdentityPeer(owner, type);

    protected override AutomationControlType GetAutomationControlTypeCore() => type;
    protected override string GetClassNameCore() => Owner.GetType().Name;
}
