namespace Nexaflow.Fonts;

/// <summary>
/// Gathers an outline as a font program draws it — moving, drawing lines and curves, closing — into contours, each point carried through
/// <see cref="Place"/> as it comes. A stretch drawn with no figure open starts one where the pen is.
/// </summary>
internal sealed class ContourSink(Func<double, double, OutlinePoint> place)
{
    private readonly List<GlyphContour> _contours = [];
    private List<GlyphSegment>? _segments;
    private OutlinePoint _start;
    private (double X, double Y) _pen;

    /// <summary>Where a point of the program's lands in the outline.</summary>
    public Func<double, double, OutlinePoint> Place { get; } = place;

    public void MoveTo(double x, double y)
    {
        Close();
        _pen = (x, y);
        _start = Place(x, y);
        _segments = [];
    }

    public void LineTo(double x, double y)
    {
        Open();
        _segments!.Add(GlyphSegment.Line(Place(x, y)));
        _pen = (x, y);
    }

    public void QuadraticTo(double cx, double cy, double x, double y)
    {
        Open();
        _segments!.Add(GlyphSegment.Quadratic(Place(cx, cy), Place(x, y)));
        _pen = (x, y);
    }

    public void CubicTo(double c1x, double c1y, double c2x, double c2y, double x, double y)
    {
        Open();
        _segments!.Add(GlyphSegment.Cubic(Place(c1x, c1y), Place(c2x, c2y), Place(x, y)));
        _pen = (x, y);
    }

    /// <summary>Ends the open figure, keeping it where it draws anything.</summary>
    public void Close()
    {
        if (_segments is { Count: > 0 }) _contours.Add(new GlyphContour(_start, _segments));
        _segments = null;
    }

    /// <summary>The figures drawn, the open one closed.</summary>
    public GlyphContour[] Contours()
    {
        Close();
        return [.. _contours];
    }

    private void Open()
    {
        if (_segments is not null) return;
        _start = Place(_pen.X, _pen.Y);
        _segments = [];
    }
}
