using System.Collections.Concurrent;

namespace Nexaflow.Fonts;

/// <summary>
/// A face's glyph outlines, as its own tables draw them: TrueType's <c>glyf</c> (<see cref="TrueTypeGlyphs"/>) or OpenType's <c>CFF</c>
/// (a CFF program, its charstrings run by a Type 2 interpreter). Each glyph is read once and kept, in ems with y up from the baseline: a
/// TrueType point by the face's units per em, a CFF one by its program's font matrix, where it gives one. A CFF2 face, or one with neither
/// table, has no outlines to give.
/// </summary>
public sealed class FontOutlines
{
    private readonly TrueTypeGlyphs? _trueType;
    private readonly CompactFontProgram? _compact;
    private readonly Func<double, double, OutlinePoint> _place;
    private readonly ConcurrentDictionary<ushort, GlyphContour[]> _glyphs = new();

    private FontOutlines(TrueTypeGlyphs? trueType, CompactFontProgram? compact, Func<double, double, OutlinePoint> place) =>
        (_trueType, _compact, _place) = (trueType, compact, place);

    /// <summary>
    /// The outlines of the face whose tables <paramref name="table"/> gives by tag — null where it has no <c>head</c> table, or neither a
    /// <c>glyf</c> table nor a CFF program that reads.
    /// </summary>
    public static FontOutlines? Read(Func<string, ReadOnlyMemory<byte>> table)
    {
        var head = table("head");
        var headSpan = head.Span;
        if (!HeadFields.HasLocationFormat(headSpan)) return null;

        var unitsPerEm = HeadFields.UnitsPerEm(headSpan);
        if (unitsPerEm <= 0) return null;

        var em = 1.0 / unitsPerEm;
        if (TrueTypeGlyphs.Read(table("loca"), table("glyf"), HeadFields.LongLocations(headSpan)) is { } trueType)
            return new FontOutlines(trueType, null, (x, y) => new OutlinePoint(x * em, y * em));

        if (CompactFontProgram.Read(table("CFF ")) is not { } compact) return null;

        if (compact.FontMatrix is [var a, var b, var c, var d, var e, var f])
            return new FontOutlines(null, compact, (x, y) => new OutlinePoint((a * x) + (c * y) + e, (b * x) + (d * y) + f));
        return new FontOutlines(null, compact, (x, y) => new OutlinePoint(x * em, y * em));
    }

    /// <summary><paramref name="glyph"/>'s outline — none for a glyph drawing nothing, or one its tables do not draw as they should.</summary>
    public IReadOnlyList<GlyphContour> Glyph(ushort glyph) => _glyphs.GetOrAdd(glyph, Outline);

    private GlyphContour[] Outline(ushort glyph)
    {
        if (_trueType is not null) return _trueType.Contours(glyph, _place);

        var sink = new ContourSink(_place);
        return Type2Charstrings.Draw(_compact!, glyph, sink) ? sink.Contours() : [];
    }
}
