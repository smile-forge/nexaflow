using System.Globalization;
using Nexaflow.Fonts;

namespace Nexaflow.Tests.Components.Fonts;

/// <summary>
/// Writes the font tables the library's tests read, byte for byte as the specifications lay them out: <c>head</c>; TrueType glyphs and
/// the <c>loca</c> that finds them; a CFF program, plain or CID-keyed, with its charstrings, subroutines and charset; and a <c>cmap</c> of
/// any of the formats a face may carry.
/// </summary>
internal static class FontTableWriter
{
    /// <summary>A <c>head</c> table giving <paramref name="unitsPerEm"/> and which <c>loca</c> offsets the glyphs are found by.</summary>
    public static byte[] Head(int unitsPerEm, bool longLocations = false)
    {
        var head = new Writer();
        head.Zeros(18);
        head.U16(unitsPerEm);
        head.Zeros(50 - 20);
        head.I16(longLocations ? 1 : 0);
        head.I16(0);
        return head.ToArray();
    }

    /// <summary>What a face's tables are by tag, for <see cref="FontOutlines.Read"/>; a table it does not hold is empty.</summary>
    public static Func<string, ReadOnlyMemory<byte>> Tables(params (string Tag, byte[] Data)[] tables)
    {
        var byTag = tables.ToDictionary(table => table.Tag, table => table.Data);
        return tag => byTag.TryGetValue(tag, out var data) ? data : ReadOnlyMemory<byte>.Empty;
    }

    // ── TrueType ──────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A point of a simple glyph, in font units, and whether the outline passes through it.</summary>
    public readonly record struct Point(int X, int Y, bool OnCurve = true);

    /// <summary>A simple glyph of <paramref name="contours"/>, each step written as compactly as the format allows, runs of flags repeated.</summary>
    public static byte[] SimpleGlyph(params Point[][] contours)
    {
        var points = contours.SelectMany(contour => contour).ToArray();
        var glyph = new Writer();
        glyph.I16(contours.Length);
        glyph.I16(points.Min(p => p.X));
        glyph.I16(points.Min(p => p.Y));
        glyph.I16(points.Max(p => p.X));
        glyph.I16(points.Max(p => p.Y));

        var end = -1;
        foreach (var contour in contours) glyph.U16(end += contour.Length);
        glyph.U16(0);

        var flags = new List<byte>();
        var xs = new Writer();
        var ys = new Writer();
        var (x, y) = (0, 0);
        foreach (var point in points)
        {
            var flag = point.OnCurve ? 0x01 : 0;
            flag |= Step(point.X - x, 0x02, 0x10, xs);
            flag |= Step(point.Y - y, 0x04, 0x20, ys);
            flags.Add((byte)flag);
            (x, y) = (point.X, point.Y);
        }

        for (var at = 0; at < flags.Count;)
        {
            var run = 1;
            while (at + run < flags.Count && flags[at + run] == flags[at] && run < 256) run++;
            if (run > 1)
            {
                glyph.U8(flags[at] | 0x08);
                glyph.U8(run - 1);
            }
            else glyph.U8(flags[at]);
            at += run;
        }

        glyph.Bytes(xs.ToArray());
        glyph.Bytes(ys.ToArray());
        return glyph.ToArray();
    }

    /// <summary>One step along an axis: none, a byte and its sign, or a signed word — and the flags that say which.</summary>
    private static int Step(int delta, int isByte, int sameOrPositive, Writer into)
    {
        if (delta == 0) return sameOrPositive;
        if (Math.Abs(delta) < 256)
        {
            into.U8(Math.Abs(delta));
            return isByte | (delta > 0 ? sameOrPositive : 0);
        }
        into.I16(delta);
        return 0;
    }

