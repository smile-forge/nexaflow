using static Nexaflow.Fonts.SfntBytes;

namespace Nexaflow.Fonts;

/// <summary>
/// A face's TrueType glyphs: each glyph's place in the <c>glyf</c> table, as the <c>loca</c> table gives it, the box its outline reaches,
/// and its outline — a simple glyph's contours of on- and off-curve points, or a composite's glyphs placed, scaled and turned, or matched
/// point to point. A glyph whose bytes the tables do not hold answers nothing rather than anything wrong.
/// </summary>
public sealed class TrueTypeGlyphs
{
    /// <summary>How deeply composites may nest — deeper is a loop, or a font built to hang whoever reads it.</summary>
    private const int MaxDepth = 16;

    // A composite component's flags.
    private const int ArgumentsAreWords = 0x0001;
    private const int ArgumentsAreOffsets = 0x0002;
    private const int HasScale = 0x0008;
    private const int MoreComponents = 0x0020;
    private const int HasXYScale = 0x0040;
    private const int HasTwoByTwo = 0x0080;
    private const int ScaledComponentOffset = 0x0800;
    private const int UnscaledComponentOffset = 0x1000;

    // A simple glyph's point flags.
    private const int OnCurve = 0x01;
    private const int XIsByte = 0x02;
    private const int YIsByte = 0x04;
    private const int Repeat = 0x08;
    private const int XSameOrPositive = 0x10;
    private const int YSameOrPositive = 0x20;

    private readonly ReadOnlyMemory<byte> _loca;
    private readonly ReadOnlyMemory<byte> _glyf;
    private readonly bool _longLocations;

    private TrueTypeGlyphs(ReadOnlyMemory<byte> loca, ReadOnlyMemory<byte> glyf, bool longLocations) =>
        (_loca, _glyf, _longLocations) = (loca, glyf, longLocations);

    /// <summary>
    /// The glyphs of <paramref name="glyf"/>, located by <paramref name="loca"/> in the offsets <c>head</c> says it holds
    /// (<see cref="HeadFields.LongLocations"/>); null where either table is missing, as in a face drawn by CFF outlines.
    /// </summary>
    public static TrueTypeGlyphs? Read(ReadOnlyMemory<byte> loca, ReadOnlyMemory<byte> glyf, bool longLocations) =>
        loca.IsEmpty || glyf.IsEmpty ? null : new TrueTypeGlyphs(loca, glyf, longLocations);

    /// <summary>The box <paramref name="glyph"/>'s outline reaches — none for a glyph drawing nothing — or null where its bytes are not there.</summary>
    public GlyphBounds? Bounds(ushort glyph)
    {
        var (from, to) = Located(glyph);
        if (to <= from) return new GlyphBounds(0, 0, 0, 0);

        var glyf = _glyf.Span;
        if (from + 10 > glyf.Length) return null;

        return new GlyphBounds(I16(glyf, from + 2), I16(glyf, from + 4), I16(glyf, from + 6), I16(glyf, from + 8));
    }

    /// <summary>
    /// <paramref name="glyph"/>'s outline, each point of the font's carried through <paramref name="place"/>; none for a glyph drawing nothing,
    /// or one whose bytes do not read as a glyph.
    /// </summary>
    public GlyphContour[] Contours(ushort glyph, Func<double, double, OutlinePoint> place)
    {
        var points = new List<Point>();
        var ends = new List<int>();
        if (!Gather(glyph, 0, points, ends)) return [];

        var sink = new ContourSink(place);
        var start = 0;
        foreach (var end in ends)
        {
            Trace(points, start, end, sink);
            start = end + 1;
        }
        return sink.Contours();
    }

    /// <summary>A point of a glyph, in the font's units, and whether its outline passes through it.</summary>
    private readonly record struct Point(double X, double Y, bool OnCurve);

