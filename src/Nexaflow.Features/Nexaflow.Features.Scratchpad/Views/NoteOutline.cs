using Avalonia;
using Avalonia.Media;

namespace Nexaflow.Features.Scratchpad.Views;

/// <summary>
/// The outline a note's paper is cut to, by its shape: square, rounded, rounded on one diagonal (top-left and bottom-right), or a speech
/// bubble — a rounded body with a tail bolted on below it. The body is always the note's whole box, so a bubble keeps the same text area
/// and resizes like any other note; the tail hangs outside it.
/// </summary>
public static class NoteOutline
{
    private const double Round = 14, Diagonal = 22;

    /// <summary>The body of a note <paramref name="width"/>×<paramref name="height"/> of <paramref name="shape"/>; null for an empty box.</summary>
    public static Geometry? Body(string? shape, double width, double height)
    {
        if (width <= 0 || height <= 0) return null;

        return shape switch
        {
            "Rounded" or "SpeechBubble" => Corners(width, height, Round, Round, Round, Round),
            "DiagonalsRounded"          => Corners(width, height, Diagonal, 0, Diagonal, 0),
            _                           => new RectangleGeometry(new Rect(0, 0, width, height)),
        };
    }

    /// <summary>
    /// A speech bubble's tail: a triangle leaning left off the bottom edge, reaching a few pixels up into the body so no seam shows where
    /// the two meet (the body is drawn over it). Null for any other shape.
    /// </summary>
    public static Geometry? Tail(string? shape, double width, double height)
    {
        if (shape != "SpeechBubble" || width <= 0 || height <= 0) return null;

        var depth = Math.Min(20, height * 0.14);
        const double overlap = 3;

        var tail = new StreamGeometry();
        using (var pen = tail.Open())
        {
            pen.BeginFigure(new Point(width * 0.30, height - overlap), isFilled: true);
            pen.LineTo(new Point(width * 0.42, height - overlap));
            pen.LineTo(new Point(width * 0.22, height + depth));
            pen.EndFigure(isClosed: true);
        }
        return tail;
    }

    /// <summary>A box with each corner rounded by its own radius — top-left, top-right, bottom-right, bottom-left — none more than half a side.</summary>
    private static Geometry Corners(double width, double height, double topLeft, double topRight, double bottomRight, double bottomLeft)
    {
        var most = Math.Min(width, height) / 2;
        (topLeft, topRight, bottomRight, bottomLeft) =
            (Math.Min(topLeft, most), Math.Min(topRight, most), Math.Min(bottomRight, most), Math.Min(bottomLeft, most));

        var outline = new StreamGeometry();
        using (var pen = outline.Open())
        {
            pen.BeginFigure(new Point(topLeft, 0), isFilled: true);
            pen.LineTo(new Point(width - topRight, 0));
            Turn(pen, new Point(width, topRight), topRight);
            pen.LineTo(new Point(width, height - bottomRight));
            Turn(pen, new Point(width - bottomRight, height), bottomRight);
            pen.LineTo(new Point(bottomLeft, height));
            Turn(pen, new Point(0, height - bottomLeft), bottomLeft);
            pen.LineTo(new Point(0, topLeft));
            Turn(pen, new Point(topLeft, 0), topLeft);
            pen.EndFigure(isClosed: true);
        }
        return outline;
    }

    /// <summary>A quarter turn to <paramref name="to"/>, clockwise; a sharp corner where <paramref name="radius"/> is nothing.</summary>
    private static void Turn(StreamGeometryContext pen, Point to, double radius)
    {
        if (radius > 0) pen.ArcTo(to, new Size(radius, radius), 0, isLargeArc: false, SweepDirection.Clockwise);
    }
}
