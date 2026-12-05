using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// An outline made figure by figure, kept as its figures (<see cref="OutlineShape"/>) until it is asked about or drawn — Avalonia's
/// geometry is written once and cannot be read back, and Skia's path forgets which segments a pen skips, so neither can be the
/// one the other is made from.
/// </summary>
internal sealed class AvaloniaShapeBuilder(bool evenOdd) : ShapeBuilder
{
    private readonly List<OutlineShape.Figure> _figures = [];
    private readonly List<OutlineShape.Segment> _segments = [];
    private (LayoutPoint Start, bool Filled, bool Closed, bool Stroked)? _figure;
    private bool _closed;

    public override void Begin(LayoutPoint at, bool filled = true, bool closed = true, bool stroked = true)
    {
        Finish();
        _figure = (at, filled, closed, stroked);
    }

    public override void LineTo(LayoutPoint to, bool? stroked = null, bool smooth = false) =>
        Add(new OutlineShape.Segment(OutlineShape.SegmentKind.Line, to, default, default, stroked ?? Stroked));

    public override void PolyLineTo(IReadOnlyList<LayoutPoint> points, bool? stroked = null, bool smooth = false)
    {
        foreach (var point in points) LineTo(point, stroked, smooth);
    }

    public override void BezierTo(LayoutPoint first, LayoutPoint second, LayoutPoint to, bool? stroked = null, bool smooth = false) =>
        Add(new OutlineShape.Segment(OutlineShape.SegmentKind.Bezier, to, first, second, stroked ?? Stroked));

    public override void QuadraticTo(LayoutPoint control, LayoutPoint to, bool? stroked = null, bool smooth = false) =>
        Add(new OutlineShape.Segment(OutlineShape.SegmentKind.Quadratic, to, control, default, stroked ?? Stroked));

    public override void ArcTo(LayoutPoint to, double radiusX, double radiusY, double rotation, bool large, bool clockwise,
                               bool? stroked = null, bool smooth = false) =>
        Add(new OutlineShape.Segment(OutlineShape.SegmentKind.Arc, to, new LayoutPoint(radiusX, radiusY), new LayoutPoint(rotation, 0),
                                     stroked ?? Stroked, large, clockwise));

    public override LayoutShape Close()
    {
        if (_closed) throw new InvalidOperationException("an outline is closed once");

        Finish();
        _closed = true;
        return new OutlineShape([.. _figures], evenOdd);
    }

    /// <summary>Whether the figure being made has its edges drawn by a pen.</summary>
    private bool Stroked => _figure?.Stroked ?? true;

    private void Add(OutlineShape.Segment segment)
    {
        if (_figure is null) throw new InvalidOperationException("a segment is drawn from where a figure begins");
        _segments.Add(segment);
    }

    /// <summary>The figure being made, kept with its segments, and the next begun afresh.</summary>
    private void Finish()
    {
        if (_figure is not { } figure) return;

        _figures.Add(new OutlineShape.Figure(figure.Start, figure.Filled, figure.Closed, [.. _segments]));
        _segments.Clear();
        _figure = null;
    }
}
