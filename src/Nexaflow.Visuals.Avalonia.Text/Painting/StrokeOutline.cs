using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// The outline a WPF pen inks tracing a path, worked out by Skia: the path broken into its dashes, each stroked flat, and every end
/// capped as WPF caps it — a figure's start with its start cap, its end with its end cap, and an end a dash made with the dash cap.
/// What a pen draws where its ends are not all one (<see cref="AvaloniaStroke"/>), and what a stroke is widened into.
/// </summary>
internal static class StrokeOutline
{
    /// <summary>How near two points stand to be the same end.</summary>
    private const float Near = 1e-3f;

    public static SKPath Of(SKPath path, double thickness, double[]? dashes, StrokeEnds ends)
    {
        var width = (float)Math.Max(thickness, 0);
        var outline = new SKPath { FillType = SKPathFillType.Winding };
        if (width <= 0 || path.IsEmpty) return outline;

        using var centre = Dashed(path, width, dashes, ends.DashOffset);

        using (var flat = new SKPaint
        {
            Style = SKPaintStyle.Stroke,
            StrokeWidth = width,
            StrokeCap = SKStrokeCap.Butt,
            StrokeJoin = ends.Join switch { StrokeJoin.Round => SKStrokeJoin.Round, StrokeJoin.Bevel => SKStrokeJoin.Bevel, _ => SKStrokeJoin.Miter },
            StrokeMiter = (float)ends.MiterLimit,
        })
        using (var stroked = new SKPath())
            if (flat.GetFillPath(centre, stroked)) outline.AddPath(stroked);

        var (starts, finishes) = Ends(path);

        using var measure = new SKPathMeasure(centre, false);
        do
        {
            if (measure.Length <= 0 || measure.IsClosed) continue;

            if (measure.GetPositionAndTangent(0, out var first, out var leaving))
                Cap(outline, first, new SKPoint(-leaving.X, -leaving.Y), width, Which(first, starts, ends.StartCap, ends.DashCap));

            if (measure.GetPositionAndTangent(measure.Length, out var last, out var arriving))
                Cap(outline, last, arriving, width, Which(last, finishes, ends.EndCap, ends.DashCap));
        }
        while (measure.NextContour());

        return outline;
    }

    /// <summary>The path broken into its dashes — the path itself where it has none.</summary>
    private static SKPath Dashed(SKPath path, float width, double[]? dashes, double offset)
    {
        if (dashes is not { Length: > 0 }) return new SKPath(path);

        var intervals = new float[dashes.Length % 2 == 0 ? dashes.Length : dashes.Length * 2];
        for (var at = 0; at < intervals.Length; at++) intervals[at] = (float)Math.Max(1e-4, dashes[at % dashes.Length] * width);

        using var dash = SKPathEffect.CreateDash(intervals, (float)(offset * width));
        using var paint = new SKPaint { Style = SKPaintStyle.Stroke, StrokeWidth = 0, PathEffect = dash };

        // GetFillPath answers whether what it made is to be filled rather than drawn as a hairline — false here, for a hairline's dashes —
        // not whether it made anything; the dashes are in what it made either way.
        var dashed = new SKPath();
        paint.GetFillPath(path, dashed);
        if (dashed.IsEmpty) dashed.AddPath(path);

        return dashed;
    }

    /// <summary>Where each open figure of the path starts, and where each ends.</summary>
    private static (List<SKPoint> Starts, List<SKPoint> Finishes) Ends(SKPath path)
    {
        var (starts, finishes) = (new List<SKPoint>(), new List<SKPoint>());

        using var measure = new SKPathMeasure(path, false);
        do
        {
            if (measure.Length <= 0 || measure.IsClosed) continue;

            if (measure.GetPosition(0, out var start)) starts.Add(start);
            if (measure.GetPosition(measure.Length, out var finish)) finishes.Add(finish);
        }
        while (measure.NextContour());

        return (starts, finishes);
    }

    /// <summary>A figure's own cap at an end that is one of its figures' ends, and the dash cap at an end a dash made.</summary>
    private static StrokeCap Which(SKPoint end, List<SKPoint> figureEnds, StrokeCap own, StrokeCap dash) =>
        figureEnds.Exists(point => Math.Abs(point.X - end.X) <= Near && Math.Abs(point.Y - end.Y) <= Near) ? own : dash;

    /// <summary>Adds <paramref name="cap"/> at <paramref name="at"/>, reaching out along <paramref name="outward"/>.</summary>
    private static void Cap(SKPath into, SKPoint at, SKPoint outward, float width, StrokeCap cap)
    {
        var length = MathF.Sqrt((outward.X * outward.X) + (outward.Y * outward.Y));
        if (length <= 0) return;

        var half = width / 2;
        var along = new SKPoint(outward.X / length * half, outward.Y / length * half);
        var across = new SKPoint(-along.Y, along.X);

        switch (cap)
        {
            case StrokeCap.Round:
                into.AddCircle(at.X, at.Y, half);
                break;

            case StrokeCap.Square:
                into.MoveTo(at + across);
                into.LineTo(at + across + along);
                into.LineTo(at - across + along);
                into.LineTo(at - across);
                into.Close();
                break;

            case StrokeCap.Triangle:
                into.MoveTo(at + across);
                into.LineTo(at + along);
                into.LineTo(at - across);
                into.Close();
                break;
        }
    }
}
