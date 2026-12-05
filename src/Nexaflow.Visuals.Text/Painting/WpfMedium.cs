using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.TextFormatting;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Text.Surface;
using Nexaflow.Visuals.Text.Fonts;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Icons;

namespace Nexaflow.Visuals.Text.Painting;

/// <summary>
/// WPF as a medium a renderer-free layout is made in: every handle a builder holds is WPF's own object, or wraps one made
/// once, so measuring and drawing share one shaping and painting converts nothing.
///
/// <para>
/// One to a thread, as WPF itself is: what it keeps — the inks, the rulings, the faces, the glyphs cut from them — is kept for
/// everything laid on that thread, and nothing it keeps is reached from another.
/// </para>
/// </summary>
public sealed class WpfMedium : ILayoutMedium
{
    /// <summary>The medium everything laid on this thread is made in.</summary>
    public static WpfMedium OnThisThread => _onThisThread ??= new WpfMedium();

    [ThreadStatic]
    private static WpfMedium? _onThisThread;

    private readonly Dictionary<Color, WpfInk> _inks = [];

    public LayoutInk Ink(LayoutColor color)
    {
        var wpf = Color.FromArgb(color.A, color.R, color.G, color.B);
        if (_inks.TryGetValue(wpf, out var known)) return known;

        var brush = new SolidColorBrush(wpf);
        brush.Freeze();
        return _inks[wpf] = new WpfInk(brush);
    }

    /// <summary>
    /// An ink for a brush a theme already holds — a gradient, a picture, or a colour made elsewhere — the same ink each time it is
    /// asked for the same brush, since a picture a piece keeps is kept by the ink it was painted with.
    /// </summary>
    public WpfInk Ink(Brush brush) => _held.GetValue(brush, static held => new WpfInk(held.IsFrozen ? held : (Brush)held.GetAsFrozen()));

    private readonly ConditionalWeakTable<Brush, WpfInk> _held = [];

    public LayoutFace Face(string family, int weight = 400, bool italic = false) =>
        new WpfFace(new Typeface(new FontFamily(family), italic ? FontStyles.Italic : FontStyles.Normal,
                                 FontWeight.FromOpenTypeWeight(weight), FontStretches.Normal));

    /// <summary>A face for a typeface a theme already holds.</summary>
    public WpfFace Face(Typeface typeface) => new(typeface);

    public IShapedText Shape(string text, LayoutFace face, double size, LayoutInk ink, TextLines lines = TextLines.None, LayoutInk? dots = null,
                             IReadOnlyList<(int Start, int Length, LayoutFace Face)>? faces = null)
    {
        var set = Shape(text, ((WpfFace)face).Typeface, size, ((WpfInk)ink).Brush, Decorations(lines, ((WpfInk?)dots)?.Brush), CultureInfo.CurrentCulture);
        if (faces is not null)
            foreach (var (start, length, own) in faces) set.SetFontTypeface(((WpfFace)own).Typeface, start, length);

        return set;
    }

    public TextMeasure Measuring(LayoutFace face, double size) => new WpfMeasure(TextWidths.Set(((WpfFace)face).Typeface, size));

    public ShapedLine Line(string line, LayoutFace face, double size)
    {
        var run = new RunSetting(((WpfFace)face).Typeface, size);
        return new WpfLine(_formatter.FormatLine(new OneRun(line, run), 0, 0, new LineSetting(run), null));
    }

    private readonly TextFormatter _formatter = TextFormatter.Create(TextFormattingMode.Ideal);

    /// <summary>The same, said in WPF's own terms by something that already holds them.</summary>
    public WpfText Shape(string text, Typeface face, double size, Brush ink, TextDecorationCollection? decorations, CultureInfo culture)
    {
        var set = new WpfText(text, culture, face, size, ink);
        if (decorations is not null) set.SetTextDecorations(decorations);

        return set;
    }

