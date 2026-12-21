using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Prose;

namespace Nexaflow.Tests.EngineContract;

/// <summary>
/// A medium with no screen behind it: every character one advance wide, every line one height, every shape the box it reaches — enough
/// for the engine to lay, step, find and paint by, and nothing a toolkit would have to supply. What it is asked to set is kept
/// (<see cref="Shaped"/>), so a test can say what a paint read.
/// </summary>
internal sealed class HeadlessMedium : ILayoutMedium
{
    /// <summary>How wide a character is set, as a share of the size it is set at.</summary>
    public const double Advance = 0.6;

    /// <summary>How tall a line is, as a share of the size it is set at.</summary>
    public const double LineHeight = 1.25;

    /// <summary>Every run of text the engine asked to have set, in order.</summary>
    public List<string> Shaped { get; } = [];

    public LayoutInk Ink(LayoutColor color) => new Inked(color);

    public LayoutFace Face(string family, int weight = 400, bool italic = false) => new Faced(family, weight, italic);

    /// <summary>Every family, since every face here is measured alike.</summary>
    public bool Holds(string family) => true;

    public IShapedText Shape(string text, LayoutFace face, double size, LayoutInk ink, TextLines lines = TextLines.None, LayoutInk? dots = null,
                             IReadOnlyList<(int Start, int Length, LayoutFace Face)>? faces = null, double letterSpacing = 0,
                             LayoutFontFeatures features = LayoutFontFeatures.FontsOwn)
    {
        Shaped.Add(text);
        return new SetText(text, size, letterSpacing);
    }

    public TextMeasure Measuring(LayoutFace face, double size, LayoutFontFeatures features = LayoutFontFeatures.FontsOwn) => new Measure(size);

    public ShapedLine Line(string line, LayoutFace face, double size) => new SetLine(line, size);

    public IShapedGlyphs Glyphs(LayoutFace face, double size, LayoutPoint origin, ushort[] indices, double[] advances, LayoutVector[]? offsets = null) =>
        new SetGlyphs(new LayoutRect(origin.X, origin.Y - size, advances.Sum(), size * LineHeight));

    public LayoutFace Font(string file) => new Faced(file, 400, false);

    public LayoutPicture? Decoded(EmbeddedPicture picture, double textSize) => null;

    public byte[]? PaintedPng(LayoutPiece laid, LayoutRect area, double scale, LayoutInk text) => null;

    public IShapedGlyphs? Character(LayoutFace face, char character, double size, LayoutPoint origin) =>
        new SetGlyphs(new LayoutRect(origin.X, origin.Y - size, size * Advance, size * LineHeight));

    public LetterInk Letter(LayoutFace face, char character) => new(Advance, 0.7, 0.2);

    public LayoutShape? GlyphOutline(LayoutFace face, int codepoint, double size, LayoutPoint baseline) =>
        new Boxed(new LayoutRect(baseline.X, baseline.Y - (size * 0.7), size * Advance, size * 0.7));

    public double GlyphAdvance(LayoutFace face, int codepoint, double size) => size * Advance;

    public ShapeBuilder Outline(bool evenOdd = true) => new Outlining();

    public LayoutShape Rectangle(LayoutRect box, double radiusX = 0, double radiusY = 0) => new Boxed(box);

    public LayoutShape Ellipse(LayoutPoint centre, double radiusX, double radiusY) =>
        new Boxed(new LayoutRect(centre.X - radiusX, centre.Y - radiusY, radiusX * 2, radiusY * 2));

    public LayoutShape Ellipse(LayoutRect box) => new Boxed(box);

    public LayoutShape Line(LayoutPoint from, LayoutPoint to) => new Boxed(Around([from, to]));

    public LayoutShape Group(IReadOnlyList<LayoutShape> shapes, bool evenOdd = true) => new Boxed(Around(shapes));

    public LayoutShape Transformed(LayoutShape shape, LayoutMatrix matrix)
    {
        var box = shape.Bounds;
        return new Boxed(Around([matrix.Transform(new LayoutPoint(box.X, box.Y)), matrix.Transform(new LayoutPoint(box.X + box.Width, box.Y + box.Height))]));
    }

