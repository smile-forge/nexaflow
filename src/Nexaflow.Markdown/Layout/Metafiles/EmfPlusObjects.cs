using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>Something an EMF+ metafile makes and draws with by its number: a brush, a pen, a path, a region, a picture, a font, a format.</summary>
internal abstract record PlusObject;

/// <summary>What an EMF+ metafile makes that draws nothing here — image attributes, a custom cap kept with no use — kept so its number is taken.</summary>
internal sealed record PlusKept : PlusObject
{
    public static PlusKept Instance { get; } = new();
}

internal abstract record PlusBrush : PlusObject;

internal sealed record PlusSolid(LayoutColor Colour) : PlusBrush;

internal sealed record PlusHatch(int Style, LayoutColor Fore, LayoutColor Back) : PlusBrush;

/// <summary>A gradient across a rectangle, left to right before its transform turns it, through the colours its stops give.</summary>
internal sealed record PlusLinear(LayoutRect Box, IReadOnlyList<(LayoutColor Color, double At)> Stops, LayoutMatrix Transform) : PlusBrush;

/// <summary>A gradient from a centre out to a boundary, drawn as one from the centre out to the ellipse round the boundary.</summary>
internal sealed record PlusPathGradient(LayoutPoint Centre, LayoutRect Around, IReadOnlyList<(LayoutColor Color, double At)> Stops, LayoutMatrix Transform)
    : PlusBrush;

internal sealed record PlusTexture(PlusImage Image, LayoutMatrix Transform) : PlusBrush;

/// <summary>A path's figures, in the metafile's world units: each its points and what each does — begins it, a line to, a bézier to — and whether it closes.</summary>
internal sealed record PlusPath(IReadOnlyList<PlusFigure> Figures, bool Winding) : PlusObject;

internal sealed record PlusFigure(IReadOnlyList<LayoutPoint> Points, IReadOnlyList<bool> Curves, bool Closed);

/// <summary>A region as a tree of rectangles and paths combined, or everything, or nothing.</summary>
internal sealed record PlusRegion(PlusRegionNode Root) : PlusObject;

internal abstract record PlusRegionNode;

internal sealed record PlusRegionBox(LayoutRect Box) : PlusRegionNode;

internal sealed record PlusRegionPath(PlusPath Path) : PlusRegionNode;

internal sealed record PlusRegionEverything(bool Empty) : PlusRegionNode;

/// <summary>Two regions combined: 1 and, 2 or, 3 exclusive or, 4 the first less the second, 5 the second less the first.</summary>
internal sealed record PlusRegionCombined(int Combine, PlusRegionNode Left, PlusRegionNode Right) : PlusRegionNode;

/// <summary>
/// A picture: pixels or a codec's file, so many across and down; or a metafile, laid, so many of its own pixels across and down —
/// <paramref name="LaidToPixels"/> carrying what it was laid as to them.
/// </summary>
internal sealed record PlusImage(LayoutPicture? Picture, (LayoutTree Tree, double Width, double Height)? Laid, double Across, double Down,
                                 LayoutMatrix LaidToPixels) : PlusObject;

internal sealed record PlusFont(double Size, int Unit, int Style, string Family) : PlusObject;

internal sealed record PlusFormat(int Flags, int Align, int LineAlign, double Leading, double Trailing) : PlusObject
{
    public const int NoWrap = 0x1000, NoClip = 0x4000;

    /// <summary>The format words are set in where none is named: at the start of the line and of the box, a sixth of an em in from either side.</summary>
    public static PlusFormat Usual { get; } = new(0, 0, 0, 1 / 6.0, 1 / 6.0);
}

/// <summary>A cap a pen draws at an end: an arrow so wide and deep in the pen's widths, filled or outlined; or the outlines it is drawn as.</summary>
internal sealed record PlusCap(double Width, double Height, bool Filled, PlusPath? Fill, PlusPath? Line, double Inset) : PlusObject;

