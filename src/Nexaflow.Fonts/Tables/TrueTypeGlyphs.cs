using static Nexaflow.Fonts.SfntBytes;

namespace Nexaflow.Fonts;

/// <summary>
/// A face's TrueType glyphs: each glyph's place in the <c>glyf</c> table, as the <c>loca</c> table gives it, and the box its outline
/// reaches. A glyph whose bytes the tables do not hold answers nothing rather than anything wrong.
/// </summary>
public sealed class TrueTypeGlyphs
{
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

    /// <summary>Where <paramref name="glyph"/>'s bytes start and end in the <c>glyf</c> table; an empty range for a glyph drawing nothing.</summary>
    private (int From, int To) Located(ushort glyph)
    {
        var loca = _loca.Span;
        if (_longLocations)
            return ((int)Math.Min(U32OrZero(loca, 4 * glyph), int.MaxValue), (int)Math.Min(U32OrZero(loca, (4 * glyph) + 4), int.MaxValue));

        return (2 * U16OrZero(loca, 2 * glyph), 2 * U16OrZero(loca, (2 * glyph) + 2));
    }
}
