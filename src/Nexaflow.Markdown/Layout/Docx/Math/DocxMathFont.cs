using System.Runtime.CompilerServices;
using Nexaflow.Fonts;
using Nexaflow.Markdown.Layout.Maths;

namespace Nexaflow.Markdown.Layout.Docx;

/// <summary>How far one glyph's ink reaches at a size, its origin on the baseline: its advance, its left and right, and how far above and below the baseline.</summary>
internal readonly record struct MathInk(double Advance, double Left, double Right, double Height, double Depth);

/// <summary>
/// The face a document's formulas are set in, as its own tables describe it (<see cref="MathFontTables"/>): the constants a formula is set
/// by, each glyph's ink, italic correction and accent attachment, and the larger forms of a glyph — every measure at the size asked for, in
/// device-independent pixels.
///
/// <para>
/// A face whose tables the medium cannot read — a medium that reads none (<see cref="ILayoutFontTables"/>) — is set by the constants TeX's
/// own fonts are set by, as fractions of the em, with the x-height, the rule's thickness and the axis read off the face's own letters; and
/// its glyphs grow by being set larger, there being no larger forms to choose from.
/// </para>
/// </summary>
internal sealed class DocxMathFont
{
    private static readonly ConditionalWeakTable<LayoutFace, Held> Kept = [];

    /// <summary>What was read of a face's tables, kept with the face: none, where it has no MATH table.</summary>
    private sealed class Held(MathFontTables? tables)
    {
        public MathFontTables? Tables { get; } = tables;
    }

    private readonly double[]? _derived;
    private readonly double _xHeight;

    private DocxMathFont(ILayoutMedium medium, LayoutFace face, MathFontTables? tables)
    {
        Medium = medium;
        Face = face;
        Tables = tables;

        if (tables is null) (_derived, _xHeight) = Derived(medium, face);
    }

    public ILayoutMedium Medium { get; }

    public LayoutFace Face { get; }

    /// <summary>The face's own tables, or null where the medium reads none or the face has no MATH table.</summary>
    public MathFontTables? Tables { get; }

    /// <summary>The face <paramref name="family"/> names in <paramref name="medium"/>, its tables read once for as long as the face is kept.</summary>
    public static DocxMathFont Of(ILayoutMedium medium, string family)
    {
        var face = medium.Face(family);
        var tables = medium is ILayoutFontTables reader
            ? Kept.GetValue(face, held => new Held(MathFontTables.Read(tag => reader.Table(held, tag)))).Tables
            : null;

        return new DocxMathFont(medium, face, tables);
    }

    /// <summary>The constant <paramref name="constant"/> at <paramref name="size"/>.</summary>
    public double Constant(MathConstant constant, double size) =>
        Tables is { } tables ? tables[constant] * size / tables.UnitsPerEm : _derived![(int)constant] * size;

    /// <summary>How large what is set <paramref name="depth"/> levels of script down is, against the text it is a script of.</summary>
    public double ScriptScale(int depth) => depth switch
    {
        <= 0 => 1,
        1 => (Tables is { ScriptPercentScaleDown: > 0 } tables ? tables.ScriptPercentScaleDown : 71) / 100.0,
        _ => (Tables is { ScriptScriptPercentScaleDown: > 0 } tables ? tables.ScriptScriptPercentScaleDown : 50) / 100.0,
    };

    /// <summary>The least height of an n-ary operator set in a display, at <paramref name="size"/>.</summary>
    public double DisplayOperatorMinHeight(double size) =>
        Tables is { DisplayOperatorMinHeight: > 0 } tables ? tables.DisplayOperatorMinHeight * size / tables.UnitsPerEm : 2.39 * size;

    /// <summary>How tall what delimiters hold must be before they grow with it, at <paramref name="size"/>.</summary>
    public double DelimitedSubFormulaMinHeight(double size) =>
        Tables is { DelimitedSubFormulaMinHeight: > 0 } tables ? tables.DelimitedSubFormulaMinHeight * size / tables.UnitsPerEm : 1.01 * size;

    /// <summary>How high a radical's degree stands, as a share of the radical's height from its bottom.</summary>
    public double RadicalDegreeBottomRaise => (Tables is { RadicalDegreeBottomRaisePercent: > 0 } tables ? tables.RadicalDegreeBottomRaisePercent : 60) / 100.0;

