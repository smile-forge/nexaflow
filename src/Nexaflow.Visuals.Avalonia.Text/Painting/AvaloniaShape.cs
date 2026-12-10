using Avalonia;
using Avalonia.Media;
using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// An outline, as Skia's path and the Avalonia geometry it is drawn as — each made the first time it is asked for and kept, so an
/// outline laid and never seen is never made into a geometry, and one only drawn is never asked a question of Skia.
///
/// <para>
/// <strong>Skia answers; Avalonia draws.</strong> Avalonia's geometry keeps its path to itself, so whatever a builder asks of an
/// outline — whether a point is inside it, how far it reaches, the outline a pen would ink, two outlines made one, the outline as
/// straight lines — is asked of Skia's path, which is what Avalonia draws with in the end. Each kind of outline says how both are
/// made from what it was made of (<see cref="Path"/>, <see cref="MakeGeometry"/>).
/// </para>
/// </summary>
public abstract class AvaloniaShape : LayoutShape
{
    private SKPath? _filled;
    private Geometry? _geometry;
    private LayoutRect? _bounds;

    /// <summary>The whole outline as Skia's path: every figure, filled or only stroked.</summary>
    public abstract SKPath Path { get; }

    /// <summary>
    /// What of it is filled: the whole path, but where a figure was made only to be stroked — which WPF and Avalonia leave unfilled
    /// and a press never lands inside.
    /// </summary>
    public SKPath Filled => _filled ??= MakeFilled();

    /// <summary>The outline as the geometry Avalonia draws it with.</summary>
    public Geometry Geometry => _geometry ??= MakeGeometry();

    /// <summary>
    /// What of the outline a pen inks: the whole path, but where a segment was made unstroked — which WPF's pen and widening both pass
    /// over — each run of stroked segments its own open figure. What a stroke is outlined and widened along.
    /// </summary>
    public SKPath StrokedPath => _strokedPath ??= MakeStroked();

    private SKPath? _strokedPath;

    /// <summary>What of the path a pen inks — the whole of it, for an outline every segment of which is stroked.</summary>
    protected virtual SKPath MakeStroked() => Path;

    public override LayoutRect Bounds => _bounds ??= Path.IsEmpty ? LayoutRect.Empty : Path.TightBounds.ToLayout();

    public override bool Contains(LayoutPoint point) => Filled.Contains((float)point.X, (float)point.Y);

    public override bool Touches(LayoutRect area)
    {
        if (area.IsEmpty || Filled.IsEmpty || !Bounds.IntersectsWith(area)) return false;

        using var box = new SKPath();
        box.AddRect(area.ToSkia());

        using var shared = Filled.Op(box, SKPathOp.Intersect);
        return shared is { IsEmpty: false };
    }

    /// <summary>What of the path is filled — the whole of it, for an outline every figure of which is.</summary>
    protected virtual SKPath MakeFilled() => Path;

    /// <summary>The geometry Avalonia draws the outline with, made from its path for an outline with nothing more to say of how it is drawn.</summary>
    protected virtual Geometry MakeGeometry() => Drawn(Path);

    /// <summary>An outline that is a path and nothing else, made by Skia — a combination worked out, a stroke widened, letters cut.</summary>
    public static AvaloniaShape Of(SKPath path) => new PathShape(path);

    /// <summary>
    /// <paramref name="path"/> as an Avalonia geometry, figure for figure: each curve as Avalonia has it, a conic — which Avalonia has
    /// no segment for — as the quadratics it is near.
    /// </summary>
    internal static StreamGeometry Drawn(SKPath path)
    {
        var geometry = new StreamGeometry();

        using (var into = geometry.Open())
        {
            into.SetFillRule(path.FillType is SKPathFillType.EvenOdd or SKPathFillType.InverseEvenOdd ? FillRule.EvenOdd : FillRule.NonZero);

            using var walk = path.CreateRawIterator();
            Span<SKPoint> points = stackalloc SKPoint[4];
            var open = false;
            SKPathVerb verb;

            while ((verb = walk.Next(points)) != SKPathVerb.Done)
                switch (verb)
                {
                    case SKPathVerb.Move:
                        if (open) into.EndFigure(false);
                        into.BeginFigure(Point(points[0]), true);
                        open = true;
                        break;

                    case SKPathVerb.Line:
                        into.LineTo(Point(points[1]));
                        break;

                    case SKPathVerb.Quad:
                        into.QuadraticBezierTo(Point(points[1]), Point(points[2]));
                        break;

                    case SKPathVerb.Conic:
                        var quads = SKPath.ConvertConicToQuads(points[0], points[1], points[2], walk.ConicWeight(), 2);
                        for (var at = 1; at + 1 < quads.Length; at += 2) into.QuadraticBezierTo(Point(quads[at]), Point(quads[at + 1]));
                        break;

                    case SKPathVerb.Cubic:
                        into.CubicBezierTo(Point(points[1]), Point(points[2]), Point(points[3]));
                        break;

                    case SKPathVerb.Close:
                        if (open) into.EndFigure(true);
                        open = false;
                        break;
                }

            if (open) into.EndFigure(false);
        }

        return geometry;
    }

    private static Point Point(SKPoint point) => new(point.X, point.Y);

    /// <summary>An outline that is only its path.</summary>
    private sealed class PathShape(SKPath path) : AvaloniaShape
    {
        public override SKPath Path { get; } = path;
    }
}