    public LayoutInk Gradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to) => new Inked(stops[0].Color);

    public LayoutInk LinearGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint from, LayoutPoint to, LayoutMatrix transform) =>
        new Inked(stops[0].Color);

    public LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint centre, double radiusX, double radiusY,
                                    LayoutPoint focus, LayoutMatrix transform) =>
        new Inked(stops[0].Color);

    public LayoutShape Combine(LayoutShape a, LayoutShape b, ShapeCombine combine) => new Boxed(Around([a, b]));

    public LayoutShape Widen(LayoutShape shape, double thickness)
    {
        var box = shape.Bounds;
        return new Boxed(new LayoutRect(box.X - (thickness / 2), box.Y - (thickness / 2), box.Width + thickness, box.Height + thickness));
    }

    public LayoutShape Resolved(LayoutShape shape) => shape;

    public LayoutStroke Stroke(LayoutInk? ink, double thickness, ReadOnlySpan<double> dashes = default, StrokeEnds? ends = null) =>
        new Stroked(ink, thickness);

    public LayoutTurn Turn(LayoutMatrix matrix) => new Turned(matrix);

    public LayoutTurn Rotation(double degrees, LayoutPoint about) => new Turned(LayoutMatrix.Rotation(degrees, about.X, about.Y));

    public LayoutGuides Guides(double[] across, double[] down) => new Guided();

    public LayoutInk Faded(LayoutInk ink, double opacity) =>
        new Inked(ink.Color with { A = (byte)Math.Round(ink.Color.A * Math.Clamp(opacity, 0, 1)) });

    public LayoutShape? TextOutline(IShapedText text, LayoutPoint origin) => new Boxed(new LayoutRect(origin.X, origin.Y, text.Width, text.Height));

    public LayoutShape? Covering(IShapedText text, LayoutPoint at, int from, int count) => new Boxed(text.Covers(at, from, count));

    public IReadOnlyList<LayoutFigure> Flattened(LayoutShape shape, double tolerance)
    {
        var box = shape.Bounds;
        return [new LayoutFigure([new(box.X, box.Y), new(box.X + box.Width, box.Y), new(box.X + box.Width, box.Y + box.Height), new(box.X, box.Y + box.Height)], true)];
    }

    public LayoutPicture Picture(LayoutPixels pixels) => new Pictured(pixels);

    public LayoutInk PictureInk(LayoutPicture picture, LayoutRect box, LayoutMatrix placement) => new Inked(LayoutColor.Of(0, 0, 0));

    public LayoutInk TileInk(LayoutPiece cell, LayoutRect cellBox, LayoutVector step, LayoutMatrix placement, LayoutRect reach, LayoutInk? tint = null) =>
        tint ?? new Inked(LayoutColor.Of(0, 0, 0));

    public LayoutInk MaskInk(LayoutPiece drawn, LayoutMaskReads reads, LayoutColor backdrop, byte[]? transfer, LayoutRect reach) =>
        new Inked(LayoutColor.Of(0, 0, 0));

    public LayoutInk RadialGradient(IReadOnlyList<(LayoutColor Color, double At)> stops, LayoutPoint fromCentre, double fromRadius, LayoutPoint toCentre,
                                    double toRadius, LayoutMatrix transform) =>
        new Inked(stops[0].Color);

    public LayoutShape Widen(LayoutShape shape, LayoutStroke stroke) => Widen(shape, stroke.Thickness);

    private static LayoutRect Around(IEnumerable<LayoutPoint> points)
    {
        var all = points.ToList();
        var (left, top) = (all.Min(point => point.X), all.Min(point => point.Y));
        return new LayoutRect(left, top, all.Max(point => point.X) - left, all.Max(point => point.Y) - top);
    }

    private static LayoutRect Around(IEnumerable<LayoutShape> shapes) =>
        shapes.Select(shape => shape.Bounds).DefaultIfEmpty(new LayoutRect(0, 0, 0, 0)).Aggregate(LayoutRect.Union);

    private sealed class Inked(LayoutColor color) : LayoutInk
    {
        public override LayoutColor Color => color;
    }

    private sealed class Faced(string family, int weight, bool italic) : LayoutFace
    {
        public override string Family => family;
        public override int Weight => weight;
        public override bool Italic => italic;
    }

    private sealed class Measure(double size) : TextMeasure
    {
        public override (double Width, double Advance) Of(ReadOnlySpan<char> text)
        {
            var advance = text.Length * size * HeadlessMedium.Advance;
            return (text.TrimEnd(' ').Length * size * HeadlessMedium.Advance, advance);
        }
    }

    private sealed class SetLine(string line, double size) : ShapedLine
    {
        public override double Height => size * LineHeight;

        public override IReadOnlyList<LayoutRect> Letters() =>
            [.. Enumerable.Range(0, line.Length).Select(index => new LayoutRect(index * size * Advance, 0, size * Advance, Height))];

        public override void Dispose() { }
    }

    private sealed class SetText(string text, double size, double letterSpacing = 0) : IShapedText
    {
        private double _room = double.PositiveInfinity;

        /// <summary>How far each letter reaches, the room after it taken in.</summary>
        private double Step => (size * Advance) + letterSpacing;

        public string Text => text;
        public double Width => text.TrimEnd(' ').Length * Step;
        public double WidthWithSpace => text.Length * Step;
        public double Height => size * LineHeight;
        public double Baseline => size;
        public double Extent => Height;
        public double Overhang => 0;
        public double Room => _room;
        public LayoutAlign Align { get; private set; }
        public bool CutShort => Width > _room;

        public void Bound(double room, LayoutAlign align)
        {
            _room = room;
            Align = align;
        }

        public LayoutRect Covers(LayoutPoint at, int from, int count) =>
            new(at.X + (from * Step), at.Y, Math.Max(0, count) * Step, Height);
    }

    private sealed class SetGlyphs(LayoutRect covers) : IShapedGlyphs
    {
        public LayoutRect Covers => covers;
    }

    private sealed class Boxed(LayoutRect box) : LayoutShape
    {
        public override LayoutRect Bounds => box;
        public override bool Contains(LayoutPoint point) => box.Contains(point);
        public override bool Touches(LayoutRect area) => box.IntersectsWith(area);
    }

    private sealed class Outlining : ShapeBuilder
    {
        private readonly List<LayoutPoint> _points = [];

        public override void Begin(LayoutPoint at, bool filled = true, bool closed = true, bool stroked = true) => _points.Add(at);
        public override void LineTo(LayoutPoint to, bool? stroked = null, bool smooth = false) => _points.Add(to);
        public override void PolyLineTo(IReadOnlyList<LayoutPoint> points, bool? stroked = null, bool smooth = false) => _points.AddRange(points);
        public override void BezierTo(LayoutPoint first, LayoutPoint second, LayoutPoint to, bool? stroked = null, bool smooth = false) => _points.AddRange([first, second, to]);
        public override void QuadraticTo(LayoutPoint control, LayoutPoint to, bool? stroked = null, bool smooth = false) => _points.AddRange([control, to]);

        public override void ArcTo(LayoutPoint to, double radiusX, double radiusY, double rotation, bool large, bool clockwise, bool? stroked = null,
                                   bool smooth = false) =>
            _points.Add(to);

        public override LayoutShape Close() => new Boxed(_points.Count == 0 ? new LayoutRect(0, 0, 0, 0) : Around(_points));
    }

    private sealed class Stroked(LayoutInk? ink, double thickness) : LayoutStroke
    {
        public override LayoutInk? Ink => ink;
        public override double Thickness => thickness;
    }

    private sealed class Turned(LayoutMatrix matrix) : LayoutTurn
    {
        public override LayoutMatrix Matrix => matrix;
    }

    private sealed class Guided : LayoutGuides;

    private sealed class Pictured(LayoutPixels pixels) : LayoutPicture
    {
        public override double Width => pixels.Across;
        public override double Height => pixels.Down;
        public override LayoutPixels? Pixels(double widest) => pixels;
    }
}
