using System.Collections.Concurrent;
using static Nexaflow.Fonts.SfntBytes;

namespace Nexaflow.Fonts;

/// <summary>
/// A maths face's MATH table (ISO/IEC 14496-22 7.3.6): the constants formulas are set by, each glyph's italic correction and where an accent
/// over it attaches, and the larger forms of a glyph and how one is built from parts to any length — in design units. Nothing is read until
/// it is asked for, and what is read is kept. A table that does not read as its format says answers nothing rather than anything wrong.
/// </summary>
public sealed class MathTable
{
    private readonly ReadOnlyMemory<byte> _math;
    private readonly int[] _constants = new int[(int)MathConstant.RadicalKernAfterDegree + 1];
    private readonly ConcurrentDictionary<(ushort Glyph, bool Vertical), (IReadOnlyList<MathGlyphVariant> Variants, MathGlyphAssembly? Assembly)> _constructions = new();

    private readonly int _italics;
    private readonly int _accents;
    private readonly int _variants;

    private MathTable(ReadOnlyMemory<byte> math)
    {
        _math = math;

        var span = math.Span;
        var constants = U16OrZero(span, 4);
        if (constants > 0)
        {
            ScriptPercentScaleDown = I16OrZero(span, constants);
            ScriptScriptPercentScaleDown = I16OrZero(span, constants + 2);
            DelimitedSubFormulaMinHeight = U16OrZero(span, constants + 4);
            DisplayOperatorMinHeight = U16OrZero(span, constants + 6);
            for (var at = 0; at < _constants.Length; at++) _constants[at] = I16OrZero(span, constants + 8 + (4 * at));
            RadicalDegreeBottomRaisePercent = I16OrZero(span, constants + 8 + (4 * _constants.Length));
        }

        var info = U16OrZero(span, 6);
        if (info > 0)
        {
            _italics = Offset(span, info, U16OrZero(span, info));
            _accents = Offset(span, info, U16OrZero(span, info + 2));
        }

        _variants = Offset(span, 0, U16OrZero(span, 8));
        if (_variants > 0) MinConnectorOverlap = U16OrZero(span, _variants);
    }

    /// <summary>The table <paramref name="math"/> holds — or null where it is too short to be one.</summary>
    public static MathTable? Read(ReadOnlyMemory<byte> math) => math.Length < 10 ? null : new MathTable(math);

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

    /// <summary>How far past its advance what is set after <paramref name="glyph"/> as its superscript moves — nought where the face says nothing.</summary>
    public int ItalicCorrection(ushort glyph) => Covered(_italics, glyph) is { } value ? value : 0;

    /// <summary>Where along <paramref name="glyph"/> an accent over it attaches — null where the face says nothing.</summary>
    public int? TopAccent(ushort glyph) => Covered(_accents, glyph);

    /// <summary>The larger forms of <paramref name="glyph"/> the face offers, growing <paramref name="vertical"/>ly or across, smallest first.</summary>
    public IReadOnlyList<MathGlyphVariant> Variants(ushort glyph, bool vertical) => Construction(glyph, vertical).Variants;

    /// <summary>How <paramref name="glyph"/> is built from parts to any length, or null where it is not.</summary>
    public MathGlyphAssembly? Assembly(ushort glyph, bool vertical) => Construction(glyph, vertical).Assembly;

    private (IReadOnlyList<MathGlyphVariant> Variants, MathGlyphAssembly? Assembly) Construction(ushort glyph, bool vertical) =>
        _constructions.GetOrAdd((glyph, vertical), static (key, table) => table.ReadConstruction(key.Glyph, key.Vertical), this);

    private (IReadOnlyList<MathGlyphVariant>, MathGlyphAssembly?) ReadConstruction(ushort glyph, bool vertical)
    {
        if (_variants <= 0) return ([], null);

        var span = _math.Span;
        var verticalCount = U16OrZero(span, _variants + 6);
        var coverage = Offset(span, _variants, U16OrZero(span, _variants + (vertical ? 2 : 4)));
        var index = CoverageIndex(span, coverage, glyph);
        if (index < 0) return ([], null);

        var at = _variants + 10 + (2 * ((vertical ? 0 : verticalCount) + index));
        var construction = Offset(span, _variants, U16OrZero(span, at));
        if (construction <= 0) return ([], null);

        var count = U16OrZero(span, construction + 2);
        var variants = new List<MathGlyphVariant>(count);
        for (var variant = 0; variant < count; variant++)
        {
            var record = construction + 4 + (4 * variant);
            if (record + 4 > span.Length) break;
            variants.Add(new MathGlyphVariant(U16OrZero(span, record), U16OrZero(span, record + 2)));
        }

        MathGlyphAssembly? assembly = null;
        var assemblyAt = Offset(span, construction, U16OrZero(span, construction));
        if (assemblyAt > 0)
        {
            var parts = new List<MathGlyphPart>();
            var partCount = U16OrZero(span, assemblyAt + 4);
            for (var part = 0; part < partCount; part++)
            {
                var record = assemblyAt + 6 + (10 * part);
                if (record + 10 > span.Length) break;
                parts.Add(new MathGlyphPart(U16OrZero(span, record), U16OrZero(span, record + 2), U16OrZero(span, record + 4), U16OrZero(span, record + 6),
                                            (U16OrZero(span, record + 8) & 1) != 0));
            }

            if (parts.Count > 0) assembly = new MathGlyphAssembly(I16OrZero(span, assemblyAt), parts);
        }

        return (variants, assembly);
    }

    /// <summary>The value a table of values by coverage (<c>MathItalicsCorrectionInfo</c>, <c>MathTopAccentAttachment</c>) holds for <paramref name="glyph"/>.</summary>
    private int? Covered(int table, ushort glyph)
    {
        if (table <= 0) return null;

        var span = _math.Span;
        var index = CoverageIndex(span, Offset(span, table, U16OrZero(span, table)), glyph);
        if (index < 0 || index >= U16OrZero(span, table + 2)) return null;

        return I16OrZero(span, table + 4 + (4 * index));
    }

    /// <summary>Where <paramref name="glyph"/> stands in the coverage table at <paramref name="coverage"/>, or -1 where it is not covered.</summary>
    private static int CoverageIndex(ReadOnlySpan<byte> span, int coverage, ushort glyph)
    {
        if (coverage <= 0) return -1;

        var format = U16OrZero(span, coverage);
        var count = U16OrZero(span, coverage + 2);
        var (low, high) = (0, count - 1);

        while (low <= high)
        {
            var middle = (low + high) >>> 1;
            if (format == 1)
            {
                var found = U16OrZero(span, coverage + 4 + (2 * middle));
                if (found == glyph) return middle;
                if (found < glyph) low = middle + 1;
                else high = middle - 1;
            }
            else if (format == 2)
            {
                var range = coverage + 4 + (6 * middle);
                var start = U16OrZero(span, range);
                var end = U16OrZero(span, range + 2);
                if (glyph < start) high = middle - 1;
                else if (glyph > end) low = middle + 1;
                else return U16OrZero(span, range + 4) + (glyph - start);
            }
            else return -1;
        }

        return -1;
    }

    /// <summary>An offset written from <paramref name="from"/>, where it is written at all — else nought, for none.</summary>
    private static int Offset(ReadOnlySpan<byte> span, int from, int offset) => offset == 0 || from + offset >= span.Length ? 0 : from + offset;
}