    /// <summary>The least two parts of a glyph built from them overlap, at <paramref name="size"/>.</summary>
    public double MinConnectorOverlap(double size) => Tables is { } tables ? tables.MinConnectorOverlap * size / tables.UnitsPerEm : 0;

    /// <summary>The height of the face's x, at <paramref name="size"/>.</summary>
    public double XHeight(double size) => Tables is null ? _xHeight * size : Ink(Glyph('x'), size).Height;

    /// <summary>The glyph <paramref name="codepoint"/> is drawn with, or nought where the face has none or its tables cannot be read.</summary>
    public ushort Glyph(int codepoint) => Tables?.Glyph(codepoint) ?? 0;

    /// <summary>Where <paramref name="glyph"/>'s ink reaches at <paramref name="size"/>.</summary>
    public MathInk Ink(ushort glyph, double size)
    {
        if (Tables is not { } tables) return default;

        var scale = size / tables.UnitsPerEm;
        var advance = tables.Advance(glyph) * scale;
        if (tables.Bounds(glyph) is { } bounds)
            return new MathInk(advance, bounds.XMin * scale, bounds.XMax * scale, bounds.YMax * scale, -bounds.YMin * scale);

        // A face drawn by other than TrueType outlines is measured by setting the glyph.
        var covers = Medium.Glyphs(Face, size, default, [glyph], [advance]).Covers;
        return covers.IsEmpty ? new MathInk(advance, 0, 0, 0, 0) : new MathInk(advance, covers.Left, covers.Right, -covers.Top, covers.Bottom);
    }

    /// <summary>
    /// Where the ink of <paramref name="codepoint"/> set in <paramref name="face"/> reaches at <paramref name="size"/> — by this face's tables
    /// where it is set in this face and they can be read, else read off the letter's outline as the medium cuts it.
    /// </summary>
    public MathInk Ink(LayoutFace face, int codepoint, double size)
    {
        if (ReferenceEquals(face, Face) && Glyph(codepoint) is var glyph and not 0) return Ink(glyph, size);

        return Outlined(Medium, face, codepoint, size);
    }

    /// <summary>
    /// Where the ink of <paramref name="codepoint"/> set in <paramref name="face"/> at <paramref name="size"/> reaches, read off its outline as
    /// <paramref name="medium"/> cuts it — nothing, where the face draws nothing for it.
    /// </summary>
    private static MathInk Outlined(ILayoutMedium medium, LayoutFace face, int codepoint, double size)
    {
        var advance = medium.GlyphAdvance(face, codepoint, size);
        if (medium.GlyphOutline(face, codepoint, size, default) is not { Bounds: { IsEmpty: false } bounds }) return new MathInk(advance, 0, 0, 0, 0);

        return new MathInk(advance, bounds.Left, bounds.Right, -bounds.Top, bounds.Bottom);
    }

    /// <summary>How far past <paramref name="glyph"/>'s advance its superscript moves, at <paramref name="size"/>.</summary>
    public double ItalicCorrection(ushort glyph, double size) => Tables is { } tables ? tables.ItalicCorrection(glyph) * size / tables.UnitsPerEm : 0;

    /// <summary>Where along <paramref name="glyph"/> an accent over it attaches at <paramref name="size"/>, or null where the face says nothing.</summary>
    public double? TopAccent(ushort glyph, double size) =>
        Tables?.TopAccent(glyph) is { } attachment ? attachment * size / Tables.UnitsPerEm : null;

