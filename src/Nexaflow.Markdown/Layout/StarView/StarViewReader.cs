using System.Buffers.Binary;
using System.Text;

namespace Nexaflow.Markdown.Layout.StarView;

/// <summary>A point in a StarView metafile's own units, as its map mode says them.</summary>
internal readonly record struct StarViewPoint(int X, int Y);

/// <summary>
/// How a StarView metafile's own units stand on the page: in which unit, from which origin, scaled by how much across and down. A unit of
/// <see cref="Relative"/> scales the map mode before it rather than naming one.
/// </summary>
internal sealed record StarViewMapMode(int Unit, StarViewPoint Origin, double ScaleX, double ScaleY)
{
    public const int Relative = 13;

    public static StarViewMapMode Usual { get; } = new(0, default, 1, 1);

    /// <summary>How many millimetres one of its units is, before its scale: hundredths of a millimetre to points, twips and pixels.</summary>
    public double Millimetres => this.Unit switch
    {
        0 => 0.01,
        1 => 0.1,
        2 => 1,
        3 => 10,
        4 => 0.0254,
        5 => 0.254,
        6 => 2.54,
        7 => 25.4,
        8 => 25.4 / 72,
        9 => 25.4 / 1440,
        10 => 25.4 / 96,
        _ => 0.01,
    };
}

/// <summary>A line as a metafile draws one: plain, dashed or none, and how wide in its units — nought for the thinnest the device draws.</summary>
internal readonly record struct StarViewLine(int Style, int Width)
{
    public const int None = 0;
    public const int Dash = 2;

    public static StarViewLine Hair { get; } = new(1, 0);
}

/// <summary>A font as a metafile sets one: its family, how tall in its units, its weight, whether it slants, how far it is turned, and its character set.</summary>
internal sealed record StarViewFont(string Family, int Height, int Weight, bool Italic, int Orientation, int CharSet)
{
    /// <summary>The character set a metafile writes its words in as UTF-16, rather than one byte a character.</summary>
    public const int Unicode = 0xFFFF;

    public static StarViewFont Usual { get; } = new("Liberation Sans", 423, 5, false, 0, 0);

    /// <summary>Its weight as a face's: VCL's thin to black, one to ten, as a hundred to nine hundred.</summary>
    public int FaceWeight => this.Weight switch
    {
        1 => 100,
        2 => 200,
        3 => 300,
        4 => 350,
        6 => 500,
        7 => 600,
        8 => 700,
        9 => 800,
        10 => 900,
        _ => 400,
    };
}

/// <summary>One thing a StarView metafile does, in the order it does it: a drawing, or a change to how what follows is drawn.</summary>
internal abstract record StarViewAction;

/// <summary>A line through <paramref name="Points"/>, open — or a figure's outline, closed.</summary>
internal sealed record StarViewLined(IReadOnlyList<StarViewPoint> Points, IReadOnlyList<byte>? Flags, StarViewLine Line) : StarViewAction;

/// <summary>Figures filled with the fill colour and outlined with the line colour; <paramref name="Shape"/> says whether they are a rectangle or an ellipse rather than points.</summary>
internal sealed record StarViewFilled(IReadOnlyList<(IReadOnlyList<StarViewPoint> Points, IReadOnlyList<byte>? Flags)> Figures, StarViewShape Shape,
                                      int RoundX = 0, int RoundY = 0, int Transparence = 0) : StarViewAction;

internal enum StarViewShape
{
    Points,
    Rectangle,
    Ellipse,
}

/// <summary>Words at a point, each character ending where <paramref name="Ends"/> says where it gives them — or stretched to <paramref name="Width"/>.</summary>
internal sealed record StarViewWords(StarViewPoint At, string Said, IReadOnlyList<int>? Ends, int? Width) : StarViewAction;

internal sealed record StarViewLineColour(uint? Colour) : StarViewAction;

internal sealed record StarViewFillColour(uint? Colour) : StarViewAction;

internal sealed record StarViewTextColour(uint Colour) : StarViewAction;