/// <summary>
/// A pen: its width — in its unit, nought for a device pixel — its brush, ends and corners, its dashes, the stripes a compound one is drawn
/// as, and the caps drawn at its ends.
/// </summary>
internal sealed record PlusPen(double Width, int Unit, LayoutMatrix Transform, StrokeCap Start, StrokeCap End, StrokeJoin Join, double MiterLimit,
                               double[] Dashes, StrokeCap DashCap, double DashOffset, double[] Compound, PlusCap? StartCap, PlusCap? EndCap,
                               PlusBrush Brush) : PlusObject;

/// <summary>EMF+ objects read from their bytes, as the metafile writes them.</summary>
internal static class PlusObjects
{
    private const int BrushKind = 1, PenKind = 2, PathKind = 3, RegionKind = 4, ImageKind = 5, FontKind = 6, FormatKind = 7, CapKind = 9;

    public static LayoutColor Argb(uint argb) => new((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    public static PlusObject? Read(ILayoutMedium medium, MetafileBytes bytes, int kind, int at, int length) => kind switch
    {
        BrushKind => Brush(medium, bytes, at, length),
        PenKind => Pen(medium, bytes, at, length),
        PathKind => Path(bytes, at, length, out _),
        RegionKind => Region(bytes, at, length),
        ImageKind => Image(medium, bytes, at, length),
        FontKind => new PlusFont(bytes.F32(at + 4), (int)bytes.U32(at + 8), bytes.I32(at + 12), bytes.Utf16(at + 24, bytes.I32(at + 20))),
        FormatKind => new PlusFormat(bytes.I32(at + 4), bytes.I32(at + 12), bytes.I32(at + 16), bytes.F32(at + 36), bytes.F32(at + 40)),
        CapKind => Cap(bytes, at, length),
        _ => PlusKept.Instance,
    };

    // ── Brushes ─────────────────────────────────────────────────────────────

    public static PlusBrush? Brush(ILayoutMedium medium, MetafileBytes bytes, int at, int length) => bytes.U32(at + 4) switch
    {
        0 => new PlusSolid(Argb(bytes.U32(at + 8))),
        1 => new PlusHatch(bytes.I32(at + 8), Argb(bytes.U32(at + 12)), Argb(bytes.U32(at + 16))),
        2 => Texture(medium, bytes, at + 8, length - 8),
        3 => PathGradient(bytes, at + 8, length - 8),
        4 => Linear(bytes, at + 8),
        _ => null,
    };

    /// <summary>A linear gradient: its flags, how it wraps, its rectangle, its two colours — then its transform, its preset colours or its blend, as the flags say.</summary>
    private static PlusLinear Linear(MetafileBytes bytes, int at)
    {
        var flags = bytes.U32(at);
        var box = new LayoutRect(bytes.F32(at + 8), bytes.F32(at + 12), bytes.F32(at + 16), bytes.F32(at + 20));
        var (start, end) = (Argb(bytes.U32(at + 24)), Argb(bytes.U32(at + 28)));
        var next = at + 40;
        var transform = LayoutMatrix.Identity;
        if ((flags & 0x02) != 0)
        {
            transform = Matrix(bytes, next);
            next += 24;
        }

        return new PlusLinear(box, Stops(bytes, flags, next, start, end), transform);
    }

    /// <summary>The colours along a gradient: its preset colours, its horizontal blend between its two, or just the two.</summary>
    private static List<(LayoutColor Color, double At)> Stops(MetafileBytes bytes, uint flags, int at, LayoutColor start, LayoutColor end)
    {
        var stops = new List<(LayoutColor Color, double At)>();
        if ((flags & 0x04) != 0)
        {
            var count = Math.Clamp(bytes.I32(at), 0, 256);
            for (var index = 0; index < count; index++)
                stops.Add((Argb(bytes.U32(at + 4 + (count * 4) + (index * 4))), bytes.F32(at + 4 + (index * 4))));
        }
        else if ((flags & 0x08) != 0)
        {
            var count = Math.Clamp(bytes.I32(at), 0, 256);
            for (var index = 0; index < count; index++)
            {
                var factor = Math.Clamp(bytes.F32(at + 4 + (count * 4) + (index * 4)), 0, 1);
                stops.Add((Mixed(start, end, factor), bytes.F32(at + 4 + (index * 4))));
            }
        }

        if (stops.Count == 0) stops.AddRange([(start, 0), (end, 1)]);
        return stops;
    }

    private static LayoutColor Mixed(LayoutColor a, LayoutColor b, double by)
    {
        byte Mix(byte x, byte y) => (byte)Math.Round(x + ((y - x) * by));
        return new LayoutColor(Mix(a.A, b.A), Mix(a.R, b.R), Mix(a.G, b.G), Mix(a.B, b.B));
    }

    /// <summary>A path gradient: its flags, how it wraps, its centre's colour and place, the colours round it, its boundary — a path or points — then its transform.</summary>
    private static PlusPathGradient? PathGradient(MetafileBytes bytes, int at, int length)
    {
        var flags = bytes.U32(at);
        var centreColour = Argb(bytes.U32(at + 8));
        var centre = new LayoutPoint(bytes.F32(at + 12), bytes.F32(at + 16));
        var surrounding = Math.Clamp(bytes.I32(at + 20), 0, 4096);
        var edge = surrounding > 0 ? Argb(bytes.U32(at + 24)) : centreColour;
        var next = at + 24 + (surrounding * 4);

        List<LayoutPoint> boundary = [];
        if ((flags & 0x01) != 0)
        {
            var size = bytes.I32(next);
            if (Path(bytes, next + 4, size, out _) is { } path) boundary.AddRange(path.Figures.SelectMany(figure => figure.Points));
            next += 4 + size;
        }
        else
        {
            var count = Math.Clamp(bytes.I32(next), 0, 65536);
            for (var index = 0; index < count; index++) boundary.Add(new LayoutPoint(bytes.F32(next + 4 + (index * 8)), bytes.F32(next + 8 + (index * 8))));
            next += 4 + (count * 8);
        }

        if (boundary.Count == 0 || next > at + length) return null;

        var transform = LayoutMatrix.Identity;
        if ((flags & 0x02) != 0)
        {
            transform = Matrix(bytes, next);
            next += 24;
        }

        // The stops run from the boundary in to the centre; drawn outwards, they are read the other way.
        var stops = Stops(bytes, flags, next, edge, centreColour).Select(stop => (stop.Color, 1 - stop.At)).OrderBy(stop => stop.Item2).ToList();
        var (left, top) = (boundary.Min(point => point.X), boundary.Min(point => point.Y));
        var around = new LayoutRect(left, top, boundary.Max(point => point.X) - left, boundary.Max(point => point.Y) - top);
        return new PlusPathGradient(centre, around, stops, transform);
    }

    private static PlusTexture? Texture(ILayoutMedium medium, MetafileBytes bytes, int at, int length)
    {
        var flags = bytes.U32(at);
        var next = at + 8;
        var transform = LayoutMatrix.Identity;
        if ((flags & 0x02) != 0)
        {
            transform = Matrix(bytes, next);
            next += 24;
        }

        return Image(medium, bytes, next, at + length - next) is { } image ? new PlusTexture(image, transform) : null;
    }

    // ── Pens ────────────────────────────────────────────────────────────────

    /// <summary>A pen: its flags, unit and width, then each field its flags say it has, in order — and its brush after them.</summary>
    private static PlusPen? Pen(ILayoutMedium medium, MetafileBytes bytes, int at, int length)
    {
        var flags = bytes.U32(at + 8);
        var unit = bytes.I32(at + 12);
        var width = bytes.F32(at + 16);
        var next = at + 20;
        int Int() => bytes.I32((next += 4) - 4);
        double Float() => bytes.F32((next += 4) - 4);

        var transform = LayoutMatrix.Identity;
        if ((flags & 0x0001) != 0)
        {
            transform = Matrix(bytes, next);
            next += 24;
        }

        var start = (flags & 0x0002) != 0 ? Cap(Int()) : StrokeCap.Flat;
        var end = (flags & 0x0004) != 0 ? Cap(Int()) : StrokeCap.Flat;
        var join = (flags & 0x0008) != 0 ? Int() switch { 1 => StrokeJoin.Bevel, 2 => StrokeJoin.Round, _ => StrokeJoin.Miter } : StrokeJoin.Miter;
        var miter = (flags & 0x0010) != 0 ? Float() : 10;
        var style = (flags & 0x0020) != 0 ? Int() : 0;
        var dashCap = (flags & 0x0040) != 0 ? Int() switch { 2 => StrokeCap.Round, 3 => StrokeCap.Triangle, _ => StrokeCap.Flat } : StrokeCap.Flat;
        var dashOffset = (flags & 0x0080) != 0 ? Float() : 0;

        double[] dashes = style switch
        {
            1 => [3, 1],
            2 => [1, 1],
            3 => [3, 1, 1, 1],
            4 => [3, 1, 1, 1, 1, 1],
            _ => [],
        };
        if ((flags & 0x0100) != 0)
        {
            var count = Math.Clamp(Int(), 0, 64);
            var custom = new double[count];
            for (var index = 0; index < count; index++) custom[index] = Float();
            if (style == 5) dashes = custom;
        }

        if ((flags & 0x0200) != 0) Int();

        double[] compound = [];
        if ((flags & 0x0400) != 0)
        {
            var count = Math.Clamp(Int(), 0, 64);
            compound = new double[count];
            for (var index = 0; index < count; index++) compound[index] = Float();
        }

        PlusCap? startCap = null, endCap = null;
        if ((flags & 0x0800) != 0)
        {
            var size = Int();
            startCap = Cap(bytes, next, size);
            next += size;
        }

        if ((flags & 0x1000) != 0)
        {
            var size = Int();
            endCap = Cap(bytes, next, size);
            next += size;
        }

        if (Brush(medium, bytes, next, at + length - next) is not { } brush) return null;

        return new PlusPen(width, unit, transform, start, end, join, miter, dashes, dashCap, dashOffset, compound, startCap, endCap, brush);
    }

    private static StrokeCap Cap(int cap) => cap switch
    {
        1 or 0x11 => StrokeCap.Square,
        2 or 0x12 => StrokeCap.Round,
        3 => StrokeCap.Triangle,
        _ => StrokeCap.Flat,
    };

    /// <summary>A custom line cap: an adjustable arrow — its width, height and whether it is filled — or the paths its default kind fills or strokes.</summary>
    private static PlusCap? Cap(MetafileBytes bytes, int at, int length)
    {
        var kind = bytes.I32(at + 4);
        if (kind == 1) return new PlusCap(bytes.F32(at + 8), bytes.F32(at + 12), bytes.I32(at + 20) != 0, null, null, 0);
        if (kind != 0) return null;

        // The default kind: its flags (a fill path, a line path), its base cap and inset, the line's own caps and join, then its paths.
        var flags = bytes.U32(at + 8);
        var inset = bytes.F32(at + 16);
        var next = at + 56;
        PlusPath? fill = null, line = null;
        if ((flags & 0x01) != 0)
        {
            var size = bytes.I32(next);
            fill = Path(bytes, next + 4, size, out _);
            next += 4 + size;
        }

        if ((flags & 0x02) != 0)
        {
            var size = bytes.I32(next);
            line = Path(bytes, next + 4, size, out _);
        }

        return fill is null && line is null ? null : new PlusCap(0, 0, fill is not null, fill, line, inset);
    }

    // ── Paths and regions ───────────────────────────────────────────────────

    /// <summary>
    /// A path: its count of points, its flags — points written as whole numbers (0x4000), relative (0x0800), types run-length coded (0x1000),
    /// filled winding (0x2000) — the points, then a type to each.
    /// </summary>
    public static PlusPath? Path(MetafileBytes bytes, int at, int length, out int used)
    {
        used = 0;
        var count = bytes.I32(at + 4);
        var flags = bytes.U32(at + 8);
        if (count <= 0 || count > 1_000_000) return null;

        var next = at + 12;
        var points = Points(bytes, ref next, count, compressed: (flags & 0x4000) != 0, relative: (flags & 0x0800) != 0);

        var types = new byte[count];
        if ((flags & 0x1000) != 0)
        {
            for (var filled = 0; filled < count && bytes.Has(next, 2);)
            {
                var run = Math.Min(bytes.U8(next) & 0x3F, count - filled);
                for (var step = 0; step < run; step++) types[filled++] = bytes.U8(next + 1);
                next += 2;
            }
        }
        else
        {
            for (var index = 0; index < count; index++) types[index] = bytes.U8(next + index);
            next += count;
        }

        used = ((next - at) + 3) / 4 * 4;
        return new PlusPath(Figures(points, types), (flags & 0x2000) != 0);
    }

    /// <summary>Points as types mark them: a figure begun at each start, each after it a line or a bézier's, closed where its last says.</summary>
    public static List<PlusFigure> Figures(IReadOnlyList<LayoutPoint> points, IReadOnlyList<byte> types)
    {
        var figures = new List<PlusFigure>();
        List<LayoutPoint>? figure = null;
        List<bool>? curves = null;
        for (var index = 0; index < points.Count; index++)
        {
            var type = types[index];
            if ((type & 0x07) == 0 || figure is null)
            {
                if (figure is { Count: > 0 }) figures.Add(new PlusFigure(figure, curves!, false));
                (figure, curves) = ([], []);
            }

            figure.Add(points[index]);
            curves!.Add((type & 0x07) == 3);

            if ((type & 0x80) != 0)
            {
                figures.Add(new PlusFigure(figure, curves, true));
                (figure, curves) = (null, null);
            }
        }

        if (figure is { Count: > 0 }) figures.Add(new PlusFigure(figure, curves!, false));
        return figures;
    }

    /// <summary>
    /// Points as EMF+ writes them: floats, or whole numbers of sixteen bits, or each relative to the last in seven or fifteen bits — the high
    /// bit of the first byte saying which.
    /// </summary>
    public static LayoutPoint[] Points(MetafileBytes bytes, ref int at, int count, bool compressed, bool relative)
    {
        count = Math.Clamp(count, 0, Math.Max(0, (bytes.Length - at) / (relative ? 2 : compressed ? 4 : 8)));
        var points = new LayoutPoint[count];
        var (x, y) = (0.0, 0.0);
        for (var index = 0; index < count; index++)
        {
            if (relative)
            {
                x += Relative(bytes, ref at);
                y += Relative(bytes, ref at);
            }
            else if (compressed)
            {
                (x, y) = (bytes.I16(at), bytes.I16(at + 2));
                at += 4;
            }
            else
            {
                (x, y) = (bytes.F32(at), bytes.F32(at + 4));
                at += 8;
            }

            points[index] = new LayoutPoint(x, y);
        }

        if (relative) at = (at + 3) / 4 * 4;
        return points;
    }

    private static int Relative(MetafileBytes bytes, ref int at)
    {
        var first = bytes.U8(at);
        if ((first & 0x80) == 0)
        {
            at += 1;
            return (first & 0x40) != 0 ? first - 0x80 : first;
        }

        var value = ((first & 0x7F) << 8) | bytes.U8(at + 1);
        at += 2;
        return (value & 0x4000) != 0 ? value - 0x8000 : value;
    }

    private static PlusRegion? Region(MetafileBytes bytes, int at, int length)
    {
        var next = at + 8;
        return Node(bytes, ref next, at + length, 0) is { } root ? new PlusRegion(root) : null;
    }

    private static PlusRegionNode? Node(MetafileBytes bytes, ref int at, int end, int depth)
    {
        if (depth > 64 || at + 4 > end) return null;

        var type = bytes.U32(at);
        at += 4;
        switch (type)
        {
            case >= 1 and <= 5:
                var left = Node(bytes, ref at, end, depth + 1);
                var right = Node(bytes, ref at, end, depth + 1);
                return left is null || right is null ? null : new PlusRegionCombined((int)type, left, right);
            case 0x10000000:
                var box = new LayoutRect(bytes.F32(at), bytes.F32(at + 4), bytes.F32(at + 8), bytes.F32(at + 12));
                at += 16;
                return new PlusRegionBox(box);
            case 0x10000001:
                var size = bytes.I32(at);
                var path = Path(bytes, at + 4, size, out _);
                at += 4 + size;
                return path is null ? new PlusRegionEverything(Empty: true) : new PlusRegionPath(path);
            case 0x10000002: return new PlusRegionEverything(Empty: true);
            case 0x10000003: return new PlusRegionEverything(Empty: false);
            default: return null;
        }
    }

    // ── Pictures ────────────────────────────────────────────────────────────

    /// <summary>A picture: a bitmap — its size, row length, pixel format, then its pixels or a codec's file — or a metafile, laid.</summary>
    public static PlusImage? Image(ILayoutMedium medium, MetafileBytes bytes, int at, int length)
    {
        var kind = bytes.U32(at + 4);
        if (kind == 2)
        {
            var size = Math.Min(bytes.I32(at + 12), length - 16);
            var inner = bytes.Slice(at + 16, size);
            if (MetafilePictures.Laid(medium, inner) is not { } laid) return null;

            // GDI+ counts a metafile's pixels from its frame, at its resolution: what a part of it is named in.
            var (dpiX, dpiY, origin) = EmfPlayer.Names(inner) && EmfPlayer.Resolution(inner) is { } resolution ? resolution : (96.0, 96.0, default(LayoutPoint));
            var laidToPixels = new LayoutMatrix(dpiX / 96, 0, 0, dpiY / 96, origin.X, origin.Y);
            return new PlusImage(null, laid, laid.Width * dpiX / 96, laid.Height * dpiY / 96, laidToPixels);
        }

        if (kind != 1) return null;

        var (across, down, stride, format) = (bytes.I32(at + 8), bytes.I32(at + 12), bytes.I32(at + 16), bytes.U32(at + 20));
        var compressed = bytes.U32(at + 24) == 1;
        var data = at + 28;

        // A codec's file says its own size — GDI+ writes nought for it — a pixel to a unit.
        if (compressed)
        {
            var file = bytes.Slice(data, at + length - data);
            var picture = medium.Decoded(new EmbeddedPicture(Sniffed(file), file, null, null), 12);
            return picture is null ? null
                : new PlusImage(picture, null, across > 0 ? across : picture.Width, down > 0 ? down : picture.Height, LayoutMatrix.Identity);
        }

        if (across <= 0 || down <= 0) return null;

        var pixels = Pixels(bytes, data, at + length, across, down, stride, format);
        return pixels is null ? null : new PlusImage(medium.Picture(pixels), null, across, down, LayoutMatrix.Identity);
    }

    private static string Sniffed(byte[] file) => file switch
    {
        [0x89, 0x50, ..] => "image/png",
        [0xFF, 0xD8, ..] => "image/jpeg",
        [0x47, 0x49, ..] => "image/gif",
        [0x42, 0x4D, ..] => "image/bmp",
        _ => "image/tiff",
    };

    /// <summary>
    /// A bitmap's pixels as its format lays them, top row first, read into four bytes each: a palette first where the format is indexed;
    /// alpha kept, multiplied in already or not, where it has any; solid where it has none.
    /// </summary>
    private static LayoutPixels? Pixels(MetafileBytes bytes, int at, int end, int across, int down, int stride, uint format)
    {
        var depth = (int)((format >> 8) & 0xFF);
        var indexed = (format & 0x00010000) != 0;
        var hasAlpha = (format & 0x00040000) != 0;
        var premultiplied = (format & 0x00080000) != 0;
        if ((long)across * down > 64L * 1024 * 1024) return null;

        var palette = Array.Empty<uint>();
        if (indexed)
        {
            var count = Math.Clamp(bytes.I32(at + 4), 0, 256);
            palette = new uint[count];
            for (var index = 0; index < count; index++) palette[index] = bytes.U32(at + 8 + (index * 4));
            at += 8 + (count * 4);
        }

        if (stride <= 0) stride = ((across * depth) + 31) / 32 * 4;
        if (depth is not (1 or 4 or 8 or 16 or 24 or 32) || stride < ((across * depth) + 7) / 8) return null;
        if (at + ((long)stride * down) > end) return null;

        var output = new byte[across * down * 4];
        var span = bytes.Bytes;
        for (var row = 0; row < down; row++)
        {
            var source = at + (row * stride);
            for (var x = 0; x < across; x++)
            {
                uint argb = depth switch
                {
                    1 => Entry(palette, (span[source + (x >> 3)] >> (7 - (x & 7))) & 1),
                    4 => Entry(palette, (span[source + (x >> 1)] >> ((x & 1) == 0 ? 4 : 0)) & 0xF),
                    8 => Entry(palette, span[source + x]),
                    16 => Sixteen(BitConverter.ToUInt16(span, source + (x * 2)), format),
                    24 => 0xFF000000u | ((uint)span[source + (x * 3) + 2] << 16) | ((uint)span[source + (x * 3) + 1] << 8) | span[source + (x * 3)],
                    32 => BitConverter.ToUInt32(span, source + (x * 4)) | (hasAlpha ? 0 : 0xFF000000u),
                    _ => 0,
                };

                var target = ((row * across) + x) * 4;
                output[target] = (byte)argb;
                output[target + 1] = (byte)(argb >> 8);
                output[target + 2] = (byte)(argb >> 16);
                output[target + 3] = (byte)(argb >> 24);
            }
        }

        return new LayoutPixels(output, across, down, premultiplied ? LayoutPixelFormat.Pbgra32 : LayoutPixelFormat.Bgra32);
    }

    private static uint Entry(uint[] palette, int index) => index < palette.Length ? palette[index] : 0xFF000000u;

    /// <summary>A sixteen-bit pixel: five bits a channel (with one of alpha where the format has it), or five, six and five.</summary>
    private static uint Sixteen(ushort pixel, uint format)
    {
        static uint Stretch(int value, int bits) => (uint)(value * 255 / ((1 << bits) - 1));
        return (format & 0xFF) switch
        {
            0x06 => 0xFF000000u | (Stretch(pixel >> 11, 5) << 16) | (Stretch((pixel >> 5) & 0x3F, 6) << 8) | Stretch(pixel & 0x1F, 5),
            0x07 => ((pixel & 0x8000) != 0 ? 0xFF000000u : 0) | (Stretch((pixel >> 10) & 0x1F, 5) << 16) | (Stretch((pixel >> 5) & 0x1F, 5) << 8)
                    | Stretch(pixel & 0x1F, 5),
            _ => 0xFF000000u | (Stretch((pixel >> 10) & 0x1F, 5) << 16) | (Stretch((pixel >> 5) & 0x1F, 5) << 8) | Stretch(pixel & 0x1F, 5),
        };
    }

    public static LayoutMatrix Matrix(MetafileBytes bytes, int at) =>
        new(bytes.F32(at), bytes.F32(at + 4), bytes.F32(at + 8), bytes.F32(at + 12), bytes.F32(at + 16), bytes.F32(at + 20));
}
