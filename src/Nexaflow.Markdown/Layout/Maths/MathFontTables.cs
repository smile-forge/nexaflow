using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace Nexaflow.Markdown.Layout.Maths;

/// <summary>
/// A medium that reads the OpenType tables of the fonts its faces are set from — what a typesetter reads a maths face's own constants,
/// larger glyphs and glyph boxes from (<see cref="MathFontTables"/>). A medium that is not one sets formulas by constants of its own making.
/// </summary>
public interface ILayoutFontTables
{
    /// <summary>
    /// The bytes of the table <paramref name="tag"/> — <c>MATH</c>, <c>cmap</c>, <c>glyf</c> — of the font <paramref name="face"/> is set from, as
    /// the font holds them; empty where it has no such table.
    /// </summary>
    ReadOnlyMemory<byte> Table(LayoutFace face, string tag);
}

/// <summary>
/// The constants of a maths face's MATH table (ISO/IEC 14496-22 7.3.6.2) held as values with a device table each, in the order the table
/// holds them after its four leading ones.
/// </summary>
internal enum MathConstant
{
    MathLeading,
    AxisHeight,
    AccentBaseHeight,
    FlattenedAccentBaseHeight,
    SubscriptShiftDown,
    SubscriptTopMax,
    SubscriptBaselineDropMin,
    SuperscriptShiftUp,
    SuperscriptShiftUpCramped,
    SuperscriptBottomMin,
    SuperscriptBaselineDropMax,
    SubSuperscriptGapMin,
    SuperscriptBottomMaxWithSubscript,
    SpaceAfterScript,
    UpperLimitGapMin,
    UpperLimitBaselineRiseMin,
    LowerLimitGapMin,
    LowerLimitBaselineDropMin,
    StackTopShiftUp,
    StackTopDisplayStyleShiftUp,
    StackBottomShiftDown,
    StackBottomDisplayStyleShiftDown,
    StackGapMin,
    StackDisplayStyleGapMin,
    StretchStackTopShiftUp,
    StretchStackBottomShiftDown,
    StretchStackGapAboveMin,
    StretchStackGapBelowMin,
    FractionNumeratorShiftUp,
    FractionNumeratorDisplayStyleShiftUp,
    FractionDenominatorShiftDown,
    FractionDenominatorDisplayStyleShiftDown,
    FractionNumeratorGapMin,
    FractionNumDisplayStyleGapMin,
    FractionRuleThickness,
    FractionDenominatorGapMin,
    FractionDenomDisplayStyleGapMin,
    SkewedFractionHorizontalGap,
    SkewedFractionVerticalGap,
    OverbarVerticalGap,
    OverbarRuleThickness,
    OverbarExtraAscender,
    UnderbarVerticalGap,
    UnderbarRuleThickness,
    UnderbarExtraDescender,
    RadicalVerticalGap,
    RadicalDisplayStyleVerticalGap,
    RadicalRuleThickness,
    RadicalExtraAscender,
    RadicalKernBeforeDegree,
    RadicalKernAfterDegree,
}

/// <summary>A larger form of a glyph a maths face offers, and how long it is the way it grows, in design units.</summary>
internal readonly record struct MathGlyphVariant(ushort Glyph, int Advance);

/// <summary>
/// One part a glyph is built from to any length: the glyph, how much of either end may overlap its neighbours, how long it is the way it
/// grows, and whether it is an extender, repeated as often as the length needs — in design units.
/// </summary>
internal readonly record struct MathGlyphPart(ushort Glyph, int StartConnector, int EndConnector, int FullAdvance, bool Extender);

/// <summary>How a glyph is built from parts to any length — bottom to top, or left to right — and the italic correction of what is built.</summary>
internal sealed record MathGlyphAssembly(int ItalicCorrection, IReadOnlyList<MathGlyphPart> Parts);

/// <summary>A glyph's box as its outline reaches, in design units, its origin on the baseline.</summary>
internal readonly record struct MathGlyphBounds(int XMin, int YMin, int XMax, int YMax);

/// <summary>
/// What a maths face's own OpenType tables say: its MATH table (ISO/IEC 14496-22 7.3.6) — the constants formulas are set by, each glyph's
/// italic correction and where an accent over it attaches, the larger forms of a glyph and how one is built from parts to any length — read
/// with the character map that finds a character's glyph, the advances, and the boxes the glyphs' outlines reach (<c>glyf</c>, where the face
/// is drawn by TrueType outlines). Everything is in design units, <see cref="UnitsPerEm"/> to the em; nothing is read until it is asked for,
/// and what is read is kept. A table that does not read as its format says answers nothing rather than anything wrong.
/// </summary>
internal sealed class MathFontTables
{
    private readonly ReadOnlyMemory<byte> _math;
    private readonly ReadOnlyMemory<byte> _hmtx;
    private readonly ReadOnlyMemory<byte> _loca;
    private readonly ReadOnlyMemory<byte> _glyf;
    private readonly ReadOnlyMemory<byte> _cmap;
    private readonly int _characters;
    private readonly int _characterFormat;
    private readonly int _horizontalMetrics;
    private readonly bool _longOffsets;
    private readonly int[] _constants = new int[(int)MathConstant.RadicalKernAfterDegree + 1];

