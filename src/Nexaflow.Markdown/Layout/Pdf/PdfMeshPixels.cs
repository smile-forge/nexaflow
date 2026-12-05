using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Layout.Pdf;

/// <summary>
/// A mesh shading's triangles painted into pixels, each pixel's colour blended between its triangle's corners — what no medium draws
/// as a shape, and what flat-coloured triangles side by side would leave hairline seams between. Pixels no triangle covers stay
/// clear, so what lies beneath shows through.
/// </summary>
internal static class PdfMeshPixels
{
    /// <summary>
    /// <paramref name="mesh"/> placed through <paramref name="toPixels"/> — from the shading's space to pixels of a picture
    /// <paramref name="width"/> by <paramref name="height"/> — at <paramref name="opacity"/>; null for a picture of no pixels.
    /// </summary>
    public static LayoutPixels? Paint(PdfTriangles mesh, LayoutMatrix toPixels, int width, int height, double opacity)
    {
        if (width <= 0 || height <= 0 || !toPixels.HasInverse) return null;

        var bytes = new byte[width * height * 4];
        var alpha = Math.Clamp(opacity, 0, 1);

        // The picture brought back into the shading's space, so a triangle wholly outside it is passed over unplaced.
        var shown = PdfGeometry.Transform(new LayoutRect(0, 0, width, height), toPixels.Inverted());
        Span<LayoutPoint> at = stackalloc LayoutPoint[3];

        for (var t = 0; t + 2 < mesh.Triangles.Count; t += 3)
        {
            var (a, b, c) = (mesh.Corners[mesh.Triangles[t]], mesh.Corners[mesh.Triangles[t + 1]], mesh.Corners[mesh.Triangles[t + 2]]);

            if (Math.Max(a.At.X, Math.Max(b.At.X, c.At.X)) < shown.Left || Math.Min(a.At.X, Math.Min(b.At.X, c.At.X)) > shown.Right
                || Math.Max(a.At.Y, Math.Max(b.At.Y, c.At.Y)) < shown.Top || Math.Min(a.At.Y, Math.Min(b.At.Y, c.At.Y)) > shown.Bottom)
                continue;

            (at[0], at[1], at[2]) = (toPixels.Transform(a.At), toPixels.Transform(b.At), toPixels.Transform(c.At));

            var area = Edge(at[0], at[1], at[2]);
            if (Math.Abs(area) < 1e-9) continue;

            var left = Math.Max(0, (int)Math.Floor(Math.Min(at[0].X, Math.Min(at[1].X, at[2].X))));
            var right = Math.Min(width - 1, (int)Math.Ceiling(Math.Max(at[0].X, Math.Max(at[1].X, at[2].X))));
            var top = Math.Max(0, (int)Math.Floor(Math.Min(at[0].Y, Math.Min(at[1].Y, at[2].Y))));
            var bottom = Math.Min(height - 1, (int)Math.Ceiling(Math.Max(at[0].Y, Math.Max(at[1].Y, at[2].Y))));

            for (var y = top; y <= bottom; y++)
                for (var x = left; x <= right; x++)
                {
                    // Each corner's weight is the share of the triangle the pixel's centre makes with the other two; a centre on a
                    // shared edge belongs to both triangles, so neither leaves a gap.
                    var centre = new LayoutPoint(x + 0.5, y + 0.5);
                    var w0 = Edge(at[1], at[2], centre) / area;
                    var w1 = Edge(at[2], at[0], centre) / area;
                    var w2 = 1 - w0 - w1;
                    const double edge = -1e-6;
                    if (w0 < edge || w1 < edge || w2 < edge) continue;

                    Put(bytes, ((y * width) + x) * 4, (a.Colour, b.Colour, c.Colour), w0, w1, w2, alpha);
                }
        }

        return new LayoutPixels(bytes, width, height, LayoutPixelFormat.Pbgra32);
    }

    private static double Edge(LayoutPoint a, LayoutPoint b, LayoutPoint c) => ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));

    /// <summary>The colour at the weights given of a triangle's corners, premultiplied by how much of it shows.</summary>
    private static void Put(byte[] into, int at, (LayoutColor A, LayoutColor B, LayoutColor C) corners, double w0, double w1, double w2, double opacity)
    {
        var shows = Math.Clamp(((w0 * corners.A.A) + (w1 * corners.B.A) + (w2 * corners.C.A)) / 255 * opacity, 0, 1);

        into[at] = Level((w0 * corners.A.B) + (w1 * corners.B.B) + (w2 * corners.C.B), shows);
        into[at + 1] = Level((w0 * corners.A.G) + (w1 * corners.B.G) + (w2 * corners.C.G), shows);
        into[at + 2] = Level((w0 * corners.A.R) + (w1 * corners.B.R) + (w2 * corners.C.R), shows);
        into[at + 3] = (byte)Math.Round(shows * 255);

        static byte Level(double level, double shows) => (byte)Math.Clamp(Math.Round(level * shows), 0, 255);
    }
}
