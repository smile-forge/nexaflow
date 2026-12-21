namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// Triangles shaded between the colours of their corners, one after another under one clip — a mesh a metafile shades a surface with,
/// often thousands of them — shaded a pixel at a time into one picture, as GDI shades them: each pixel the corners' colours weighed by how
/// near it lies to each. Drawn as marks, a mesh would be thousands of them, and their edges would show where antialiasing meets.
/// </summary>
internal sealed class GdiShading(LayoutShape? clip)
{
    /// <summary>How many pixels a unit of the picture is shaded at: as fine as the picture is painted.</summary>
    private const double Fineness = 2;

    /// <summary>The widest or tallest the shading is, in pixels, whatever it covers.</summary>
    private const int Largest = 4096;

    private readonly List<(LayoutPoint A, LayoutPoint B, LayoutPoint C, LayoutColor AColour, LayoutColor BColour, LayoutColor CColour)> _triangles = [];

    /// <summary>The clip the triangles are cut to.</summary>
    public LayoutShape? Clip { get; } = clip;

    /// <summary>A triangle, its corners in the picture's units, and their colours.</summary>
    public void Add(LayoutPoint a, LayoutColor aColour, LayoutPoint b, LayoutColor bColour, LayoutPoint c, LayoutColor cColour) =>
        _triangles.Add((a, b, c, aColour, bColour, cColour));

    /// <summary>The triangles shaded, and the rectangle of the picture the pixels cover; null where they cover nothing.</summary>
    public (LayoutPixels Pixels, LayoutRect Box)? Shaded()
    {
        if (_triangles.Count == 0) return null;

        var points = _triangles.SelectMany(triangle => new[] { triangle.A, triangle.B, triangle.C }).ToList();
        var (left, top) = (points.Min(point => point.X), points.Min(point => point.Y));
        var (right, bottom) = (points.Max(point => point.X), points.Max(point => point.Y));

        // No further than the clip lets anything show: a mesh is often shaded well past the outline it fills.
        if (Clip?.Bounds is { } shown)
            (left, top, right, bottom) = (Math.Max(left, shown.X), Math.Max(top, shown.Y), Math.Min(right, shown.X + shown.Width), Math.Min(bottom, shown.Y + shown.Height));
        if (right - left <= 0 || bottom - top <= 0) return null;

        var scale = Math.Min(Fineness, Largest / Math.Max(right - left, bottom - top));
        var across = Math.Max(1, (int)Math.Ceiling((right - left) * scale));
        var down = Math.Max(1, (int)Math.Ceiling((bottom - top) * scale));
        var bytes = new byte[across * down * 4];

        (double X, double Y) Grid(LayoutPoint point) => ((point.X - left) * scale, (point.Y - top) * scale);
        foreach (var (a, b, c, aColour, bColour, cColour) in _triangles)
        {
            var (pa, pb, pc) = (Grid(a), Grid(b), Grid(c));
            var area = ((pb.X - pa.X) * (pc.Y - pa.Y)) - ((pb.Y - pa.Y) * (pc.X - pa.X));
            if (Math.Abs(area) < 1e-12) continue;

            var (fromY, toY) = (Math.Max(0, (int)Math.Floor(Math.Min(pa.Y, Math.Min(pb.Y, pc.Y)))), Math.Min(down - 1, (int)Math.Ceiling(Math.Max(pa.Y, Math.Max(pb.Y, pc.Y)))));
            for (var y = fromY; y <= toY; y++)
            {
                // Only the row's pixels the triangle crosses — between where its edges cross the row's middle, a pixel either side — are weighed.
                var middle = y + 0.5;
                var (spanFrom, spanTo) = (double.PositiveInfinity, double.NegativeInfinity);
                foreach (var (from, to) in new[] { (pa, pb), (pb, pc), (pc, pa) })
                {
                    if (middle < Math.Min(from.Y, to.Y) || middle > Math.Max(from.Y, to.Y)) continue;

                    var (near, far) = from.Y == to.Y
                        ? (Math.Min(from.X, to.X), Math.Max(from.X, to.X))
                        : (from.X + ((middle - from.Y) * (to.X - from.X) / (to.Y - from.Y)), double.NaN);
                    if (double.IsNaN(far)) far = near;
                    (spanFrom, spanTo) = (Math.Min(spanFrom, near), Math.Max(spanTo, far));
                }

                if (spanFrom > spanTo) continue;

                var fromX = (int)Math.Max(0, Math.Floor(Math.Max(spanFrom, -2)) - 1);
                var toX = (int)Math.Min(across - 1, Math.Ceiling(Math.Min(spanTo, across + 2)) + 1);
                for (var x = fromX; x <= toX; x++)
                {
                    var px = x + 0.5;

                    // How much of each corner a pixel takes: its share of the triangle's area opposite that corner.
                    var weightA = (((pb.X - px) * (pc.Y - middle)) - ((pb.Y - middle) * (pc.X - px))) / area;
                    var weightB = (((pc.X - px) * (pa.Y - middle)) - ((pc.Y - middle) * (pa.X - px))) / area;
                    var weightC = 1 - weightA - weightB;
                    if (weightA < -1e-4 || weightB < -1e-4 || weightC < -1e-4) continue;

                    byte Mix(byte first, byte second, byte third) =>
                        (byte)Math.Clamp(Math.Round((first * weightA) + (second * weightB) + (third * weightC)), 0, 255);

                    var at = ((y * across) + x) * 4;
                    bytes[at] = Mix(aColour.B, bColour.B, cColour.B);
                    bytes[at + 1] = Mix(aColour.G, bColour.G, cColour.G);
                    bytes[at + 2] = Mix(aColour.R, bColour.R, cColour.R);
                    bytes[at + 3] = 255;
                }
            }
        }

        return (new LayoutPixels(bytes, across, down, LayoutPixelFormat.Pbgra32), new LayoutRect(left, top, across / scale, down / scale));
    }
}
