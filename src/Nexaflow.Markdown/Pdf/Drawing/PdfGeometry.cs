using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Drawing;

/// <summary>The arithmetic of page space — points, origin top left, y down — and the way into it from a PDF's own y-up spaces.</summary>
public static class PdfGeometry
{
    /// <summary>The bounds of something that paints all it is allowed to: a shading with no box of its own.</summary>
    public static LayoutRect Everywhere { get; } = new(-1e7, -1e7, 2e7, 2e7);

    /// <summary>The square a picture is drawn into, before its placement.</summary>
    public static PdfContour UnitSquare { get; } = Square();

    /// <summary>
    /// From a PDF's y-up space whose visible area is <paramref name="height"/> points tall, to page space: the same points with
    /// the y axis turned over.
    /// </summary>
    public static LayoutMatrix Flip(double height) => new(1, 0, 0, -1, 0, height);

    /// <summary>The most <paramref name="m"/> lengthens anything — the larger of its two axis scales. A stroke drawn through it is at most this much wider.</summary>
    public static double LargestScale(LayoutMatrix m) =>
        Math.Max(Math.Sqrt((m.M11 * m.M11) + (m.M12 * m.M12)), Math.Sqrt((m.M21 * m.M21) + (m.M22 * m.M22)));

    /// <summary>The average of <paramref name="m"/>'s two axis scales — what a uniform length becomes through it.</summary>
    public static double MeanScale(LayoutMatrix m) => Math.Sqrt(Math.Abs(m.Determinant));

    /// <summary>Whether <paramref name="m"/> scales every direction alike, so a stroke keeps its shape through it.</summary>
    public static bool IsUniform(LayoutMatrix m)
    {
        var x = (m.M11 * m.M11) + (m.M12 * m.M12);
        var y = (m.M21 * m.M21) + (m.M22 * m.M22);
        var skew = (m.M11 * m.M21) + (m.M12 * m.M22);
        var size = Math.Max(x, y);

        return size == 0 || (Math.Abs(x - y) <= size * 1e-6 && Math.Abs(skew) <= size * 1e-6);
    }

    /// <summary>The bounds of <paramref name="box"/> once <paramref name="through"/> has moved its corners.</summary>
    public static LayoutRect Transform(LayoutRect box, LayoutMatrix through) => box.IsEmpty ? box : LayoutRect.Transform(box, through);

    private static PdfContour Square()
    {
        var writer = new PdfContour.Writer();
        writer.Rectangle(0, 0, 1, 1);

        return writer.Take();
    }
}