    /// <summary>
    /// The constants TeX's fonts set formulas by (The TeXbook, appendix G; <c>cmsy10</c>, <c>cmex10</c>), as fractions of the em — the x-height,
    /// the rule's thickness and the axis read off <paramref name="face"/>'s own letters — for a face whose own tables cannot be read.
    /// </summary>
    private static (double[] Constants, double XHeight) Derived(ILayoutMedium medium, LayoutFace face)
    {
        // Read large, so what the medium rounds a small glyph's outline to is not what is read.
        const double Read = 100;
        var x = Outlined(medium, face, 'x', Read);
        var xHeight = x.Height > 0 ? x.Height / Read : 0.43;
        var minus = Outlined(medium, face, '\u2212', Read);
        var rule = (minus.Height + minus.Depth) / Read is > 0.01 and < 0.2 and var thickness ? thickness : 0.04;
        var plus = Outlined(medium, face, '+', Read);
        var axis = plus.Height > 0 ? (plus.Height - plus.Depth) / 2 / Read : 0.25;
        var capital = Outlined(medium, face, 'H', Read).Height is > 0 and var h ? h / Read : 0.68;

        var constants = new double[(int)MathConstant.RadicalKernAfterDegree + 1];
        void Set(MathConstant constant, double value) => constants[(int)constant] = value;

        Set(MathConstant.MathLeading, 0);
        Set(MathConstant.AxisHeight, axis);
        Set(MathConstant.AccentBaseHeight, xHeight);
        Set(MathConstant.FlattenedAccentBaseHeight, capital);
        Set(MathConstant.SubscriptShiftDown, 0.15);
        Set(MathConstant.SubscriptTopMax, 0.8 * xHeight);
        Set(MathConstant.SubscriptBaselineDropMin, 0.05);
        Set(MathConstant.SuperscriptShiftUp, 0.413);
        Set(MathConstant.SuperscriptShiftUpCramped, 0.289);
        Set(MathConstant.SuperscriptBottomMin, 0.25 * xHeight);
        Set(MathConstant.SuperscriptBaselineDropMax, 0.386);
        Set(MathConstant.SubSuperscriptGapMin, 4 * rule);
        Set(MathConstant.SuperscriptBottomMaxWithSubscript, 0.8 * xHeight);
        Set(MathConstant.SpaceAfterScript, 0.05);
        Set(MathConstant.UpperLimitGapMin, 0.111);
        Set(MathConstant.UpperLimitBaselineRiseMin, 0.2);
        Set(MathConstant.LowerLimitGapMin, 0.167);
        Set(MathConstant.LowerLimitBaselineDropMin, 0.6);
        Set(MathConstant.StackTopShiftUp, 0.444);
        Set(MathConstant.StackTopDisplayStyleShiftUp, 0.677);
        Set(MathConstant.StackBottomShiftDown, 0.345);
        Set(MathConstant.StackBottomDisplayStyleShiftDown, 0.686);
        Set(MathConstant.StackGapMin, 3 * rule);
        Set(MathConstant.StackDisplayStyleGapMin, 7 * rule);
        Set(MathConstant.StretchStackTopShiftUp, 0.111);
        Set(MathConstant.StretchStackBottomShiftDown, 0.6);
        Set(MathConstant.StretchStackGapAboveMin, 0.2);
        Set(MathConstant.StretchStackGapBelowMin, 0.167);
        Set(MathConstant.FractionNumeratorShiftUp, 0.394);
        Set(MathConstant.FractionNumeratorDisplayStyleShiftUp, 0.677);
        Set(MathConstant.FractionDenominatorShiftDown, 0.345);
        Set(MathConstant.FractionDenominatorDisplayStyleShiftDown, 0.686);
        Set(MathConstant.FractionNumeratorGapMin, rule);
        Set(MathConstant.FractionNumDisplayStyleGapMin, 3 * rule);
        Set(MathConstant.FractionRuleThickness, rule);
        Set(MathConstant.FractionDenominatorGapMin, rule);
        Set(MathConstant.FractionDenomDisplayStyleGapMin, 3 * rule);
        Set(MathConstant.SkewedFractionHorizontalGap, 8 * rule);
        Set(MathConstant.SkewedFractionVerticalGap, 2 * rule);
        Set(MathConstant.OverbarVerticalGap, 3 * rule);
        Set(MathConstant.OverbarRuleThickness, rule);
        Set(MathConstant.OverbarExtraAscender, rule);
        Set(MathConstant.UnderbarVerticalGap, 3 * rule);
        Set(MathConstant.UnderbarRuleThickness, rule);
        Set(MathConstant.UnderbarExtraDescender, rule);
        Set(MathConstant.RadicalVerticalGap, 1.25 * rule);
        Set(MathConstant.RadicalDisplayStyleVerticalGap, rule + (0.25 * xHeight));
        Set(MathConstant.RadicalRuleThickness, rule);
        Set(MathConstant.RadicalExtraAscender, rule);
        Set(MathConstant.RadicalKernBeforeDegree, 5.0 / 18);
        Set(MathConstant.RadicalKernAfterDegree, -10.0 / 18);

        return (constants, xHeight);
    }
}