    /// <summary>
    /// The rules drawn through or under words, made once for each way of ruling — strike, underline, then dots, as a document's
    /// builder makes them — rather than once for every run ruled.
    /// </summary>
    private TextDecorationCollection? Decorations(TextLines lines, Brush? dots)
    {
        if (lines == TextLines.None) return null;

        var key = (lines, lines.HasFlag(TextLines.Dotted) ? dots : null);
        if (_decorations.TryGetValue(key, out var made)) return made;

        made = [];
        if (lines.HasFlag(TextLines.Through)) made.Add(TextDecorations.Strikethrough);
        if (lines.HasFlag(TextLines.Under)) made.Add(TextDecorations.Underline);
        if (key.Item2 is { } ink) made.Add(Dots(ink));

        made.Freeze();
        return _decorations[key] = made;
    }

    private readonly Dictionary<(TextLines, Brush?), TextDecorationCollection> _decorations = [];

    /// <summary>A rule of dots, set a little below the letters so it reads as a hint rather than as a link.</summary>
    private static TextDecoration Dots(Brush ink)
    {
        var pen = new Pen(ink, 1) { DashStyle = new DashStyle([1, 2], 0) };
        pen.Freeze();

        return new TextDecoration { Location = TextDecorationLocation.Underline, Pen = pen, PenOffset = 2 };
    }

    public IShapedGlyphs Glyphs(LayoutFace face, double size, LayoutPoint origin, ushort[] indices, double[] advances,
                                LayoutVector[]? offsets = null)
    {
        var glyphs = ((WpfFace)face).Glyphs ?? throw new InvalidOperationException("a face with no font to place glyphs from");

        Point[]? shifted = null;
        if (offsets is { Length: > 0 })
        {
            shifted = new Point[offsets.Length];
            for (var at = 0; at < offsets.Length; at++) shifted[at] = new Point(offsets[at].X, offsets[at].Y);
        }

        return new WpfGlyphs(glyphs, size, new Point(origin.X, origin.Y), indices, advances, shifted);
    }

    /// <summary>The maths faces, opened from the resources the WPF font provider opens them from, once each.</summary>
    public LayoutFace Font(string file)
    {
        if (_fonts.TryGetValue(file, out var known)) return known;

        return _fonts[file] = new WpfFace(WpfFonts.Instance.Face(file));
    }

    private readonly Dictionary<string, LayoutFace> _fonts = [];

    public IShapedGlyphs? Character(LayoutFace face, char character, double size, LayoutPoint origin)
    {
        var glyphs = ((WpfFace)face).Glyphs;
        if (glyphs is null || !glyphs.CharacterToGlyphMap.TryGetValue(character, out var index)) return null;

        return new WpfGlyphs(glyphs, size, origin.ToWpf(), [index], [glyphs.AdvanceWidths[index] * size], null);
    }

    /// <summary>
    /// Where one letter's ink reaches, as WPF's type engine sets it at a size of one — the box a formatted letter takes, less the
    /// room above its ink, scaled by the family's line spacing against its baseline as WPF reports both.
    /// </summary>
    public LetterInk Letter(LayoutFace face, char character)
    {
        var typeface = ((WpfFace)face).Typeface;
        var set = new FormattedText(character.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, 1.0,
                                    Brushes.Black, 1);

        var depth = set.Height - set.Baseline + set.OverhangAfter;
        var above = set.Height + set.OverhangAfter - set.Extent;
        var height = (set.Baseline - above) / (typeface.FontFamily.LineSpacing / typeface.FontFamily.Baseline);

        return new LetterInk(set.Width, height, depth);
    }

    /// <summary>
    /// A glyph's outline, cut once for each face, glyph and size by laying it out from the top of its line and moving it up by its
    /// ascent so its origin is its baseline — then placed by a transform of its own, the cut shared by every copy.
    /// </summary>
    public LayoutShape? GlyphOutline(LayoutFace face, int codepoint, double size, LayoutPoint baseline)
    {
        if (Cut(face, codepoint, size) is not { } cut) return null;

        var placed = cut.Outline.Clone();
        placed.Transform = new TranslateTransform(baseline.X, baseline.Y);
        placed.Freeze();
        return WpfShape.Of(placed);
    }