    /// <summary>
    /// A component of a composite glyph: <paramref name="glyph"/> placed by an offset or, with <paramref name="matchPoints"/>, by the
    /// point it lands on; scaled by one, two or four <paramref name="transform"/> values (scale; x and y scale; 2×2), each from -2 up to
    /// but not including 2, as F2Dot14 holds them.
    /// </summary>
    public static byte[] Component(int glyph, int first, int second, bool matchPoints = false, int extraFlags = 0, params double[] transform)
    {
        var flags = extraFlags | (matchPoints ? 0 : 0x0002);
        var words = matchPoints ? first > 255 || second > 255 : first is < -128 or > 127 || second is < -128 or > 127;
        if (words) flags |= 0x0001;
        flags |= transform.Length switch
        {
            0 => 0,
            1 => 0x0008,
            2 => 0x0040,
            4 => 0x0080,
            _ => throw new ArgumentException("A component is scaled by one, two or four values.", nameof(transform)),
        };

        var component = new Writer();
        component.U16(flags);
        component.U16(glyph);
        if (words)
        {
            component.I16(first);
            component.I16(second);
        }
        else
        {
            component.U8(first & 0xFF);
            component.U8(second & 0xFF);
        }
        foreach (var value in transform) component.I16((int)Math.Round(value * 16384));
        return component.ToArray();
    }

    /// <summary>A composite glyph of <paramref name="components"/>, each but the last saying more follow.</summary>
    public static byte[] CompositeGlyph(params byte[][] components)
    {
        var glyph = new Writer();
        glyph.I16(-1);
        glyph.Zeros(8);
        for (var index = 0; index < components.Length; index++)
        {
            var component = (byte[])components[index].Clone();
            if (index < components.Length - 1) component[1] |= 0x20;
            glyph.Bytes(component);
        }
        return glyph.ToArray();
    }

    /// <summary>The <c>loca</c> and <c>glyf</c> tables of <paramref name="glyphs"/>, an empty one drawing nothing.</summary>
    public static (byte[] Loca, byte[] Glyf) Glyphs(bool longLocations, params byte[][] glyphs)
    {
        var glyf = new Writer();
        var loca = new Writer();
        foreach (var glyph in glyphs)
        {
            Location(loca, glyf.Length, longLocations);
            glyf.Bytes(glyph);
            while (glyf.Length % 4 != 0) glyf.U8(0);
        }
        Location(loca, glyf.Length, longLocations);
        return (loca.ToArray(), glyf.ToArray());
    }

    private static void Location(Writer loca, int offset, bool longLocations)
    {
        if (longLocations) loca.U32((uint)offset);
        else loca.U16(offset / 2);
    }

    // ── CFF ───────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A Type 2 operator, an escaped one numbered 1200 and up.</summary>
    public readonly record struct Op(int Code)
    {
        public static readonly Op HStem = new(1), VStem = new(3), VMoveTo = new(4), RLineTo = new(5), HLineTo = new(6), VLineTo = new(7);
        public static readonly Op RRCurveTo = new(8), CallSubr = new(10), Return = new(11), EndChar = new(14), HStemHm = new(18);
        public static readonly Op HintMask = new(19), CntrMask = new(20), RMoveTo = new(21), HMoveTo = new(22), VStemHm = new(23);
        public static readonly Op RCurveLine = new(24), RLineCurve = new(25), VVCurveTo = new(26), HHCurveTo = new(27), CallGSubr = new(29);
        public static readonly Op VHCurveTo = new(30), HVCurveTo = new(31);
        public static readonly Op And = new(1203), Or = new(1204), Not = new(1205), Abs = new(1209), Add = new(1210), Sub = new(1211);
        public static readonly Op Div = new(1212), Neg = new(1214), Eq = new(1215), Drop = new(1218), Put = new(1220), Get = new(1221);
        public static readonly Op IfElse = new(1222), Mul = new(1224), Sqrt = new(1226), Dup = new(1227), Exch = new(1228);
        public static readonly Op Index = new(1229), Roll = new(1230), HFlex = new(1234), Flex = new(1235), HFlex1 = new(1236), Flex1 = new(1237);
    }

