using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// An outline as straight lines, its curves broken no further than a tolerance from where they run: each curve cut into as many
/// equal steps as its bend needs (Wang's bound), a conic first made the quadratics it is near.
/// </summary>
internal static class Flattening
{
    public static IReadOnlyList<LayoutFigure> Of(SKPath path, double tolerance)
    {
        var tol = Math.Max(1e-4, tolerance);
        var figures = new List<LayoutFigure>();
        var points = new List<LayoutPoint>();
        var closed = false;

        void Finish()
        {
            if (points.Count > 0) figures.Add(new LayoutFigure([.. points], closed));
            points.Clear();
            closed = false;
        }

        using var walk = path.CreateRawIterator();
        Span<SKPoint> at = stackalloc SKPoint[4];
        SKPathVerb verb;

        while ((verb = walk.Next(at)) != SKPathVerb.Done)
            switch (verb)
            {
                case SKPathVerb.Move:
                    Finish();
                    points.Add(Point(at[0]));
                    break;

                case SKPathVerb.Line:
                    points.Add(Point(at[1]));
                    break;

                case SKPathVerb.Quad:
                    Quadratic(points, at[0], at[1], at[2], tol);
                    break;

                case SKPathVerb.Conic:
                    var quads = SKPath.ConvertConicToQuads(at[0], at[1], at[2], walk.ConicWeight(), Powers(at[0], at[1], at[2], tol));
                    for (var q = 0; q + 2 < quads.Length; q += 2) Quadratic(points, quads[q], quads[q + 1], quads[q + 2], tol);
                    break;

                case SKPathVerb.Cubic:
                    Cubic(points, at[0], at[1], at[2], at[3], tol);
                    break;

                case SKPathVerb.Close:
                    closed = true;
                    Finish();
                    break;
            }

        Finish();
        return figures;
    }

    private static void Quadratic(List<LayoutPoint> into, SKPoint p0, SKPoint p1, SKPoint p2, double tol)
    {
        var bend = Length(p0.X - (2 * p1.X) + p2.X, p0.Y - (2 * p1.Y) + p2.Y);
        var steps = Math.Clamp((int)Math.Ceiling(Math.Sqrt(bend / (4 * tol))), 1, 1024);

        for (var step = 1; step <= steps; step++)
        {
            var t = (double)step / steps;
            var u = 1 - t;
            into.Add(new LayoutPoint((u * u * p0.X) + (2 * u * t * p1.X) + (t * t * p2.X), (u * u * p0.Y) + (2 * u * t * p1.Y) + (t * t * p2.Y)));
        }
    }

    private static void Cubic(List<LayoutPoint> into, SKPoint p0, SKPoint p1, SKPoint p2, SKPoint p3, double tol)
    {
        var bend = Math.Max(Length(p0.X - (2 * p1.X) + p2.X, p0.Y - (2 * p1.Y) + p2.Y), Length(p1.X - (2 * p2.X) + p3.X, p1.Y - (2 * p2.Y) + p3.Y));
        var steps = Math.Clamp((int)Math.Ceiling(Math.Sqrt(0.75 * bend / tol)), 1, 1024);

        for (var step = 1; step <= steps; step++)
        {
            var t = (double)step / steps;
            var u = 1 - t;
            var (a, b, c, d) = (u * u * u, 3 * u * u * t, 3 * u * t * t, t * t * t);
            into.Add(new LayoutPoint((a * p0.X) + (b * p1.X) + (c * p2.X) + (d * p3.X), (a * p0.Y) + (b * p1.Y) + (c * p2.Y) + (d * p3.Y)));
        }
    }

    /// <summary>How finely a conic is cut into quadratics — two to the power returned — for its quadratics to stay near enough to it.</summary>
    private static int Powers(SKPoint p0, SKPoint p1, SKPoint p2, double tol)
    {
        var reach = Math.Max(Length(p1.X - p0.X, p1.Y - p0.Y), Length(p2.X - p1.X, p2.Y - p1.Y));
        return Math.Clamp((int)Math.Ceiling(Math.Log2(Math.Max(1, reach / (16 * tol)))), 1, 5);
    }

    private static double Length(double x, double y) => Math.Sqrt((x * x) + (y * y));

    private static LayoutPoint Point(SKPoint point) => new(point.X, point.Y);
}