    public double GlyphAdvance(LayoutFace face, int codepoint, double size) => Cut(face, codepoint, size)?.Advance ?? 0;

    private (Geometry Outline, double Advance)? Cut(LayoutFace face, int codepoint, double size)
    {
        var typeface = ((WpfFace)face).Typeface;
        if (_cuts.TryGetValue((typeface, codepoint, size), out var known)) return known;
        if (size <= 0) return null;

        var set = new FormattedText(char.ConvertFromUtf32(codepoint), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface,
                                    size, Brushes.Black, 1.0);
        var outline = set.BuildGeometry(new Point(0, -set.Baseline));
        outline.Freeze();

        return _cuts[(typeface, codepoint, size)] = (outline, set.WidthIncludingTrailingWhitespace);
    }

    private readonly Dictionary<(Typeface Face, int Codepoint, double Size), (Geometry Outline, double Advance)?> _cuts = [];

    public ShapeBuilder Outline(bool evenOdd = true) => new WpfShapeBuilder(evenOdd);

    public LayoutShape Rectangle(LayoutRect box, double radiusX = 0, double radiusY = 0) =>
        WpfShape.Of(new RectangleGeometry(box.ToWpf(), radiusX, radiusY));

    public LayoutShape Ellipse(LayoutPoint centre, double radiusX, double radiusY) =>
        WpfShape.Of(new EllipseGeometry(new Point(centre.X, centre.Y), radiusX, radiusY));

    public LayoutShape Ellipse(LayoutRect box) => WpfShape.Of(new EllipseGeometry(box.ToWpf()));

    public LayoutShape Line(LayoutPoint from, LayoutPoint to) => WpfShape.Of(new LineGeometry(from.ToWpf(), to.ToWpf()));

    public LayoutShape Group(IReadOnlyList<LayoutShape> shapes, bool evenOdd = true)
    {
        var group = new GeometryGroup { FillRule = evenOdd ? FillRule.EvenOdd : FillRule.Nonzero };
        foreach (var shape in shapes) group.Children.Add(((WpfShape)shape).Geometry);

        return WpfShape.Of(group);
    }

    /// <summary>
    /// The shape carried by the matrix — the shape itself with a transform of its own where it has none yet, as WPF code turns one, and
    /// otherwise a group round it carrying the transform.
    /// </summary>
    public LayoutShape Transformed(LayoutShape shape, LayoutMatrix matrix)
    {
        var geometry = ((WpfShape)shape).Geometry;
        var transform = new MatrixTransform(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.OffsetX, matrix.OffsetY);

        if (geometry.Transform is null || geometry.Transform.Value.IsIdentity)
        {
            var moved = geometry.Clone();
            moved.Transform = transform;
            return WpfShape.Of(moved);
        }

        var group = new GeometryGroup { Transform = transform };
        group.Children.Add(geometry);

        return WpfShape.Of(group);
    }