    /// <summary>A charstring of numbers (<see cref="int"/> or <see cref="double"/>), operators (<see cref="Op"/>) and raw mask bytes (<see cref="byte"/>[]).</summary>
    public static byte[] CharString(params object[] parts)
    {
        var code = new Writer();
        foreach (var part in parts)
        {
            switch (part)
            {
                case Op op when op.Code >= 1200:
                    code.U8(12);
                    code.U8(op.Code - 1200);
                    break;
                case Op op:
                    code.U8(op.Code);
                    break;
                case byte[] raw:
                    code.Bytes(raw);
                    break;
                case int number when number is >= -107 and <= 107:
                    code.U8(number + 139);
                    break;
                case int number when number is >= short.MinValue and <= short.MaxValue:
                    code.U8(28);
                    code.I16(number);
                    break;
                case int or double:
                    code.U8(255);
                    code.U32((uint)(int)Math.Round(Convert.ToDouble(part, CultureInfo.InvariantCulture) * 65536));
                    break;
                default:
                    throw new ArgumentException($"{part} is no part of a charstring.", nameof(parts));
            }
        }
        return code.ToArray();
    }

    /// <summary>
    /// A plain CFF program: its glyphs' charstrings, the subroutines they call, the matrix from its units to ems, and the charset that
    /// names its glyphs — a predefined one by its number (ISOAdobe, Expert, ExpertSubset), or the bytes of its own.
    /// </summary>
    public static byte[] Cff(byte[][] charStrings, byte[][]? localSubrs = null, byte[][]? globalSubrs = null, double[]? fontMatrix = null,
                             int predefinedCharset = 0, byte[]? charset = null)
    {
        var name = Index([[.. "Test"u8]]);
        var strings = Index([]);
        var global = Index(globalSubrs ?? []);
        var glyphs = Index(charStrings);
        var local = localSubrs is null ? [] : Index(localSubrs);

        byte[] Top(int charStringsAt, int privateSize, int privateAt, int charsetAt)
        {
            var dict = new List<(int, double[])> { (17, [charStringsAt]), (18, [privateSize, privateAt]) };
            if (fontMatrix is not null) dict.Add((1207, fontMatrix));
            if (charset is not null || predefinedCharset != 0) dict.Add((15, [charset is null ? predefinedCharset : charsetAt]));
            return Dict(dict);
        }

        byte[] Private() => localSubrs is null ? Dict([]) : Dict([(19, [Dict([(19, [0])]).Length])]);

        var privateDict = Private();
        var head = 4 + name.Length + Index([Top(0, 0, 0, 0)]).Length + strings.Length + global.Length;
        var charStringsAt = head;
        var charsetAt = charStringsAt + glyphs.Length;
        var privateAt = charsetAt + (charset?.Length ?? 0);

        var program = new Writer();
        program.Bytes([1, 0, 4, 4]);
        program.Bytes(name);
        program.Bytes(Index([Top(charStringsAt, privateDict.Length, privateAt, charsetAt)]));
        program.Bytes(strings);
        program.Bytes(global);
        program.Bytes(glyphs);
        if (charset is not null) program.Bytes(charset);
        program.Bytes(privateDict);
        program.Bytes(local);
        return program.ToArray();
    }

    /// <summary>
    /// A CID-keyed CFF program: its glyphs' charstrings, each font of its array giving its own subroutines, and the FDSelect that says
    /// which font each glyph belongs to.
    /// </summary>
    public static byte[] CidCff(byte[][] charStrings, byte[][][] fontSubrs, byte[] fdSelect, byte[][]? globalSubrs = null)
    {
        var name = Index([[.. "Test"u8]]);
        var strings = Index([]);
        var global = Index(globalSubrs ?? []);
        var glyphs = Index(charStrings);
        var privateDict = Dict([(19, [Dict([(19, [0])]).Length])]);
        var locals = fontSubrs.Select(Index).ToArray();

        byte[] Top(int charStringsAt, int fdArrayAt, int fdSelectAt) =>
            Dict([(1230, [0, 0, 0]), (17, [charStringsAt]), (1236, [fdArrayAt]), (1237, [fdSelectAt])]);

        byte[] FontArray(int privatesAt)
        {
            var fonts = new byte[fontSubrs.Length][];
            var at = privatesAt;
            for (var font = 0; font < fonts.Length; font++)
            {
                fonts[font] = Dict([(18, [privateDict.Length, at])]);
                at += privateDict.Length + locals[font].Length;
            }
            return Index(fonts);
        }

        var charStringsAt = 4 + name.Length + Index([Top(0, 0, 0)]).Length + strings.Length + global.Length;
        var fdSelectAt = charStringsAt + glyphs.Length;
        var fdArrayAt = fdSelectAt + fdSelect.Length;
        var privatesAt = fdArrayAt + FontArray(0).Length;

        var program = new Writer();
        program.Bytes([1, 0, 4, 4]);
        program.Bytes(name);
        program.Bytes(Index([Top(charStringsAt, fdArrayAt, fdSelectAt)]));
        program.Bytes(strings);
        program.Bytes(global);
        program.Bytes(glyphs);
        program.Bytes(fdSelect);
        program.Bytes(FontArray(privatesAt));
        for (var font = 0; font < fontSubrs.Length; font++)
        {
            program.Bytes(privateDict);
            program.Bytes(locals[font]);
        }
        return program.ToArray();
    }