    private readonly ConcurrentDictionary<int, ushort> _glyphs = new();
    private readonly ConcurrentDictionary<(ushort Glyph, bool Vertical), (IReadOnlyList<MathGlyphVariant> Variants, MathGlyphAssembly? Assembly)> _constructions = new();

    private readonly int _italics;
    private readonly int _accents;
    private readonly int _variants;

    private MathFontTables(ReadOnlyMemory<byte> math, ReadOnlyMemory<byte> head, ReadOnlyMemory<byte> hhea, ReadOnlyMemory<byte> hmtx,
                           ReadOnlyMemory<byte> cmap, ReadOnlyMemory<byte> loca, ReadOnlyMemory<byte> glyf)
    {
        _math = math;
        _hmtx = hmtx;
        _cmap = cmap;
        _loca = loca;
        _glyf = glyf;

        var headSpan = head.Span;
        UnitsPerEm = Math.Max(16, (int)U16(headSpan, 18));
        _longOffsets = I16(headSpan, 50) == 1;
        var header = hhea.Span;
        _horizontalMetrics = U16(header, 34);
        LineSpacing = Math.Max(0, I16(header, 4) - I16(header, 6) + I16(header, 8));
        (_characters, _characterFormat) = CharacterMap(cmap.Span);

        var span = math.Span;
        var constants = U16(span, 4);
        if (constants > 0)
        {
            ScriptPercentScaleDown = I16(span, constants);
            ScriptScriptPercentScaleDown = I16(span, constants + 2);
            DelimitedSubFormulaMinHeight = U16(span, constants + 4);
            DisplayOperatorMinHeight = U16(span, constants + 6);
            for (var at = 0; at < _constants.Length; at++) _constants[at] = I16(span, constants + 8 + (4 * at));
            RadicalDegreeBottomRaisePercent = I16(span, constants + 8 + (4 * _constants.Length));
        }

        var info = U16(span, 6);
        if (info > 0)
        {
            _italics = Offset(span, info, U16(span, info));
            _accents = Offset(span, info, U16(span, info + 2));
        }

        _variants = Offset(span, 0, U16(span, 8));
        if (_variants > 0) MinConnectorOverlap = U16(span, _variants);
    }

    /// <summary>
    /// The tables of the face <paramref name="table"/> reads from, by their tags — or null where it has no MATH table, and so is no face
    /// formulas are set in.
    /// </summary>
    public static MathFontTables? Read(Func<string, ReadOnlyMemory<byte>> table)
    {
        var math = table("MATH");
        var head = table("head");
        if (math.Length < 10 || head.Length < 54) return null;

        return new MathFontTables(math, head, table("hhea"), table("hmtx"), table("cmap"), table("loca"), table("glyf"));
    }

    /// <summary>How many design units make the em.</summary>
    public int UnitsPerEm { get; }

    /// <summary>How far apart the face's lines stand, as its horizontal header says: its ascender, descender and line gap together.</summary>
    public int LineSpacing { get; }

    /// <summary>How large a script is set, in percent of what it is a script of.</summary>
    public int ScriptPercentScaleDown { get; }

    /// <summary>How large a script of a script is set, in percent of the text it is a script of.</summary>
    public int ScriptScriptPercentScaleDown { get; }

    /// <summary>How tall what delimiters hold must be before they grow with it.</summary>
    public int DelimitedSubFormulaMinHeight { get; }

    /// <summary>The least height of an n-ary operator set in a display.</summary>
    public int DisplayOperatorMinHeight { get; }

    /// <summary>How high a radical's degree stands, in percent of the radical's height from its bottom.</summary>
    public int RadicalDegreeBottomRaisePercent { get; }

    /// <summary>The least two parts of a glyph built from them overlap.</summary>
    public int MinConnectorOverlap { get; }

    /// <summary>The constant <paramref name="constant"/>.</summary>
    public int this[MathConstant constant] => _constants[(int)constant];

    /// <summary>The glyph <paramref name="codepoint"/> is drawn with — nought where the face has none.</summary>
    public ushort Glyph(int codepoint) => _glyphs.GetOrAdd(codepoint, static (character, tables) => tables.Mapped(character), this);

    /// <summary>How far <paramref name="glyph"/> moves what follows it.</summary>
    public int Advance(ushort glyph)
    {
        if (_horizontalMetrics == 0) return 0;

        return U16(_hmtx.Span, 4 * Math.Min((int)glyph, _horizontalMetrics - 1));
    }

