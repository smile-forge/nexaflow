using Avalonia;
using Avalonia.Media;
using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// An outline a builder made figure by figure (<see cref="AvaloniaShapeBuilder"/>), kept as the figures it was made of: Skia's path
/// and Avalonia's geometry are each written from them as they were said — a figure only stroked kept out of what is filled, and a
/// segment a pen skips skipped by Avalonia's pen as it is by WPF's.
/// </summary>
internal sealed class OutlineShape(OutlineShape.Figure[] figures, bool evenOdd) : AvaloniaShape
{
    private SKPath? _path;

    public override SKPath Path => _path ??= Written(figures, onlyFilled: false);

    protected override SKPath MakeFilled() => figures.All(figure => figure.Filled) ? Path : Written(figures, onlyFilled: true);

    protected override Geometry MakeGeometry()
    {
        var geometry = new StreamGeometry();

        using (var into = geometry.Open())
        {
            into.SetFillRule(evenOdd ? FillRule.EvenOdd : FillRule.NonZero);

            foreach (var figure in figures)
            {
                into.BeginFigure(figure.Start.ToAvalonia(), figure.Filled);

                foreach (var segment in figure.Segments)
                    switch (segment.Kind)
                    {
                        case SegmentKind.Line:
                            into.LineTo(segment.To.ToAvalonia(), segment.Stroked);
                            break;

                        case SegmentKind.Quadratic:
                            into.QuadraticBezierTo(segment.First.ToAvalonia(), segment.To.ToAvalonia(), segment.Stroked);
                            break;

                        case SegmentKind.Bezier:
                            into.CubicBezierTo(segment.First.ToAvalonia(), segment.Second.ToAvalonia(), segment.To.ToAvalonia(), segment.Stroked);
                            break;

                        case SegmentKind.Arc:
                            into.ArcTo(segment.To.ToAvalonia(), new Size(segment.First.X, segment.First.Y), segment.Second.X, segment.Large,
                                       segment.Clockwise ? SweepDirection.Clockwise : SweepDirection.CounterClockwise, segment.Stroked);
                            break;
                    }

                into.EndFigure(figure.Closed);
            }
        }

        return geometry;
    }

    /// <summary>The figures written as Skia's path — all of them, or only those that are filled.</summary>
    private SKPath Written(Figure[] all, bool onlyFilled)
    {
        var path = new SKPath { FillType = evenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding };

        foreach (var figure in all)
        {
            if (onlyFilled && !figure.Filled) continue;

            path.MoveTo(figure.Start.ToSkia());
            foreach (var segment in figure.Segments) Append(path, segment);

            if (figure.Closed) path.Close();
        }

        return path;
    }

    protected override SKPath MakeStroked() => figures.All(figure => figure.Segments.All(segment => segment.Stroked)) ? Path : Traced();

    /// <summary>
    /// The stroked segments only: a run of them is a figure of its own, broken where a segment is unstroked, and a closed figure is
    /// closed only where every segment of it is stroked — otherwise its closing edge is a stroked segment of the run it ends.
    /// </summary>
    private SKPath Traced()
    {
        var path = new SKPath { FillType = evenOdd ? SKPathFillType.EvenOdd : SKPathFillType.Winding };

        foreach (var figure in figures)
        {
            var at = figure.Start;
            var drawing = false;

            foreach (var segment in figure.Segments)
            {
                if (segment.Stroked)
                {
                    if (!drawing) path.MoveTo(at.ToSkia());
                    drawing = true;
                    Append(path, segment);
                }
                else drawing = false;

                at = segment.To;
            }

            if (!figure.Closed || at == figure.Start) continue;
            if (!drawing) path.MoveTo(at.ToSkia());
            path.LineTo(figure.Start.ToSkia());
        }

        return path;
    }

    /// <summary>One segment, drawn on from where the path stands.</summary>
    private static void Append(SKPath path, Segment segment)
    {
        switch (segment.Kind)
        {
            case SegmentKind.Line:
                path.LineTo(segment.To.ToSkia());
                break;

            case SegmentKind.Quadratic:
                path.QuadTo(segment.First.ToSkia(), segment.To.ToSkia());
                break;

            case SegmentKind.Bezier:
                path.CubicTo(segment.First.ToSkia(), segment.Second.ToSkia(), segment.To.ToSkia());
                break;

            case SegmentKind.Arc:
                path.ArcTo((float)segment.First.X, (float)segment.First.Y, (float)segment.Second.X,
                           segment.Large ? SKPathArcSize.Large : SKPathArcSize.Small,
                           segment.Clockwise ? SKPathDirection.Clockwise : SKPathDirection.CounterClockwise,
                           (float)segment.To.X, (float)segment.To.Y);
                break;
        }
    }

    /// <summary>One figure: where it starts, whether it is filled and closed, and its segments in order.</summary>
    internal sealed record Figure(LayoutPoint Start, bool Filled, bool Closed, Segment[] Segments);

    /// <summary>What kind of segment one is.</summary>
    internal enum SegmentKind : byte
    {
        Line,
        Quadratic,
        Bezier,
        Arc,
    }

    /// <summary>
    /// One segment: where it ends, and its control points — for an arc, its radii across and down in <see cref="First"/> and its
    /// rotation in <see cref="Second"/>'s X.
    /// </summary>
    internal readonly record struct Segment(SegmentKind Kind, LayoutPoint To, LayoutPoint First, LayoutPoint Second, bool Stroked,
                                            bool Large = false, bool Clockwise = false);
}