    /// <summary>An FDSelect of format 0: each glyph's font, in glyph order.</summary>
    public static byte[] FontSelect0(params byte[] fonts) => [0, .. fonts];

    /// <summary>An FDSelect of format 3: ranges of glyphs, each from its first glyph to the next range's, and the font they belong to.</summary>
    public static byte[] FontSelect3(int glyphCount, params (int First, int Font)[] ranges)
    {
        var select = new Writer();
        select.U8(3);
        select.U16(ranges.Length);
        foreach (var (first, font) in ranges)
        {
            select.U16(first);
            select.U8(font);
        }
        select.U16(glyphCount);
        return select.ToArray();
    }

    /// <summary>A CFF INDEX of <paramref name="items"/>, its offsets four bytes wide.</summary>
    public static byte[] Index(byte[][] items)
    {
        var index = new Writer();
        index.U16(items.Length);
        if (items.Length == 0) return index.ToArray();

        index.U8(4);
        var offset = 1u;
        index.U32(offset);
        foreach (var item in items) index.U32(offset += (uint)item.Length);
        foreach (var item in items) index.Bytes(item);
        return index.ToArray();
    }

    /// <summary>A DICT: each operator after its operands — whole numbers five bytes wide, so a DICT's size never depends on its offsets.</summary>
    private static byte[] Dict(List<(int Op, double[] Operands)> entries)
    {
        var dict = new Writer();
        foreach (var (op, operands) in entries)
        {
            foreach (var operand in operands)
            {
                if (operand == Math.Floor(operand) && Math.Abs(operand) < int.MaxValue)
                {
                    dict.U8(29);
                    dict.U32((uint)(int)operand);
                }
                else Real(dict, operand);
            }
            if (op >= 1200)
            {
                dict.U8(12);
                dict.U8(op - 1200);
            }
            else dict.U8(op);
        }
        return dict.ToArray();
    }

    /// <summary>A real operand, a nibble a character.</summary>
    private static void Real(Writer dict, double value)
    {
        var text = value.ToString("R", CultureInfo.InvariantCulture).Replace("E-", "c").Replace("E+", "b").Replace("E", "b");
        var nibbles = new List<int>();
        foreach (var c in text)
        {
            nibbles.Add(c switch
            {
                >= '0' and <= '9' => c - '0',
                '.' => 0xA,
                'b' => 0xB,
                'c' => 0xC,
                '-' => 0xE,
                _ => throw new ArgumentException($"{value} is no real a DICT holds.", nameof(value)),
            });
        }
        nibbles.Add(0xF);
        if (nibbles.Count % 2 == 1) nibbles.Add(0xF);

        dict.U8(30);
        for (var at = 0; at < nibbles.Count; at += 2) dict.U8((nibbles[at] << 4) | nibbles[at + 1]);
    }