    /// <summary>The box <paramref name="glyph"/>'s outline reaches — none for a glyph drawing nothing — or null where the face holds no TrueType outlines.</summary>
    public MathGlyphBounds? Bounds(ushort glyph)
    {
        if (_loca.IsEmpty || _glyf.IsEmpty) return null;

        var loca = _loca.Span;
        int from, to;
        if (_longOffsets)
        {
            from = (int)Math.Min(U32(loca, 4 * glyph), int.MaxValue);
            to = (int)Math.Min(U32(loca, (4 * glyph) + 4), int.MaxValue);
        }
        else
        {
            from = 2 * U16(loca, 2 * glyph);
            to = 2 * U16(loca, (2 * glyph) + 2);
        }

        if (to <= from) return new MathGlyphBounds(0, 0, 0, 0);

        var glyf = _glyf.Span;
        if (from + 10 > glyf.Length) return null;

        return new MathGlyphBounds(I16(glyf, from + 2), I16(glyf, from + 4), I16(glyf, from + 6), I16(glyf, from + 8));
    }

    /// <summary>How far past its advance what is set after <paramref name="glyph"/> as its superscript moves — nought where the face says nothing.</summary>
    public int ItalicCorrection(ushort glyph) => Covered(_italics, glyph) is { } value ? value : 0;

    /// <summary>Where along <paramref name="glyph"/> an accent over it attaches — null where the face says nothing.</summary>
    public int? TopAccent(ushort glyph) => Covered(_accents, glyph);

    /// <summary>The larger forms of <paramref name="glyph"/> the face offers, growing <paramref name="vertical"/>ly or across, smallest first.</summary>
    public IReadOnlyList<MathGlyphVariant> Variants(ushort glyph, bool vertical) => Construction(glyph, vertical).Variants;

    /// <summary>How <paramref name="glyph"/> is built from parts to any length, or null where it is not.</summary>
    public MathGlyphAssembly? Assembly(ushort glyph, bool vertical) => Construction(glyph, vertical).Assembly;

    private (IReadOnlyList<MathGlyphVariant> Variants, MathGlyphAssembly? Assembly) Construction(ushort glyph, bool vertical) =>
        _constructions.GetOrAdd((glyph, vertical), static (key, tables) => tables.ReadConstruction(key.Glyph, key.Vertical), this);

    private (IReadOnlyList<MathGlyphVariant>, MathGlyphAssembly?) ReadConstruction(ushort glyph, bool vertical)
    {
        if (_variants <= 0) return ([], null);

        var span = _math.Span;
        var verticalCount = U16(span, _variants + 6);
        var coverage = Offset(span, _variants, U16(span, _variants + (vertical ? 2 : 4)));
        var index = CoverageIndex(span, coverage, glyph);
        if (index < 0) return ([], null);

        var at = _variants + 10 + (2 * ((vertical ? 0 : verticalCount) + index));
        var construction = Offset(span, _variants, U16(span, at));
        if (construction <= 0) return ([], null);

        var count = U16(span, construction + 2);
        var variants = new List<MathGlyphVariant>(count);
        for (var variant = 0; variant < count; variant++)
        {
            var record = construction + 4 + (4 * variant);
            if (record + 4 > span.Length) break;
            variants.Add(new MathGlyphVariant(U16(span, record), U16(span, record + 2)));
        }

        MathGlyphAssembly? assembly = null;
        var assemblyAt = Offset(span, construction, U16(span, construction));
        if (assemblyAt > 0)
        {
            var parts = new List<MathGlyphPart>();
            var partCount = U16(span, assemblyAt + 4);
            for (var part = 0; part < partCount; part++)
            {
                var record = assemblyAt + 6 + (10 * part);
                if (record + 10 > span.Length) break;
                parts.Add(new MathGlyphPart(U16(span, record), U16(span, record + 2), U16(span, record + 4), U16(span, record + 6),
                                            (U16(span, record + 8) & 1) != 0));
            }

            if (parts.Count > 0) assembly = new MathGlyphAssembly(I16(span, assemblyAt), parts);
        }

        return (variants, assembly);
    }

    /// <summary>The value a table of values by coverage (<c>MathItalicsCorrectionInfo</c>, <c>MathTopAccentAttachment</c>) holds for <paramref name="glyph"/>.</summary>
    private int? Covered(int table, ushort glyph)
    {
        if (table <= 0) return null;

        var span = _math.Span;
        var index = CoverageIndex(span, Offset(span, table, U16(span, table)), glyph);
        if (index < 0 || index >= U16(span, table + 2)) return null;

        return I16(span, table + 4 + (4 * index));
    }