/// <summary>What a point given with words stands for: the top of the line (0), its baseline (1) or its bottom (2).</summary>
internal sealed record StarViewTextAlign(int Align) : StarViewAction;

internal sealed record StarViewSetMapMode(StarViewMapMode MapMode) : StarViewAction;

internal sealed record StarViewSetFont(StarViewFont Font) : StarViewAction;

/// <summary>The drawing state kept, the parts <paramref name="Kept"/> names, for the <see cref="StarViewPop"/> that puts it back.</summary>
internal sealed record StarViewPush(int Kept) : StarViewAction;

internal sealed record StarViewPop : StarViewAction;

/// <summary>What is drawn from now on clipped to a rectangle as well as to whatever already clips it — or, with none, clipped to nothing again.</summary>
internal sealed record StarViewClip(StarViewPoint? From, StarViewPoint? To, bool Intersect) : StarViewAction;

/// <summary>A bitmap drawn into the rectangle <paramref name="At"/> to <paramref name="At"/> + <paramref name="Size"/>, as a plain BMP file's bytes.</summary>
internal sealed record StarViewBitmap(byte[] Bmp, StarViewPoint At, StarViewPoint Size) : StarViewAction;

/// <summary>A StarView metafile read: its map mode, how large it is in that map mode's units, and what it does.</summary>
internal sealed record StarViewPicture(StarViewMapMode MapMode, int Width, int Height, IReadOnlyList<StarViewAction> Actions);

/// <summary>
/// Reads a StarView metafile (SVM) — what LibreOffice keeps as the picture standing for a chart, a formula or another object, and writes
/// as an <c>.svm</c> — into the actions it draws with. Every action says how long it is, so one it does not draw is passed over whole, and
/// a later version's extra fields after the ones read are too.
/// </summary>
internal sealed class StarViewReader
{
    private const int Line = 102;
    private const int Rect = 103;
    private const int RoundRect = 104;
    private const int Ellipse = 105;
    private const int PolyLine = 109;
    private const int Polygon = 110;
    private const int PolyPolygon = 111;
    private const int Text = 112;
    private const int TextArray = 113;
    private const int StretchText = 114;
    private const int ClipRegion = 128;
    private const int IntersectRectClip = 129;
    private const int LineColor = 132;
    private const int FillColor = 133;
    private const int TextColor = 134;
    private const int TextAlign = 136;
    private const int MapMode = 137;
    private const int Font = 138;
    private const int Push = 139;
    private const int Pop = 140;
    private const int Transparent = 142;

    private const int BmpScale = 117;
    private const int BmpScalePart = 118;
    private const int BmpExScale = 120;
    private const int BmpExScalePart = 121;

    /// <summary>What a DIB whose pixels VCL compressed with zlib says its compression is.</summary>
    private const uint Zipped = 0x01004453;

    /// <summary>The bytes a StarView metafile opens with.</summary>
    public static ReadOnlySpan<byte> Signature => "VCLMTF"u8;

    private readonly byte[] _bytes;
    private int _at;
    private int _charSet;

    private StarViewReader(byte[] bytes, int at)
    {
        _bytes = bytes;
        _at = at;
    }

    /// <summary>Whether <paramref name="bytes"/> are a StarView metafile.</summary>
    public static bool Names(ReadOnlySpan<byte> bytes) => bytes.StartsWith(Signature);