    /// <summary>
    /// Appends <paramref name="glyph"/>'s points, in its own space, and where each of its contours ends; false where its bytes do not read
    /// as a glyph.
    /// </summary>
    private bool Gather(ushort glyph, int depth, List<Point> points, List<int> ends)
    {
        if (depth > MaxDepth) return false;

        var (from, to) = Located(glyph);
        if (to <= from) return true;

        var glyf = _glyf.Span;
        if (from < 0 || to > glyf.Length || to - from < 10) return false;

        var bytes = glyf[from..to];
        int contours = I16(bytes, 0);
        return contours >= 0 ? GatherSimple(bytes, contours, points, ends) : GatherComposite(bytes, depth, points, ends);
    }

    private static bool GatherSimple(ReadOnlySpan<byte> bytes, int contours, List<Point> points, List<int> ends)
    {
        if (contours == 0) return true;

        var at = 10;
        if (at + 2 * contours + 2 > bytes.Length) return false;

        var first = points.Count;
        var lastEnd = -1;
        for (var contour = 0; contour < contours; contour++)
        {
            var end = U16(bytes, at + 2 * contour);
            if (end < lastEnd) return false;
            lastEnd = end;
        }

        var count = lastEnd + 1;
        at += 2 * contours;
        at += 2 + U16(bytes, at);
        if (at > bytes.Length) return false;

        var flags = new byte[count];
        for (var point = 0; point < count;)
        {
            if (at >= bytes.Length) return false;
            var flag = bytes[at++];
            flags[point++] = flag;
            if ((flag & Repeat) == 0) continue;

            if (at >= bytes.Length) return false;
            for (var repeat = bytes[at++]; repeat > 0 && point < count; repeat--) flags[point++] = flag;
        }

        var xs = new int[count];
        if (!Coordinates(bytes, ref at, flags, XIsByte, XSameOrPositive, xs)) return false;
        var ys = new int[count];
        if (!Coordinates(bytes, ref at, flags, YIsByte, YSameOrPositive, ys)) return false;

        for (var point = 0; point < count; point++) points.Add(new Point(xs[point], ys[point], (flags[point] & OnCurve) != 0));
        for (var contour = 0; contour < contours; contour++) ends.Add(first + U16(bytes, 10 + 2 * contour));
        return true;
    }

    /// <summary>Reads one axis of a simple glyph's points, each a step from the last, into where each point stands.</summary>
    private static bool Coordinates(ReadOnlySpan<byte> bytes, ref int at, byte[] flags, int isByte, int sameOrPositive, int[] into)
    {
        var value = 0;
        for (var point = 0; point < flags.Length; point++)
        {
            var flag = flags[point];
            if ((flag & isByte) != 0)
            {
                if (at >= bytes.Length) return false;
                var step = bytes[at++];
                value += (flag & sameOrPositive) != 0 ? step : -step;
            }
            else if ((flag & sameOrPositive) == 0)
            {
                if (at + 2 > bytes.Length) return false;
                value += I16(bytes, at);
                at += 2;
            }
            into[point] = value;
        }
        return true;
    }