    // ── cmap ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A <c>cmap</c> of <paramref name="subtables"/>, each under its platform and encoding.</summary>
    public static byte[] CharacterMap(params (int Platform, int Encoding, byte[] Subtable)[] subtables)
    {
        var cmap = new Writer();
        cmap.U16(0);
        cmap.U16(subtables.Length);
        var at = 4 + (8 * subtables.Length);
        foreach (var (platform, encoding, subtable) in subtables)
        {
            cmap.U16(platform);
            cmap.U16(encoding);
            cmap.U32((uint)at);
            at += subtable.Length;
        }
        foreach (var (_, _, subtable) in subtables) cmap.Bytes(subtable);
        return cmap.ToArray();
    }

    /// <summary>A format 0 subtable: a glyph for each of the first 256 codes.</summary>
    public static byte[] Format0(IReadOnlyDictionary<int, byte> glyphs)
    {
        var table = new Writer();
        table.U16(0);
        table.U16(6 + 256);
        table.U16(0);
        for (var code = 0; code < 256; code++) table.U8(glyphs.TryGetValue(code, out var glyph) ? glyph : 0);
        return table.ToArray();
    }

    /// <summary>
    /// A format 4 subtable of <paramref name="segments"/>: each a run of characters mapped by a delta, or — given its glyphs — through
    /// the glyph array; the closing <c>0xFFFF</c> segment is added.
    /// </summary>
    public static byte[] Format4(params (int Start, int End, int Delta, ushort[]? Glyphs)[] segments)
    {
        var all = segments.Append((0xFFFF, 0xFFFF, 1, null)).ToArray();
        var count = all.Length;
        var glyphArray = new List<ushort>();
        var ranges = new int[count];
        for (var segment = 0; segment < count; segment++)
        {
            if (all[segment].Glyphs is not { } glyphs) continue;
            ranges[segment] = (2 * (count - segment)) + (2 * glyphArray.Count);
            glyphArray.AddRange(glyphs);
        }

        var table = new Writer();
        table.U16(4);
        table.U16(16 + (8 * count) + (2 * glyphArray.Count));
        table.U16(0);
        table.U16(2 * count);
        table.Zeros(6);
        foreach (var segment in all) table.U16(segment.End);
        table.U16(0);
        foreach (var segment in all) table.U16(segment.Start);
        foreach (var segment in all) table.U16(segment.Delta & 0xFFFF);
        foreach (var range in ranges) table.U16(range);
        foreach (var glyph in glyphArray) table.U16(glyph);
        return table.ToArray();
    }

    /// <summary>A format 6 subtable: a glyph for each character from <paramref name="first"/> on.</summary>
    public static byte[] Format6(int first, params ushort[] glyphs)
    {
        var table = new Writer();
        table.U16(6);
        table.U16(10 + (2 * glyphs.Length));
        table.U16(0);
        table.U16(first);
        table.U16(glyphs.Length);
        foreach (var glyph in glyphs) table.U16(glyph);
        return table.ToArray();
    }

    /// <summary>A format 12 subtable of groups: each a run of characters mapped to a run of glyphs.</summary>
    public static byte[] Format12(params (int Start, int End, int Glyph)[] groups)
    {
        var table = new Writer();
        table.U16(12);
        table.U16(0);
        table.U32((uint)(16 + (12 * groups.Length)));
        table.U32(0);
        table.U32((uint)groups.Length);
        foreach (var (start, end, glyph) in groups)
        {
            table.U32((uint)start);
            table.U32((uint)end);
            table.U32((uint)glyph);
        }
        return table.ToArray();
    }

    /// <summary>Big-endian bytes, as a font's tables hold them.</summary>
    private sealed class Writer
    {
        private readonly List<byte> _bytes = [];

        public int Length => _bytes.Count;

        public void U8(int value) => _bytes.Add((byte)value);

        public void U16(int value)
        {
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)value);
        }

        public void I16(int value) => U16(value & 0xFFFF);

        public void U32(uint value)
        {
            U16((int)(value >> 16));
            U16((int)(value & 0xFFFF));
        }

        public void Zeros(int count) => _bytes.AddRange(new byte[count]);

        public void Bytes(byte[] bytes) => _bytes.AddRange(bytes);

        public byte[] ToArray() => [.. _bytes];
    }
}