    /// <summary>Where <paramref name="glyph"/> stands in the coverage table at <paramref name="coverage"/>, or -1 where it is not covered.</summary>
    private static int CoverageIndex(ReadOnlySpan<byte> span, int coverage, ushort glyph)
    {
        if (coverage <= 0) return -1;

        var format = U16(span, coverage);
        var count = U16(span, coverage + 2);
        var (low, high) = (0, count - 1);

        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            if (format == 1)
            {
                var found = U16(span, coverage + 4 + (2 * middle));
                if (found == glyph) return middle;
                if (found < glyph) low = middle + 1;
                else high = middle - 1;
            }
            else if (format == 2)
            {
                var range = coverage + 4 + (6 * middle);
                var start = U16(span, range);
                var end = U16(span, range + 2);
                if (glyph < start) high = middle - 1;
                else if (glyph > end) low = middle + 1;
                else return U16(span, range + 4) + (glyph - start);
            }
            else return -1;
        }

        return -1;
    }

    /// <summary>Where the character map's best subtable for Unicode stands, and its format: a full repertoire's (format 12) first, else the basic plane's (format 4).</summary>
    private static (int At, int Format) CharacterMap(ReadOnlySpan<byte> cmap)
    {
        var tables = U16(cmap, 2);
        (int At, int Format) best = (0, 0);
        var rank = 0;

        for (var index = 0; index < tables; index++)
        {
            var record = 4 + (8 * index);
            var platform = U16(cmap, record);
            var encoding = U16(cmap, record + 2);
            var at = (int)Math.Min(U32(cmap, record + 4), int.MaxValue);
            if (at <= 0 || at + 4 > cmap.Length) continue;

            var format = U16(cmap, at);
            var unicode = platform == 0 || (platform == 3 && encoding is 1 or 10);
            if (!unicode) continue;

            var ranked = format switch
            {
                12 => 2,
                4 => 1,
                _ => 0,
            };

            if (ranked > rank)
            {
                rank = ranked;
                best = (at, format);
            }
        }

        return best;
    }

    private ushort Mapped(int codepoint)
    {
        var cmap = _cmap.Span;
        var at = _characters;
        if (at <= 0) return 0;

        if (_characterFormat == 12)
        {
            var groups = (int)Math.Min(U32(cmap, at + 12), int.MaxValue);
            var (low, high) = (0, groups - 1);
            while (low <= high)
            {
                var middle = (low + high) >>> 1;
                var group = at + 16 + (12 * middle);
                var start = U32(cmap, group);
                var end = U32(cmap, group + 4);
                if (codepoint < start) high = middle - 1;
                else if (codepoint > end) low = middle + 1;
                else return (ushort)(U32(cmap, group + 8) + (uint)(codepoint - start));
            }

            return 0;
        }

        if (_characterFormat != 4 || codepoint > 0xFFFF) return 0;

        var segmentsTwice = U16(cmap, at + 6);
        var segments = segmentsTwice / 2;
        var ends = at + 14;
        var starts = ends + segmentsTwice + 2;
        var deltas = starts + segmentsTwice;
        var ranges = deltas + segmentsTwice;

        var (first, last) = (0, segments - 1);
        while (first <= last)
        {
            var middle = (first + last) >>> 1;
            var end = U16(cmap, ends + (2 * middle));
            var start = U16(cmap, starts + (2 * middle));
            if (codepoint > end) first = middle + 1;
            else if (codepoint < start) last = middle - 1;
            else
            {
                var delta = U16(cmap, deltas + (2 * middle));
                var rangeAt = ranges + (2 * middle);
                var range = U16(cmap, rangeAt);
                if (range == 0) return (ushort)((codepoint + delta) & 0xFFFF);

                var glyph = U16(cmap, rangeAt + range + (2 * (codepoint - start)));
                return glyph == 0 ? (ushort)0 : (ushort)((glyph + delta) & 0xFFFF);
            }
        }

        return 0;
    }

    /// <summary>An offset written from <paramref name="from"/>, where it is written at all — else nought, for none.</summary>
    private static int Offset(ReadOnlySpan<byte> span, int from, int offset) => offset == 0 || from + offset >= span.Length ? 0 : from + offset;

    private static ushort U16(ReadOnlySpan<byte> span, int at) =>
        at >= 0 && at + 2 <= span.Length ? BinaryPrimitives.ReadUInt16BigEndian(span[at..]) : (ushort)0;

    private static short I16(ReadOnlySpan<byte> span, int at) =>
        at >= 0 && at + 2 <= span.Length ? BinaryPrimitives.ReadInt16BigEndian(span[at..]) : (short)0;

    private static uint U32(ReadOnlySpan<byte> span, int at) =>
        at >= 0 && at + 4 <= span.Length ? BinaryPrimitives.ReadUInt32BigEndian(span[at..]) : 0u;
}