    private bool GatherComposite(ReadOnlySpan<byte> bytes, int depth, List<Point> points, List<int> ends)
    {
        var at = 10;
        int flags;
        do
        {
            if (at + 4 > bytes.Length) return false;
            flags = U16(bytes, at);
            var component = (ushort)U16(bytes, at + 2);
            at += 4;

            int first, second;
            if ((flags & ArgumentsAreWords) != 0)
            {
                if (at + 4 > bytes.Length) return false;
                (first, second) = (flags & ArgumentsAreOffsets) != 0 ? (I16(bytes, at), I16(bytes, at + 2)) : (U16(bytes, at), U16(bytes, at + 2));
                at += 4;
            }
            else
            {
                if (at + 2 > bytes.Length) return false;
                (first, second) = (flags & ArgumentsAreOffsets) != 0 ? ((int)(sbyte)bytes[at], (int)(sbyte)bytes[at + 1]) : ((int)bytes[at], (int)bytes[at + 1]);
                at += 2;
            }

            double a = 1, b = 0, c = 0, d = 1;
            if ((flags & HasScale) != 0)
            {
                if (at + 2 > bytes.Length) return false;
                a = d = F2Dot14(bytes, at);
                at += 2;
            }
            else if ((flags & HasXYScale) != 0)
            {
                if (at + 4 > bytes.Length) return false;
                (a, d) = (F2Dot14(bytes, at), F2Dot14(bytes, at + 2));
                at += 4;
            }
            else if ((flags & HasTwoByTwo) != 0)
            {
                if (at + 8 > bytes.Length) return false;
                (a, b, c, d) = (F2Dot14(bytes, at), F2Dot14(bytes, at + 2), F2Dot14(bytes, at + 4), F2Dot14(bytes, at + 6));
                at += 8;
            }

            var componentPoints = new List<Point>();
            var componentEnds = new List<int>();
            if (!Gather(component, depth + 1, componentPoints, componentEnds)) return false;

            for (var point = 0; point < componentPoints.Count; point++)
            {
                var p = componentPoints[point];
                componentPoints[point] = p with { X = (a * p.X) + (c * p.Y), Y = (b * p.X) + (d * p.Y) };
            }

            double dx, dy;
            if ((flags & ArgumentsAreOffsets) != 0)
            {
                (dx, dy) = (first, second);
                if ((flags & ScaledComponentOffset) != 0 && (flags & UnscaledComponentOffset) == 0)
                    (dx, dy) = ((a * dx) + (c * dy), (b * dx) + (d * dy));
            }
            else
            {
                // Point matching: the component's point `second` lands on the point `first` placed so far.
                if (first >= points.Count || second >= componentPoints.Count) return false;
                (dx, dy) = (points[first].X - componentPoints[second].X, points[first].Y - componentPoints[second].Y);
            }

            var offset = points.Count;
            foreach (var p in componentPoints) points.Add(p with { X = p.X + dx, Y = p.Y + dy });
            foreach (var end in componentEnds) ends.Add(offset + end);
        }
        while ((flags & MoreComponents) != 0);

        return true;
    }

    /// <summary>
    /// One contour of points traced as lines and quadratic curves: an off-curve point between two others is a control point, and two
    /// off-curve points in a row imply an on-curve point midway between them. A contour with no on-curve point starts midway between its
    /// last point and its first.
    /// </summary>
    private static void Trace(List<Point> points, int from, int to, ContourSink sink)
    {
        var count = to - from + 1;
        if (count < 2) return;

        var first = points[from];
        var last = points[to];
        Point start;
        int skip, take;
        if (first.OnCurve) (start, skip, take) = (first, 1, count - 1);
        else if (last.OnCurve) (start, skip, take) = (last, 0, count - 1);
        else (start, skip, take) = (Midway(last, first), 0, count);

        sink.MoveTo(start.X, start.Y);
        Point? control = null;
        for (var index = 0; index < take; index++)
        {
            var point = points[from + skip + index];
            if (point.OnCurve)
            {
                if (control is { } before) sink.QuadraticTo(before.X, before.Y, point.X, point.Y);
                else sink.LineTo(point.X, point.Y);
                control = null;
            }
            else
            {
                if (control is { } before)
                {
                    var midway = Midway(before, point);
                    sink.QuadraticTo(before.X, before.Y, midway.X, midway.Y);
                }
                control = point;
            }
        }

        if (control is { } closing) sink.QuadraticTo(closing.X, closing.Y, start.X, start.Y);
        sink.Close();
    }

    private static Point Midway(Point from, Point to) => new((from.X + to.X) / 2, (from.Y + to.Y) / 2, true);

    private static double F2Dot14(ReadOnlySpan<byte> bytes, int at) => I16(bytes, at) / 16384.0;

    /// <summary>Where <paramref name="glyph"/>'s bytes start and end in the <c>glyf</c> table; an empty range for a glyph drawing nothing.</summary>
    private (int From, int To) Located(ushort glyph)
    {
        var loca = _loca.Span;
        if (_longLocations)
            return ((int)Math.Min(U32OrZero(loca, 4 * glyph), int.MaxValue), (int)Math.Min(U32OrZero(loca, (4 * glyph) + 4), int.MaxValue));

        return (2 * U16OrZero(loca, 2 * glyph), 2 * U16OrZero(loca, (2 * glyph) + 2));
    }
}
