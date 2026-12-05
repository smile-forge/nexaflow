using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Layout.Pdf;

/// <summary>
/// PDF's mitred joins as a medium's stroke can draw them. A join whose miter would reach past the miter limit PDF bevels (8.4.3.5);
/// a stroke's own miter instead cuts it off at the limit, so a stroke that doubles back on itself — a rule drawn as a short line there
/// and back, thick enough to be a bar — grows a spike the limit's length that can black out everything around it. Both measure the
/// limit alike, the miter's length over the line's width, so a stroke none of whose joins reach past it draws as PDF says with the
/// stroke's own miter; one that has any is drawn bevelled, and its joins within the limit given their miters back.
/// </summary>
internal static class PdfMiters
{
    // A turn this slight is a straight line on: there is no corner to fill.
    private const double Straight = 1e-9;

    /// <summary>
    /// The miters <paramref name="contour"/>'s bevelled joins lack, through <paramref name="through"/> and for a line
    /// <paramref name="width"/> wide there: null where no join reaches past <paramref name="miterLimit"/>, and the stroke's own miter
    /// draws it as it is; otherwise each join within the limit, and inside a dash, as the triangle between its bevel and its miter point.
    /// </summary>
    /// <param name="dashes">The dash lengths in the same space as <paramref name="width"/>, or empty for a solid line.</param>
    /// <param name="phase">How far into the dashes each figure starts, in the same space.</param>
    public static LayoutShape? Restored(ILayoutMedium medium, PdfContour contour, LayoutMatrix through, double width, double miterLimit,
        IReadOnlyList<double> dashes, double phase)
    {
        var half = width / 2;
        ShapeBuilder? wedges = null;
        var beyond = false;

        foreach (var figure in Figures(contour, through))
        {
            var along = 0.0;
            var count = figure.Closed ? figure.Segments.Count : figure.Segments.Count - 1;
            for (var i = 0; i < count; i++)
            {
                var into = figure.Segments[i];
                var outOf = figure.Segments[(i + 1) % figure.Segments.Count];
                along += into.Length;

                var turn = Cross(into.Leaving, outOf.Entering);
                var on = Dot(into.Leaving, outOf.Entering);
                if (Math.Abs(turn) < Straight && on > 0) continue;

                // The miter's length over the line's width: 1 / sin(φ / 2), φ the angle between the two segments.
                var sine = Math.Sqrt(Math.Max(0, (1 + on) / 2));
                if (sine * miterLimit < 1)
                {
                    beyond = true;
                    continue;
                }

                if (!InDash(along, dashes, phase)) continue;

                var outer = turn > 0 ? 1 : -1;
                var first = new LayoutVector(into.Leaving.Y * outer, -into.Leaving.X * outer);
                var second = new LayoutVector(outOf.Entering.Y * outer, -outOf.Entering.X * outer);
                var bisector = Unit(new LayoutVector(first.X + second.X, first.Y + second.Y));
                if (bisector is not { } toward) continue;

                var corner = into.End;
                wedges ??= medium.Outline(evenOdd: false);
                wedges.Begin(Off(corner, first, half), filled: true, closed: true, stroked: false);
                wedges.LineTo(Off(corner, toward, half / sine));
                wedges.LineTo(Off(corner, second, half));
            }
        }

        if (!beyond) return null;

        return wedges?.Close() ?? medium.Outline(evenOdd: false).Close();
    }

    /// <summary>Whether a point <paramref name="along"/> a figure falls in a dash rather than a gap.</summary>
    private static bool InDash(double along, IReadOnlyList<double> dashes, double phase)
    {
        if (dashes.Count == 0) return true;

        // An odd number of lengths is repeated to make the pattern, as PDF repeats it (8.4.3.6).
        var cycle = 0.0;
        var repeat = dashes.Count % 2 == 0 ? 1 : 2;
        for (var r = 0; r < repeat; r++) foreach (var length in dashes) cycle += length;
        if (cycle <= 0) return true;

        var at = (along + phase) % cycle;
        if (at < 0) at += cycle;
        for (var i = 0; ; i++)
        {
            var length = dashes[i % dashes.Count];
            if (at < length) return i % 2 == 0;
            at -= length;
        }
    }