    public LayoutInk Gradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to)
    {
        var ink = new LinearGradientBrush { StartPoint = from.ToWpf(), EndPoint = to.ToWpf() };
        foreach (var (color, at) in stops) ink.GradientStops.Add(new GradientStop(Color.FromArgb(color.A, color.R, color.G, color.B), at));

        ink.Freeze();
        return new WpfInk(ink);
    }

    public LayoutInk LinearGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to, LayoutMatrix transform) =>
        Measured(new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute, StartPoint = from.ToWpf(), EndPoint = to.ToWpf() }, stops, transform);

    public LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint centre, double radiusX, double radiusY, LayoutPoint focus,
                                    LayoutMatrix transform) =>
        Measured(new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = centre.ToWpf(),
            GradientOrigin = focus.ToWpf(),
            RadiusX = radiusX,
            RadiusY = radiusY,
        }, stops, transform);

    /// <inheritdoc/>
    /// <remarks>
    /// WPF's radial gradient runs out from a focus to one ellipse, which is the two circles exactly where one holds the other — the
    /// shape nearly everything is written in: the larger is the ellipse, the smaller's centre the focus, and the stops moved out to
    /// where the smaller's edge falls. Two circles apart are drawn the same way, as near as that comes.
    /// </remarks>
    public LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint fromCentre, double fromRadius, LayoutPoint toCentre,
                                    double toRadius, LayoutMatrix transform)
    {
        var outward = toRadius >= fromRadius;
        var (inner, innerRadius, outer, outerRadius) = outward
            ? (fromCentre, fromRadius, toCentre, toRadius)
            : (toCentre, toRadius, fromCentre, fromRadius);
        if (outerRadius <= 0) return Ink(new LayoutColor(0, 0, 0, 0));

        var start = innerRadius / outerRadius;
        var placed = new List<(LayoutColor Color, double At)>(stops.Count);
        if (outward)
            foreach (var (color, at) in stops) placed.Add((color, start + ((1 - start) * at)));
        else
            for (var at = stops.Count - 1; at >= 0; at--) placed.Add((stops[at].Color, start + ((1 - start) * (1 - stops[at].At))));

        return Measured(new RadialGradientBrush
        {
            MappingMode = BrushMappingMode.Absolute,
            Center = outer.ToWpf(),
            GradientOrigin = inner.ToWpf(),
            RadiusX = outerRadius,
            RadiusY = outerRadius,
            SpreadMethod = GradientSpreadMethod.Pad,
        }, placed, transform);
    }

    /// <summary>A gradient measured where what it fills is drawn: its stops, carried by <paramref name="transform"/>, and frozen.</summary>
    private static WpfInk Measured(GradientBrush ink, IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutMatrix transform)
    {
        foreach (var (color, at) in stops) ink.GradientStops.Add(new GradientStop(Color.FromArgb(color.A, color.R, color.G, color.B), at));
        if (!transform.IsIdentity)
            ink.Transform = new MatrixTransform(transform.M11, transform.M12, transform.M21, transform.M22, transform.OffsetX, transform.OffsetY);

        ink.Freeze();
        return new WpfInk(ink);
    }

    public LayoutShape Combine(LayoutShape a, LayoutShape b, ShapeCombine combine) =>
        WpfShape.Of(new CombinedGeometry(combine switch
        {
            ShapeCombine.Intersect => GeometryCombineMode.Intersect,
            ShapeCombine.Exclude => GeometryCombineMode.Exclude,
            ShapeCombine.Xor => GeometryCombineMode.Xor,
            _ => GeometryCombineMode.Union,
        }, ((WpfShape)a).Geometry, ((WpfShape)b).Geometry));

    public LayoutShape Widen(LayoutShape shape, double thickness) =>
        WpfShape.Of(((WpfShape)shape).Geometry.GetWidenedPathGeometry(new Pen(Brushes.Black, thickness)));

    /// <inheritdoc/>
    public LayoutShape Widen(LayoutShape shape, LayoutStroke stroke) =>
        WpfShape.Of(((WpfShape)shape).Geometry.GetWidenedPathGeometry(((WpfStroke)stroke).PenFor(Brushes.Black)));

    public LayoutShape Resolved(LayoutShape shape)
    {
        var geometry = ((WpfShape)shape).Geometry;
        if (geometry is not (CombinedGeometry or GeometryGroup)) return shape;

        return WpfShape.Of(PathGeometry.CreateFromGeometry(geometry));
    }

    public LayoutStroke Stroke(LayoutInk? ink, double thickness, ReadOnlySpan<double> dashes = default, StrokeEnds? ends = null) =>
        new WpfStroke((WpfInk?)ink, thickness, dashes.IsEmpty ? null : new DoubleCollection(dashes.ToArray()), ends);

    public LayoutTurn Turn(LayoutMatrix matrix) => new WpfTurn(matrix);

    public LayoutTurn Rotation(double degrees, LayoutPoint about) => new WpfTurn(new RotateTransform(degrees, about.X, about.Y));

    /// <summary>A turn a theme or a typesetter already holds as WPF's own.</summary>
    public WpfTurn Turn(Transform transform) => new(transform);

    public LayoutGuides Guides(double[] across, double[] down) => new WpfGuides(new GuidelineSet(across, down));

    /// <summary>A picture a host handed over — the same handle each time it is handed the same picture.</summary>
    public LayoutPicture Picture(ImageSource picture) => WpfPicture.Of(picture);

    /// <inheritdoc/>
    public LayoutPicture Picture(LayoutPixels pixels) => WpfPicture.Of(WpfPicture.Bitmap(pixels));

    /// <inheritdoc/>
    public LayoutInk PictureInk(LayoutPicture picture, LayoutRect box, LayoutMatrix placement)
    {
        var ink = new ImageBrush(((WpfPicture)picture).Source)
        {
            Stretch = Stretch.Fill,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = box.ToWpf(),
        };

        if (!placement.IsIdentity) ink.Transform = new MatrixTransform(placement.ToWpf());
        RenderOptions.SetBitmapScalingMode(ink, BitmapScalingMode.HighQuality);
        ink.Freeze();

        return new WpfInk(ink);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// WPF draws a tile brush by drawing its whole tile, gaps and all, into one picture of bounded size, so a cell stepped far wider
    /// than itself — a picture repeated 99999 apart so that it shows once — would be drawn so small it blurs. Where no more than one
    /// of its repeats reaches <paramref name="reach"/>, that one is drawn on its own, as it would be by itself.
    /// </remarks>
    public LayoutInk TileInk(LayoutPiece cell, LayoutRect cellBox, LayoutVector step, LayoutMatrix placement, LayoutRect reach, LayoutInk? tint = null)
    {
        var stride = new Vector(Math.Abs(step.X), Math.Abs(step.Y));
        if (stride.X <= 0 || stride.Y <= 0) return Ink(new LayoutColor(0, 0, 0, 0));

        var drawn = WpfPainter.Recording(cell, Brushes.Black);
        if (tint is WpfInk { Brush: var tinting }) drawn = Tinted(drawn, tinting);

        var bounds = cellBox.ToWpf();
        var tile = new Rect(bounds.Left, bounds.Top, stride.X, stride.Y);

        // What one cell keeps of its drawing is its box; the tile is the step, which may be larger (gaps) or smaller (overlap, which
        // a tile cannot show — the overlap is cut).
        var kept = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
        kept.Children.Add(drawn);
        kept.Freeze();

        var placing = placement.ToWpf();

        DrawingBrush ink;
        switch (Repeats(bounds, stride, placing, reach.ToWpf()))
        {
            case { Count: 0 }:
                return Ink(new LayoutColor(0, 0, 0, 0));

            case { Count: 1, Offset: var offset }:
                ink = new DrawingBrush(kept)
                {
                    TileMode = TileMode.None,
                    Stretch = Stretch.Fill,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = bounds,
                    ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = Rect.Offset(bounds, offset),
                };
                break;

            default:
                ink = new DrawingBrush(kept)
                {
                    TileMode = TileMode.Tile,
                    Stretch = Stretch.None,
                    AlignmentX = AlignmentX.Left,
                    AlignmentY = AlignmentY.Top,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = tile,
                    ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = tile,
                };
                break;
        }

        if (!placing.IsIdentity) ink.Transform = new MatrixTransform(placing);
        ink.Freeze();

        return new WpfInk(ink);
    }

    /// <summary>A cell in <paramref name="tint"/>: the colour shown wherever it paints, by how much it paints there.</summary>
    private static Drawing Tinted(Drawing cell, Brush tint)
    {
        var area = cell.Bounds;
        if (area.IsEmpty) return cell;

        var shapes = new DrawingBrush(cell)
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = area,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = area,
        };

        var tinted = new DrawingGroup { OpacityMask = shapes };
        tinted.Children.Add(new GeometryDrawing(tint, null, new RectangleGeometry(area)));
        tinted.Freeze();

        return tinted;
    }

    /// <summary>
    /// How many of a cell's repeats — <paramref name="bounds"/> moved by whole steps of <paramref name="stride"/>, in the cell's own
    /// frame — reach <paramref name="reach"/> through <paramref name="placement"/>, counted no further than two; and, where it is one,
    /// how far that one is moved.
    /// </summary>
    private static (int Count, Vector Offset) Repeats(Rect bounds, Vector stride, Matrix placement, Rect reach)
    {
        if (!placement.HasInverse || reach.IsEmpty) return (2, default);

        var back = placement;
        back.Invert();
        var within = Rect.Transform(reach, back);

        static (long From, long To) Steps(double cellFrom, double cellTo, double reachFrom, double reachTo, double step) =>
            ((long)Math.Ceiling((reachFrom - cellTo) / step), (long)Math.Floor((reachTo - cellFrom) / step));

        var (fromX, toX) = Steps(bounds.Left, bounds.Right, within.Left, within.Right, stride.X);
        var (fromY, toY) = Steps(bounds.Top, bounds.Bottom, within.Top, within.Bottom, stride.Y);
        var across = Math.Max(0, toX - fromX + 1);
        var down = Math.Max(0, toY - fromY + 1);

        if (across == 0 || down == 0) return (0, default);
        if (across > 1 || down > 1) return (2, default);

        return (1, new Vector(fromX * stride.X, fromY * stride.Y));
    }

    /// <summary>How finely a mask read as levels is sampled, in pixels to a device-independent pixel: twice the layout's, so its soft edges stay clean when it is read close up.</summary>
    private const double MaskResolution = 2;

    /// <summary>The most pixels one mask read as levels is drawn into, however large it is.</summary>
    private const double MaskPixels = 8_000_000;

    /// <inheritdoc/>
    /// <remarks>
    /// A mask read as its alpha with nothing to go through is its drawing, whose alpha is what an opacity mask reads. Read as
    /// luminosity, or through a transfer, it is painted into a picture — over its backdrop where it is read as luminosity — whose
    /// alpha is each pixel's level (<see cref="LayoutCompositing.Levels"/>).
    /// </remarks>
    public LayoutInk MaskInk(LayoutPiece drawn, LayoutMaskReads reads, LayoutColor backdrop, byte[]? transfer, LayoutRect reach)
    {
        var drawing = WpfPainter.Recording(drawn, Brushes.Black);
        var bounds = drawing.Bounds;
        var outside = LayoutCompositing.Transferred(
            reads == LayoutMaskReads.Luminosity ? LayoutCompositing.Luma(backdrop.R, backdrop.G, backdrop.B) : (byte)0, transfer);
        var area = reach.ToWpf();

        Brush? ink = null;
        if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0)
        {
            if (reads == LayoutMaskReads.Alpha && transfer is null)
                ink = new DrawingBrush(drawing)
                {
                    Stretch = Stretch.Fill,
                    ViewboxUnits = BrushMappingMode.Absolute,
                    Viewbox = bounds,
                    ViewportUnits = BrushMappingMode.Absolute,
                    Viewport = bounds,
                };
            else if (Rect.Intersect(bounds, area) is { IsEmpty: false, Width: > 0, Height: > 0 } shown)
                ink = Around(Levels(drawing, shown, reads, backdrop, transfer), shown, outside, area);

            ink?.Freeze();
        }

        if (ink is null)
        {
            var none = new SolidColorBrush(Color.FromArgb(outside, 0, 0, 0));
            none.Freeze();
            ink = none;
        }

        return new WpfInk(ink);
    }

    /// <summary>A mask's drawing over <paramref name="shown"/> as the levels it masks with: a picture whose alpha is each level.</summary>
    private static ImageBrush Levels(Drawing drawing, Rect shown, LayoutMaskReads reads, LayoutColor backdrop, byte[]? transfer)
    {
        var resolution = Math.Min(MaskResolution, Math.Sqrt(MaskPixels / (shown.Width * shown.Height)));
        var width = Math.Max(1, (int)Math.Ceiling(shown.Width * resolution));
        var height = Math.Max(1, (int)Math.Ceiling(shown.Height * resolution));

        var under = reads == LayoutMaskReads.Luminosity ? new SolidColorBrush(Color.FromRgb(backdrop.R, backdrop.G, backdrop.B)) : null;
        var pixels = WpfPainter.Rastered(width, height, dc =>
        {
            if (under is not null) dc.DrawRectangle(under, null, new Rect(0, 0, width, height));
            dc.PushTransform(new ScaleTransform(resolution, resolution));
            dc.PushTransform(new TranslateTransform(-shown.X, -shown.Y));
            dc.DrawDrawing(drawing);
            dc.Pop();
            dc.Pop();
        });

        var picture = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, LayoutCompositing.Levels(pixels, reads, transfer), width * 4);
        picture.Freeze();

        return new ImageBrush(picture)
        {
            Stretch = Stretch.Fill,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = shown,
        };
    }

    /// <summary>
    /// <paramref name="inner"/> where a mask's drawing is, and the level <paramref name="outside"/> over the rest of
    /// <paramref name="reach"/> — just <paramref name="inner"/> where the rest hides everything anyway.
    /// </summary>
    private static Brush Around(Brush inner, Rect shown, byte outside, Rect reach)
    {
        if (outside == 0 || reach.IsEmpty) return inner;

        var level = new SolidColorBrush(Color.FromArgb(outside, 0, 0, 0));
        var whole = new DrawingGroup();
        whole.Children.Add(new GeometryDrawing(level, null,
            new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(reach), new RectangleGeometry(shown))));
        whole.Children.Add(new GeometryDrawing(inner, null, new RectangleGeometry(shown)));

        return new DrawingBrush(whole)
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewbox = reach,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = reach,
        };
    }

    /// <inheritdoc/>
    public LayoutPicture? Decoded(EmbeddedPicture picture, double textSize) =>
        EmbeddedPictures.Drawn(picture, textSize) is { } drawn ? WpfPicture.Of(drawn) : null;

    /// <summary>How many device pixels a unit of the layout is drawn across — one, since a layout is measured where it is shown.</summary>
    public const double Density = 1.0;

    public LayoutInk Faded(LayoutInk ink, double opacity)
    {
        if (opacity >= 1) return ink;

        var brush = ((WpfInk)ink).Brush;
        if (_faded.TryGetValue((brush, opacity), out var known)) return known;

        var faded = brush.Clone();
        faded.Opacity = Math.Max(0, opacity);
        faded.Freeze();
        return _faded[(brush, opacity)] = new WpfInk(faded);
    }

    private readonly Dictionary<(Brush Ink, double Opacity), WpfInk> _faded = [];

    public LayoutShape? TextOutline(IShapedText text, LayoutPoint origin) =>
        ((WpfText)text).BuildGeometry(origin.ToWpf()) is { } outline ? WpfShape.Of(outline) : null;

    public LayoutShape? Covering(IShapedText text, LayoutPoint at, int from, int count) =>
        ((WpfText)text).BuildHighlightGeometry(at.ToWpf(), from, count) is { } covered ? WpfShape.Of(covered) : null;

    public IReadOnlyList<LayoutFigure> Flattened(LayoutShape shape, double tolerance)
    {
        var flattened = ((WpfShape)shape).Geometry.GetFlattenedPathGeometry(tolerance, ToleranceType.Absolute);
        var figures = new List<LayoutFigure>(flattened.Figures.Count);
        var points = new List<LayoutPoint>();

        foreach (var figure in flattened.Figures)
        {
            points.Clear();
            points.Add(new LayoutPoint(figure.StartPoint.X, figure.StartPoint.Y));

            foreach (var segment in figure.Segments)
                switch (segment)
                {
                    case PolyLineSegment poly:
                        foreach (var point in poly.Points) points.Add(new LayoutPoint(point.X, point.Y));
                        break;

                    case LineSegment line:
                        points.Add(new LayoutPoint(line.Point.X, line.Point.Y));
                        break;
                }

            figures.Add(new LayoutFigure([.. points], figure.IsClosed));
        }

        return figures;
    }

    /// <inheritdoc/>
    public byte[]? PaintedPng(LayoutPiece laid, LayoutRect area, double scale, LayoutInk text) =>
        WpfPainter.Painted(laid, area.ToWpf(), scale, text.Brush(), null) is { } painted ? WpfPainter.Png(painted) : null;
}