    /// <summary>The metafile <paramref name="bytes"/> hold, or null where they are not one or end before it does.</summary>
    public static StarViewPicture? Read(byte[] bytes)
    {
        if (!Names(bytes)) return null;

        try
        {
            return new StarViewReader(bytes, Signature.Length).Picture();
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or DecoderFallbackException or InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    private StarViewPicture Picture()
    {
        var (_, actionsAt) = Compat();
        _ = U32(); // how the metafile was compressed, which its writer never does
        var mapMode = ReadMapMode();
        var (width, height) = (I32(), I32());
        var count = U32();
        _at = actionsAt;

        var actions = new List<StarViewAction>();
        for (var at = 0u; at < count && _at + 2 <= _bytes.Length; at++)
        {
            var type = U16();
            if (type == 0) continue;

            var (version, end) = Compat();
            if (Action(type, version, end) is { } action) actions.Add(action);
            _at = end;
        }

        return new StarViewPicture(mapMode, width, height, actions);
    }

    private StarViewAction? Action(int type, int version, int end)
    {
        switch (type)
        {
            case Line:
            {
                var from = Point();
                var to = Point();
                return new StarViewLined([from, to], null, version >= 2 ? ReadLine() : StarViewLine.Hair);
            }

            case Rect:
            {
                var (from, to) = Rectangle();
                return new StarViewFilled([([from, to], null)], StarViewShape.Rectangle);
            }

            case RoundRect:
            {
                var (from, to) = Rectangle();
                return new StarViewFilled([([from, to], null)], StarViewShape.Rectangle, (int)U32(), (int)U32());
            }

            case Ellipse:
            {
                var (from, to) = Rectangle();
                return new StarViewFilled([([from, to], null)], StarViewShape.Ellipse);
            }

            case PolyLine:
            {
                IReadOnlyList<StarViewPoint> points = Points();
                IReadOnlyList<byte>? flags = null;
                var line = version >= 2 ? ReadLine() : StarViewLine.Hair;
                if (version >= 3 && U8() != 0) (points, flags) = Curved();

                return new StarViewLined(points, flags, line);
            }

            case Polygon:
            {
                IReadOnlyList<StarViewPoint> points = Points();
                IReadOnlyList<byte>? flags = null;
                if (version >= 2 && U8() != 0) (points, flags) = Curved();

                return new StarViewFilled([(points, flags)], StarViewShape.Points);
            }

            case PolyPolygon:
                return new StarViewFilled(Figures(version), StarViewShape.Points);

            case Transparent:
            {
                var figures = Figures(version);
                return new StarViewFilled(figures, StarViewShape.Points, Transparence: U16());
            }

            case Text:
            {
                var at = Point();
                var said = Words();
                var (index, length) = (U16(), U16());
                if (version >= 2) said = Utf16();

                return new StarViewWords(at, Part(said, index, length), null, null);
            }

            case TextArray:
            {
                var at = Point();
                var said = Words();
                var (index, length) = (U16(), U16());
                var count = (int)U32();
                var ends = new int[count];
                for (var each = 0; each < count; each++) ends[each] = I32();
                if (version >= 2) said = Utf16();

                return new StarViewWords(at, Part(said, index, length), ends, null);
            }

            case StretchText:
            {
                var at = Point();
                var said = Words();
                var width = (int)U32();
                var (index, length) = (U16(), U16());
                if (version >= 2) said = Utf16();

                return new StarViewWords(at, Part(said, index, length), null, width);
            }

            case LineColor:
            {
                var colour = U32();
                return new StarViewLineColour(U8() != 0 ? colour : null);
            }

            case FillColor:
            {
                var colour = U32();
                return new StarViewFillColour(U8() != 0 ? colour : null);
            }

            case TextColor:
                return new StarViewTextColour(U32());

            case TextAlign:
                return new StarViewTextAlign(U16());

            case MapMode:
                return new StarViewSetMapMode(ReadMapMode());

            case Font:
            {
                var font = ReadFont();
                _charSet = font.CharSet;
                return new StarViewSetFont(font);
            }

            case Push:
                return new StarViewPush(U16());

            case Pop:
                return new StarViewPop();

            case IntersectRectClip:
            {
                var (from, to) = Rectangle();
                return new StarViewClip(from, to, Intersect: true);
            }

            // A bitmap scaled into a rectangle, with or without a mask, or a part of one: the rectangle it fills is written after it — last, or
            // before the part of it that is drawn.
            case BmpScale:
            case BmpExScale:
                return Dib(_at) is { } scaled ? new StarViewBitmap(scaled, PointAt(end - 16), PointAt(end - 8)) : null;

            case BmpScalePart:
            case BmpExScalePart:
                return Dib(_at) is { } part ? new StarViewBitmap(part, PointAt(end - 32), PointAt(end - 24)) : null;

            // A region set as the clip, which its writer sets only to clip nothing again once it is done clipping.
            case ClipRegion:
                return new StarViewClip(null, null, Intersect: false);

            default:
                return null;
        }
    }

    /// <summary>
    /// The characters <paramref name="index"/> to <paramref name="index"/> + <paramref name="length"/> of <paramref name="said"/>, the stretch an
    /// action draws — the whole where it says more than there is.
    /// </summary>
    private static string Part(string said, int index, int length) =>
        index == 0 && length >= said.Length ? said
        : index < said.Length ? said.Substring(index, Math.Min(length, said.Length - index))
        : string.Empty;

    private StarViewPoint PointAt(int at) =>
        new(BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(at, 4)), BinaryPrimitives.ReadInt32LittleEndian(_bytes.AsSpan(at + 4, 4)));

    /// <summary>
    /// The bitmap written at <paramref name="at"/> — a BMP file's header, its own, its colours and its pixels — as a plain BMP file: its pixels
    /// inflated where VCL deflated them. Null where it is not one.
    /// </summary>
    private byte[]? Dib(int at)
    {
        var bytes = _bytes.AsSpan();
        if (at + 54 > bytes.Length || bytes[at] != 'B' || bytes[at + 1] != 'M') return null;

        var info = at + 14;
        var infoSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[info..]);
        var width = BinaryPrimitives.ReadInt32LittleEndian(bytes[(info + 4)..]);
        var height = BinaryPrimitives.ReadInt32LittleEndian(bytes[(info + 8)..]);
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(bytes[(info + 14)..]);
        var compression = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(info + 16)..]);
        var sized = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(info + 20)..]);
        var colours = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[(info + 32)..]);

        if (width <= 0 || height == 0 || bits is 0 or > 32 || infoSize < 40) return null;

        var palette = (colours != 0 ? colours : bits <= 8 ? 1 << bits : 0) * 4;
        var masks = compression is 3 && infoSize == 40 ? 12 : 0;
        var pixelsAt = info + infoSize + palette + masks;

        byte[] pixels;
        var stored = compression;

        if (compression == Zipped)
        {
            var coded = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[pixelsAt..]);
            var plain = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes[(pixelsAt + 4)..]);
            stored = BinaryPrimitives.ReadUInt32LittleEndian(bytes[(pixelsAt + 8)..]);

            using var inflating = new System.IO.Compression.ZLibStream(new MemoryStream(_bytes, pixelsAt + 12, coded), System.IO.Compression.CompressionMode.Decompress);
            pixels = new byte[plain];
            inflating.ReadExactly(pixels);
        }
        else
        {
            var length = sized != 0 ? (int)sized : ((width * bits + 31) / 32 * 4) * Math.Abs(height);
            pixels = bytes.Slice(pixelsAt, Math.Min(length, bytes.Length - pixelsAt)).ToArray();
        }

        // A plain BMP: its file header, its own header saying how its pixels are stored, its colours, then its pixels.
        var header = info + infoSize + palette + masks - at;
        var file = new byte[header + pixels.Length];
        bytes.Slice(at, header).CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(2), (uint)file.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(10), (uint)header);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(14 + 16), stored);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(14 + 20), (uint)pixels.Length);
        pixels.CopyTo(file.AsSpan(header));

        return file;
    }

    private List<(IReadOnlyList<StarViewPoint>, IReadOnlyList<byte>?)> Figures(int version)
    {
        var count = U16();
        var figures = new List<(IReadOnlyList<StarViewPoint>, IReadOnlyList<byte>?)>(count);
        for (var each = 0; each < count; each++) figures.Add((Points(), null));

        // A later version writes again, with its curves, each figure that has any.
        if (version >= 2)
        {
            var curved = U16();
            for (var each = 0; each < curved; each++)
            {
                var index = U16();
                var figure = Curved();
                if (index < figures.Count) figures[index] = figure;
            }
        }

        return figures;
    }

    /// <summary>A figure written with what each point is — on the line, or a control point of a curve.</summary>
    private (IReadOnlyList<StarViewPoint> Points, IReadOnlyList<byte>? Flags) Curved()
    {
        var (_, end) = Compat();
        var points = Points();
        byte[]? flags = null;

        if (U8() != 0)
        {
            flags = _bytes.AsSpan(_at, points.Length).ToArray();
            _at += points.Length;
        }

        _at = end;
        return (points, flags);
    }

    private StarViewPoint[] Points()
    {
        var count = U16();
        var points = new StarViewPoint[count];
        for (var each = 0; each < count; each++) points[each] = Point();

        return points;
    }

    private (StarViewPoint From, StarViewPoint To) Rectangle()
    {
        var (left, top, right, bottom) = (I32(), I32(), I32(), I32());

        // An empty rectangle writes its far side as this.
        const int Empty = -32767;
        return (new StarViewPoint(left, top), new StarViewPoint(right == Empty ? left : right, bottom == Empty ? top : bottom));
    }

    private StarViewLine ReadLine()
    {
        var (_, end) = Compat();
        var line = new StarViewLine(U16(), I32());
        _at = end;
        return line;
    }

    private StarViewMapMode ReadMapMode()
    {
        var (_, end) = Compat();
        var unit = U16();
        var origin = Point();
        var (scaleX, scaleY) = (Fraction(), Fraction());
        _at = end;

        return new StarViewMapMode(unit, origin, scaleX, scaleY);
    }

    private StarViewFont ReadFont()
    {
        var (_, end) = Compat();
        var family = Bytes();
        _ = Bytes(); // its style's name
        _ = I32();
        var height = I32();
        var charSet = U16();
        _ = U16(); // family kind
        _ = U16(); // pitch
        var weight = U16();
        _ = U16(); // underline
        _ = U16(); // strike-out
        var italic = U16();
        _ = U16(); // language
        _ = U16(); // width
        var orientation = (short)U16();
        _at = end;

        return new StarViewFont(family, Math.Abs(height), weight, italic != 0, orientation, charSet);
    }

    private double Fraction()
    {
        var (numerator, denominator) = (I32(), I32());
        return denominator == 0 ? 1 : (double)numerator / denominator;
    }

    /// <summary>Words written in the font's character set: UTF-16 behind a four-byte count for Unicode, else a byte each behind a two-byte count.</summary>
    private string Words()
    {
        if (_charSet == StarViewFont.Unicode)
        {
            var count = (int)U32();
            var said = Encoding.Unicode.GetString(_bytes, _at, count * 2);
            _at += count * 2;
            return said;
        }

        return Bytes();
    }

    private string Bytes()
    {
        var count = U16();
        var said = Encoding.Latin1.GetString(_bytes, _at, count);
        _at += count;
        return said;
    }

    private string Utf16()
    {
        var count = U16();
        var said = Encoding.Unicode.GetString(_bytes, _at, count * 2);
        _at += count * 2;
        return said;
    }

    /// <summary>A version and the length after it of what follows — where it ends, so what is not read is passed over.</summary>
    private (int Version, int End) Compat()
    {
        var version = U16();
        var length = U32();
        return (version, checked(_at + (int)length));
    }

    private StarViewPoint Point() => new(I32(), I32());

    private byte U8() => _bytes[_at++];

    private ushort U16()
    {
        var value = BinaryPrimitives.ReadUInt16LittleEndian(_bytes.AsSpan(_at, 2));
        _at += 2;
        return value;
    }

    private uint U32()
    {
        var value = BinaryPrimitives.ReadUInt32LittleEndian(_bytes.AsSpan(_at, 4));
        _at += 4;
        return value;
    }

    private int I32() => (int)U32();
}
