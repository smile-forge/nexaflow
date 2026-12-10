using Nexaflow.Markdown.Mermaid;

namespace Nexaflow.Markdown.Layout.Mermaid;

/// <summary>
/// One stretch of a connector's line, from where the one before it ends: straight to <see cref="To"/>, or curved to it through its
/// handles — a quadratic through <see cref="First"/> alone, a cubic through both.
/// </summary>
internal readonly record struct ConnectorStretch(LayoutPoint To, LayoutPoint? First = null, LayoutPoint? Second = null);

/// <summary>
/// The line a connector's route is drawn as, in each <see cref="ConnectorCurve"/>: worked out here as stretches, with nothing drawn,
/// so what each curve does to a route is asked of it directly.
/// </summary>
internal static class ConnectorPath
{
    /// <summary>How far round a corner a rounded line turns — less where the runs either side are too short to give it.</summary>
    public const double Bend = 10;

    /// <summary>The stretches <paramref name="points"/> are drawn as, from the first point, in <paramref name="curve"/>.</summary>
    public static IReadOnlyList<ConnectorStretch> Of(IReadOnlyList<LayoutPoint> points, ConnectorCurve curve)
    {
        if (points.Count < 3 || curve == ConnectorCurve.Straight) return [.. points.Skip(1).Select(point => new ConnectorStretch(point))];

        return curve switch
        {
            ConnectorCurve.Rounded => Rounded(points),
            ConnectorCurve.Spline => Spline(points),
            _ => Hand(points),
        };
    }

    /// <summary>
    /// Straight runs, each corner turned by a quadratic whose handle is the corner itself, as far round as <see cref="Bend"/> or half
    /// the shorter run beside it: the line keeps to the route, and a point where the route goes straight on is passed straight.
    /// </summary>
    private static List<ConnectorStretch> Rounded(IReadOnlyList<LayoutPoint> points)
    {
        var stretches = new List<ConnectorStretch>();

        for (var at = 1; at < points.Count - 1; at++)
        {
            var (before, corner, after) = (points[at - 1], points[at], points[at + 1]);
            var (back, on) = (before - corner, after - corner);
            var bend = Math.Min(Bend, Math.Min(back.Length, on.Length) / 2);

            // No turn here, or no room to turn in: the line goes on through the point.
            if (bend < 1e-6 || Math.Abs(LayoutVector.CrossProduct(back, on)) < 1e-9 * back.Length * on.Length)
            {
                stretches.Add(new ConnectorStretch(corner));
                continue;
            }

            stretches.Add(new ConnectorStretch(corner + (back * (bend / back.Length))));
            stretches.Add(new ConnectorStretch(corner + (on * (bend / on.Length)), First: corner));
        }

        stretches.Add(new ConnectorStretch(points[^1]));
        return stretches;
    }

    /// <summary>
    /// The uniform cubic B-spline over the route, its ends held to the first and last points — the curve Mermaid's <c>basis</c> draws:
    /// it starts and ends where the route does and sweeps inside every corner, never past one.
    /// </summary>
    private static List<ConnectorStretch> Spline(IReadOnlyList<LayoutPoint> points)
    {
        var stretches = new List<ConnectorStretch> { new(Mix(points[0], 5, points[1], 1, 6)) };

        for (var at = 2; at <= points.Count; at++)
        {
            var (before, held) = (points[at - 2], points[at - 1]);
            var next = at < points.Count ? points[at] : held;
            stretches.Add(new ConnectorStretch(Mix(before, 1, held, 4, 6, next, 1), Mix(before, 2, held, 1, 3), Mix(before, 1, held, 2, 3)));
        }

        stretches.Add(new ConnectorStretch(points[^1]));
        return stretches;
    }

    /// <summary>
    /// Through every point, each stretch a cubic whose handles lie along the line joining the points either side — a Catmull-Rom spline —
    /// held to a third of the run, so a corner's tangent cannot carry the line past it and back; and the first and last stretches leave
    /// and arrive along their own runs, so the line runs straight out of what it leaves and into what it meets, as a pen would.
    /// </summary>
    private static List<ConnectorStretch> Hand(IReadOnlyList<LayoutPoint> points)
    {
        var stretches = new List<ConnectorStretch>(points.Count - 1);

        for (var at = 0; at < points.Count - 1; at++)
        {
            var (before, from, to, after) = (points[Math.Max(0, at - 1)], points[at], points[at + 1], points[Math.Min(points.Count - 1, at + 2)]);
            var run = to - from;
            var most = run.Length / 3;

            var lead = Held((to - before) / 6, most);
            var trail = Held((after - from) / 6, most);
            if (at == 0) lead = Along(lead, run);
            if (at == points.Count - 2) trail = Along(trail, run);

            stretches.Add(new ConnectorStretch(to, from + lead, to - trail));
        }

        return stretches;
    }

    private static LayoutVector Held(LayoutVector handle, double most)
    {
        var reach = handle.Length;
        return reach <= most || reach < 1e-9 ? handle : handle * (most / reach);
    }

    /// <summary>How much of <paramref name="handle"/> runs the way <paramref name="run"/> goes — none, where it would turn back.</summary>
    private static LayoutVector Along(LayoutVector handle, LayoutVector run)
    {
        var length = run.Length;
        if (length < 1e-9) return handle;
        var way = run / length;
        return way * Math.Max(0, (handle.X * way.X) + (handle.Y * way.Y));
    }

    /// <summary>The weighted mean of two or three points: <c>(a·wa + b·wb + c·wc) / whole</c>.</summary>
    private static LayoutPoint Mix(LayoutPoint a, double wa, LayoutPoint b, double wb, double whole, LayoutPoint? c = null, double wc = 0) =>
        new(((a.X * wa) + (b.X * wb) + ((c?.X ?? 0) * wc)) / whole, ((a.Y * wa) + (b.Y * wb) + ((c?.Y ?? 0) * wc)) / whole);
}
