using System.Globalization;
using System.Text;

namespace Nexaflow.Fonts;

/// <summary>
/// A face's CFF program (Adobe Technical Note #5176): its glyphs' charstrings, the subroutines they call — global, and each font's own —
/// and, for a CID-keyed program, which font of its array each glyph belongs to. A four-argument <c>endchar</c> composes a glyph of two of
/// the program's own, found by their standard codes through its charset. CFF2 is a different program, and not read here.
/// </summary>
internal sealed class CompactFontProgram
{
    // Top DICT and Private DICT operators; an escaped operator is 1200 + its second byte.
    private const int CharsetOperator = 15;
    private const int CharStringsOperator = 17;
    private const int PrivateOperator = 18;
    private const int SubrsOperator = 19;
    private const int CharstringTypeOperator = 1206;
    private const int FontMatrixOperator = 1207;
    private const int RegistryOrderingSupplement = 1230;
    private const int FdArrayOperator = 1236;
    private const int FdSelectOperator = 1237;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly CffIndex _charStrings;
    private readonly CffIndex[] _localSubrs;
    private readonly int _fdSelect;
    private readonly int _charset;
    private Dictionary<int, ushort>? _glyphsByString;

    private CompactFontProgram(ReadOnlyMemory<byte> data, CffIndex charStrings, CffIndex globalSubrs, CffIndex[] localSubrs, bool isCid,
                               int fdSelect, int charset, double[]? fontMatrix)
    {
        _data = data;
        _charStrings = charStrings;
        GlobalSubrs = globalSubrs;
        _localSubrs = localSubrs;
        IsCid = isCid;
        _fdSelect = fdSelect;
        _charset = charset;
        FontMatrix = fontMatrix;
    }

    /// <summary>The program's bytes, which every index here reads from.</summary>
    public ReadOnlySpan<byte> Data => _data.Span;

    /// <summary>The subroutines every glyph may call.</summary>
    public CffIndex GlobalSubrs { get; }

    /// <summary>Whether the program is CID-keyed: an array of fonts, each with its own subroutines, a glyph picking one.</summary>
    public bool IsCid { get; }

    /// <summary>How many glyphs it draws.</summary>
    public int GlyphCount => _charStrings.Count;

    /// <summary>The matrix from the program's units to ems its Top DICT gives (a, b, c, d, e, f); null where it gives none.</summary>
    public double[]? FontMatrix { get; }