    /// <summary>
    /// The figures of <paramref name="contour"/> through <paramref name="through"/>, each its segments that have a direction (a segment of
    /// no length makes no join), and whether it is closed.
    /// </summary>
    private static List<Figure> Figures(PdfContour contour, LayoutMatrix through)
    {
        var figures = new List<Figure>();
        var steps = contour.Steps;
        var coordinates = contour.Coordinates;
        Figure? figure = null;
        LayoutPoint start = default, now = default;
        var at = 0;

        for (var i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            switch (step)
            {
                case PdfContour.Step.Move:
                    figure = null;
                    start = now = At(coordinates, at, through);
                    break;
                case PdfContour.Step.Line:
                    var to = At(coordinates, at, through);
                    Add(ref figure, figures, Segment.Straight(now, to));
                    now = to;
                    break;
                case PdfContour.Step.Cubic:
                    var end = At(coordinates, at + 4, through);
                    Add(ref figure, figures, Segment.Curved(now, At(coordinates, at, through), At(coordinates, at + 2, through), end));
                    now = end;
                    break;
                case PdfContour.Step.Quadratic:
                    var control = At(coordinates, at, through);
                    var reached = At(coordinates, at + 2, through);
                    Add(ref figure, figures, Segment.Curved(now, Toward(now, control, 2.0 / 3), Toward(reached, control, 2.0 / 3), reached));
                    now = reached;
                    break;
                case PdfContour.Step.Close:
                    if (figure is not null)
                    {
                        if (Segment.Straight(now, start) is { } closing) figure.Segments.Add(closing);
                        figure.Closed = true;
                    }

                    // A figure that goes on after its close starts again from where it began, as in PostScript.
                    figure = null;
                    now = start;
                    break;
            }

            at += PdfContour.Arity(step);
        }

        figures.RemoveAll(static f => f.Segments.Count == 0);
        return figures;
    }

    private static void Add(ref Figure? figure, List<Figure> figures, Segment? segment)
    {
        if (figure is null)
        {
            figure = new Figure();
            figures.Add(figure);
        }

        if (segment is { } made) figure.Segments.Add(made);
    }

    private static LayoutPoint At(ReadOnlySpan<double> coordinates, int index, LayoutMatrix through) =>
        through.Transform(new LayoutPoint(coordinates[index], coordinates[index + 1]));

    /// <summary>The point <paramref name="share"/> of the way from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static LayoutPoint Toward(LayoutPoint from, LayoutPoint to, double share) =>
        new(from.X + ((to.X - from.X) * share), from.Y + ((to.Y - from.Y) * share));

    private static LayoutPoint Off(LayoutPoint point, LayoutVector direction, double by) =>
        new(point.X + (direction.X * by), point.Y + (direction.Y * by));

    private static LayoutVector? Unit(LayoutVector vector)
    {
        var length = Math.Sqrt((vector.X * vector.X) + (vector.Y * vector.Y));
        return length > 0 ? new LayoutVector(vector.X / length, vector.Y / length) : null;
    }

    private static double Cross(LayoutVector a, LayoutVector b) => (a.X * b.Y) - (a.Y * b.X);

    private static double Dot(LayoutVector a, LayoutVector b) => (a.X * b.X) + (a.Y * b.Y);

    private sealed class Figure
    {
        public List<Segment> Segments { get; } = [];

        public bool Closed { get; set; }
    }

    /// <summary>A segment with a direction: where it ends, its unit tangent entering and leaving, and its length.</summary>
    private readonly record struct Segment(LayoutPoint End, LayoutVector Entering, LayoutVector Leaving, double Length)
    {
        public static Segment? Straight(LayoutPoint from, LayoutPoint to)
        {
            var (dx, dy) = (to.X - from.X, to.Y - from.Y);
            var length = Math.Sqrt((dx * dx) + (dy * dy));
            if (length <= 0) return null;

            var direction = new LayoutVector(dx / length, dy / length);
            return new Segment(to, direction, direction, length);
        }

        /// <summary>
        /// A cubic, its tangents taken from the nearest control point that is not its end, and its length from a polyline through it
        /// fine enough for a dash to fall within a fraction of where it does.
        /// </summary>
        public static Segment? Curved(LayoutPoint from, LayoutPoint first, LayoutPoint second, LayoutPoint to)
        {
            if (Direction(from, first, second, to) is not { } entering || Direction(to, second, first, from) is not { } leaving) return null;

            const int pieces = 16;
            var length = 0.0;
            var last = from;
            for (var k = 1; k <= pieces; k++)
            {
                var t = (double)k / pieces;
                var u = 1 - t;
                var point = new LayoutPoint(
                    (u * u * u * from.X) + (3 * u * u * t * first.X) + (3 * u * t * t * second.X) + (t * t * t * to.X),
                    (u * u * u * from.Y) + (3 * u * u * t * first.Y) + (3 * u * t * t * second.Y) + (t * t * t * to.Y));
                length += Math.Sqrt(((point.X - last.X) * (point.X - last.X)) + ((point.Y - last.Y) * (point.Y - last.Y)));
                last = point;
            }

            return new Segment(to, entering, new LayoutVector(-leaving.X, -leaving.Y), length);
        }

        private static LayoutVector? Direction(LayoutPoint end, LayoutPoint near, LayoutPoint far, LayoutPoint other)
        {
            foreach (var toward in (ReadOnlySpan<LayoutPoint>)[near, far, other])
                if (Unit(new LayoutVector(toward.X - end.X, toward.Y - end.Y)) is { } direction)
                    return direction;

            return null;
        }
    }
}
