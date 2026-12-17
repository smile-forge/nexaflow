using System.Collections.Concurrent;
using Nexaflow.Fonts;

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
/// What a maths face's own OpenType tables say, as a typesetter asks it: its MATH table (<see cref="MathTable"/>), read with the character
/// map that finds a character's glyph, the advances, and the boxes the glyphs' outlines reach (<c>glyf</c>, where the face is drawn by
/// TrueType outlines). Everything is in design units, <see cref="UnitsPerEm"/> to the em; a glyph's character is looked up once and kept.
/// </summary>
internal sealed class MathFontTables
{
    private readonly MathTable _math;
    private readonly ReadOnlyMemory<byte> _hmtx;
    private readonly CharacterMapTable _characters;
    private readonly TrueTypeGlyphs? _outlines;
    private readonly int _horizontalMetrics;
    private readonly ConcurrentDictionary<int, ushort> _glyphs = new();

    private MathFontTables(MathTable math, ReadOnlyMemory<byte> head, ReadOnlyMemory<byte> hhea, ReadOnlyMemory<byte> hmtx,
                           ReadOnlyMemory<byte> cmap, ReadOnlyMemory<byte> loca, ReadOnlyMemory<byte> glyf)
    {
        _math = math;
        _hmtx = hmtx;
        _characters = CharacterMapTable.Read(cmap);

        var headSpan = head.Span;
        UnitsPerEm = Math.Max(16, HeadFields.UnitsPerEm(headSpan));
        _outlines = TrueTypeGlyphs.Read(loca, glyf, HeadFields.LongLocations(headSpan));

        var header = hhea.Span;
        _horizontalMetrics = HheaFields.HasMetricCount(header) ? HheaFields.MetricCount(header) : 0;
        LineSpacing = HheaFields.HasLineGap(header)
            ? Math.Max(0, HheaFields.Ascender(header) - HheaFields.Descender(header) + HheaFields.LineGap(header))
            : 0;
    }

    /// <summary>
    /// The tables of the face <paramref name="table"/> reads from, by their tags — or null where it has no MATH table, and so is no face
    /// formulas are set in.
    /// </summary>
    public static MathFontTables? Read(Func<string, ReadOnlyMemory<byte>> table)
    {
        var head = table("head");
        if (!HeadFields.HasLocationFormat(head.Span) || MathTable.Read(table("MATH")) is not { } math) return null;

        return new MathFontTables(math, head, table("hhea"), table("hmtx"), table("cmap"), table("loca"), table("glyf"));
    }

    /// <summary>How many design units make the em.</summary>
    public int UnitsPerEm { get; }

    /// <summary>How far apart the face's lines stand, as its horizontal header says: its ascender, descender and line gap together.</summary>
    public int LineSpacing { get; }

    /// <summary>How large a script is set, in percent of what it is a script of.</summary>
    public int ScriptPercentScaleDown => _math.ScriptPercentScaleDown;

    /// <summary>How large a script of a script is set, in percent of the text it is a script of.</summary>
    public int ScriptScriptPercentScaleDown => _math.ScriptScriptPercentScaleDown;

    /// <summary>How tall what delimiters hold must be before they grow with it.</summary>
    public int DelimitedSubFormulaMinHeight => _math.DelimitedSubFormulaMinHeight;

    /// <summary>The least height of an n-ary operator set in a display.</summary>
    public int DisplayOperatorMinHeight => _math.DisplayOperatorMinHeight;

    /// <summary>How high a radical's degree stands, in percent of the radical's height from its bottom.</summary>
    public int RadicalDegreeBottomRaisePercent => _math.RadicalDegreeBottomRaisePercent;

    /// <summary>The least two parts of a glyph built from them overlap.</summary>
    public int MinConnectorOverlap => _math.MinConnectorOverlap;

    /// <summary>The constant <paramref name="constant"/>.</summary>
    public int this[MathConstant constant] => _math[constant];

    /// <summary>The glyph <paramref name="codepoint"/> is drawn with — nought where the face has none.</summary>
    public ushort Glyph(int codepoint) => _glyphs.GetOrAdd(codepoint, static (character, map) => map.Glyph(character), _characters);

    /// <summary>How far <paramref name="glyph"/> moves what follows it.</summary>
    public int Advance(ushort glyph) => HmtxFields.Advance(_hmtx.Span, _horizontalMetrics, glyph);

    /// <summary>The box <paramref name="glyph"/>'s outline reaches — none for a glyph drawing nothing — or null where the face holds no TrueType outlines.</summary>
    public GlyphBounds? Bounds(ushort glyph) => _outlines?.Bounds(glyph);

    /// <summary>How far past its advance what is set after <paramref name="glyph"/> as its superscript moves — nought where the face says nothing.</summary>
    public int ItalicCorrection(ushort glyph) => _math.ItalicCorrection(glyph);

    /// <summary>Where along <paramref name="glyph"/> an accent over it attaches — null where the face says nothing.</summary>
    public int? TopAccent(ushort glyph) => _math.TopAccent(glyph);

    /// <summary>The larger forms of <paramref name="glyph"/> the face offers, growing <paramref name="vertical"/>ly or across, smallest first.</summary>
    public IReadOnlyList<MathGlyphVariant> Variants(ushort glyph, bool vertical) => _math.Variants(glyph, vertical);

    /// <summary>How <paramref name="glyph"/> is built from parts to any length, or null where it is not.</summary>
    public MathGlyphAssembly? Assembly(ushort glyph, bool vertical) => _math.Assembly(glyph, vertical);
}