    /// <summary>The program <paramref name="cff"/> holds — or null where it is no CFF program this reads, or does not read as one.</summary>
    public static CompactFontProgram? Read(ReadOnlyMemory<byte> cff)
    {
        try
        {
            return Parse(cff);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    /// <summary><paramref name="glyph"/>'s charstring; empty where the program has no such glyph.</summary>
    public ReadOnlySpan<byte> CharString(ushort glyph) => _charStrings.Item(Data, glyph);

    /// <summary>The subroutines <paramref name="glyph"/>'s font gives it.</summary>
    public CffIndex LocalSubrs(ushort glyph)
    {
        if (!IsCid) return _localSubrs[0];

        var fd = FontOf(glyph);
        return fd >= 0 && fd < _localSubrs.Length ? _localSubrs[fd] : CffIndex.Empty;
    }

    /// <summary>
    /// The glyph the standard encoding's <paramref name="code"/> names in this program — what a four-argument <c>endchar</c> composes its
    /// glyph from; null where the program has none, or is CID-keyed and names its glyphs by no standard string.
    /// </summary>
    public ushort? GlyphOfStandardCode(int code)
    {
        if (IsCid || code < 0 || code >= CompactFontData.StandardEncoding.Length) return null;

        var sid = CompactFontData.StandardEncoding[code];
        if (sid == 0) return null;

        _glyphsByString ??= GlyphsByString();
        return _glyphsByString.TryGetValue(sid, out var glyph) ? glyph : null;
    }

    private static CompactFontProgram Parse(ReadOnlyMemory<byte> cff)
    {
        var data = cff.Span;
        if (data.Length < 4 || data[0] != 1) throw new InvalidDataException("Not a CFF program of version 1.");

        var names = CffIndex.Read(data, data[2]);
        var topDicts = CffIndex.Read(data, names.End);
        var strings = CffIndex.Read(data, topDicts.End);
        var globalSubrs = CffIndex.Read(data, strings.End);
        if (topDicts.Count == 0) throw new InvalidDataException("The CFF program has no Top DICT.");

        var top = Dict(topDicts.Item(data, 0));
        if (Operand(top, CharstringTypeOperator, 0, 2) != 2) throw new InvalidDataException("Only Type 2 charstrings are read.");

        var charStrings = CffIndex.Read(data, Offset(top, CharStringsOperator, data));
        var fontMatrix = top.TryGetValue(FontMatrixOperator, out var matrix) && matrix.Length == 6 ? matrix : null;

        if (top.ContainsKey(RegistryOrderingSupplement))
        {
            var fonts = CffIndex.Read(data, Offset(top, FdArrayOperator, data));
            var subrs = new CffIndex[fonts.Count];
            for (var font = 0; font < fonts.Count; font++) subrs[font] = PrivateSubrs(Dict(fonts.Item(data, font)), data);
            return new CompactFontProgram(cff, charStrings, globalSubrs, subrs, isCid: true, Offset(top, FdSelectOperator, data), 0, fontMatrix);
        }

        var charset = (int)Operand(top, CharsetOperator, 0, 0);
        return new CompactFontProgram(cff, charStrings, globalSubrs, [PrivateSubrs(top, data)], isCid: false, 0, charset, fontMatrix);
    }

    /// <summary>The subroutines a Top or Font DICT's Private DICT gives — none where it gives no Private DICT, or that has no Subrs.</summary>
    private static CffIndex PrivateSubrs(Dictionary<int, double[]> dict, ReadOnlySpan<byte> data)
    {
        if (!dict.TryGetValue(PrivateOperator, out var at) || at.Length < 2) return CffIndex.Empty;

        var (size, offset) = ((int)at[0], (int)at[1]);
        if (size < 0 || offset < 0 || offset + size > data.Length) throw new InvalidDataException("A Private DICT lies outside the program.");

        var privateDict = Dict(data.Slice(offset, size));
        if (!privateDict.TryGetValue(SubrsOperator, out var subrs) || subrs.Length < 1) return CffIndex.Empty;

        return CffIndex.Read(data, offset + (int)subrs[0]);
    }

    /// <summary>Which font of a CID-keyed program's array <paramref name="glyph"/> belongs to, by its FDSelect (format 0 or 3); -1 for none.</summary>
    private int FontOf(ushort glyph)
    {
        var data = Data;
        var at = _fdSelect;
        if (at <= 0 || at >= data.Length) return -1;

        switch (data[at])
        {
            case 0:
                return at + 1 + glyph < data.Length ? data[at + 1 + glyph] : -1;
            case 3:
            {
                var ranges = SfntBytes.U16OrZero(data, at + 1);
                var (low, high) = (0, ranges - 1);
                while (low <= high)
                {
                    var middle = (low + high) >>> 1;
                    var range = at + 3 + (3 * middle);
                    var first = SfntBytes.U16OrZero(data, range);
                    var next = SfntBytes.U16OrZero(data, range + 3);   // the next range's first glyph, or the sentinel
                    if (range + 5 > data.Length) return -1;
                    if (glyph < first) high = middle - 1;
                    else if (glyph >= next) low = middle + 1;
                    else return data[range + 2];
                }
                return -1;
            }
            default:
                return -1;
        }
    }

    /// <summary>Each glyph by the standard string its charset names it with.</summary>
    private Dictionary<int, ushort> GlyphsByString()
    {
        var glyphs = new Dictionary<int, ushort>();
        var count = GlyphCount;

        void Name(int glyph, int sid)
        {
            if (glyph < count) glyphs.TryAdd(sid, (ushort)glyph);
        }

        switch (_charset)
        {
            case 0:
                for (var glyph = 0; glyph < count && glyph <= CompactFontData.IsoAdobeLastString; glyph++) Name(glyph, glyph);
                return glyphs;
            case 1:
                for (var glyph = 0; glyph < CompactFontData.ExpertCharset.Length; glyph++) Name(glyph, CompactFontData.ExpertCharset[glyph]);
                return glyphs;
            case 2:
                for (var glyph = 0; glyph < CompactFontData.ExpertSubsetCharset.Length; glyph++) Name(glyph, CompactFontData.ExpertSubsetCharset[glyph]);
                return glyphs;
        }

        var data = Data;
        var at = _charset;
        if (at >= data.Length) return glyphs;

        var format = data[at++];
        var next = 1;
        while (next < count && at < data.Length)
        {
            switch (format)
            {
                case 0:
                    Name(next++, SfntBytes.U16OrZero(data, at));
                    at += 2;
                    break;
                case 1 or 2:
                {
                    var first = SfntBytes.U16OrZero(data, at);
                    var left = format == 1 ? (at + 2 < data.Length ? data[at + 2] : 0) : SfntBytes.U16OrZero(data, at + 2);
                    at += format == 1 ? 3 : 4;
                    for (var step = 0; step <= left && next < count; step++) Name(next++, first + step);
                    break;
                }
                default:
                    return glyphs;
            }
        }
        return glyphs;
    }

    private static double Operand(Dictionary<int, double[]> dict, int op, int index, double otherwise) =>
        dict.TryGetValue(op, out var operands) && operands.Length > index ? operands[index] : otherwise;

    private static int Offset(Dictionary<int, double[]> dict, int op, ReadOnlySpan<byte> data)
    {
        var at = (int)Operand(dict, op, 0, -1);
        if (at <= 0 || at >= data.Length) throw new InvalidDataException("A CFF offset points outside the program.");
        return at;
    }

    /// <summary>A DICT's operators and the operands each was given.</summary>
    private static Dictionary<int, double[]> Dict(ReadOnlySpan<byte> bytes)
    {
        var dict = new Dictionary<int, double[]>();
        var operands = new List<double>();
        for (var at = 0; at < bytes.Length;)
        {
            int b = bytes[at++];
            if (b <= 21)
            {
                var op = b;
                if (b == 12)
                {
                    if (at >= bytes.Length) break;
                    op = 1200 + bytes[at++];
                }
                dict[op] = [.. operands];
                operands.Clear();
            }
            else if (b == 28)
            {
                if (at + 2 > bytes.Length) break;
                operands.Add((short)((bytes[at] << 8) | bytes[at + 1]));
                at += 2;
            }
            else if (b == 29)
            {
                if (at + 4 > bytes.Length) break;
                operands.Add(SfntBytes.I32(bytes, at));
                at += 4;
            }
            else if (b == 30) operands.Add(Real(bytes, ref at));
            else if (b is >= 32 and <= 246) operands.Add(b - 139);
            else if (b is >= 247 and <= 250)
            {
                if (at >= bytes.Length) break;
                operands.Add(((b - 247) * 256) + bytes[at++] + 108);
            }
            else if (b is >= 251 and <= 254)
            {
                if (at >= bytes.Length) break;
                operands.Add((-(b - 251) * 256) - bytes[at++] - 108);
            }
        }
        return dict;
    }

    /// <summary>A real operand, written a nibble a character: digits, a point, an exponent, a minus, and an end.</summary>
    private static double Real(ReadOnlySpan<byte> bytes, ref int at)
    {
        var text = new StringBuilder();
        while (at < bytes.Length)
        {
            var b = bytes[at++];
            foreach (var nibble in new[] { b >> 4, b & 0xF })
            {
                switch (nibble)
                {
                    case <= 9: text.Append((char)('0' + nibble)); break;
                    case 0xA: text.Append('.'); break;
                    case 0xB: text.Append('E'); break;
                    case 0xC: text.Append("E-"); break;
                    case 0xE: text.Append('-'); break;
                    case 0xF:
                        return double.TryParse(text.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;
                }
            }
        }
        return 0;
    }
}

/// <summary>A CFF INDEX: how many items it holds, and where each begins and ends in the program.</summary>
internal readonly record struct CffIndex(int Count, int OffsetSize, int Offsets, int DataBase, int End)
{
    public static readonly CffIndex Empty = new(0, 0, 0, 0, 0);

    /// <summary>The INDEX at <paramref name="at"/>.</summary>
    public static CffIndex Read(ReadOnlySpan<byte> data, int at)
    {
        if (at < 0 || at + 2 > data.Length) throw new InvalidDataException("A CFF INDEX lies outside the program.");

        var count = SfntBytes.U16(data, at);
        if (count == 0) return new CffIndex(0, 0, 0, 0, at + 2);

        if (at + 3 > data.Length) throw new InvalidDataException("A CFF INDEX lies outside the program.");
        int size = data[at + 2];
        if (size is < 1 or > 4) throw new InvalidDataException("A CFF INDEX's offsets are no size it allows.");

        var offsets = at + 3;
        var dataBase = offsets + ((count + 1) * size) - 1;
        if (offsets + ((count + 1) * size) > data.Length) throw new InvalidDataException("A CFF INDEX runs past the end of the program.");

        var index = new CffIndex(count, size, offsets, dataBase, 0);
        var last = index.OffsetAt(data, count);
        if (last < 1 || dataBase + last > data.Length) throw new InvalidDataException("A CFF INDEX runs past the end of the program.");
        return index with { End = dataBase + last };
    }

    /// <summary>Item <paramref name="item"/>; empty where the INDEX has no such item, or its bounds do not read.</summary>
    public ReadOnlySpan<byte> Item(ReadOnlySpan<byte> data, int item)
    {
        if (item < 0 || item >= Count) return default;

        var from = DataBase + OffsetAt(data, item);
        var to = DataBase + OffsetAt(data, item + 1);
        return from > DataBase && to >= from && to <= data.Length ? data[from..to] : default;
    }

    private int OffsetAt(ReadOnlySpan<byte> data, int item)
    {
        var at = Offsets + (item * OffsetSize);
        var value = 0;
        for (var b = 0; b < OffsetSize; b++) value = (value << 8) | data[at + b];
        return value;
    }
}
