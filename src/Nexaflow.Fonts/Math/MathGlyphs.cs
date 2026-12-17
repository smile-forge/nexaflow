namespace Nexaflow.Fonts;

/// <summary>A larger form of a glyph a maths face offers, and how long it is the way it grows, in design units.</summary>
public readonly record struct MathGlyphVariant(ushort Glyph, int Advance);

/// <summary>
/// One part a glyph is built from to any length: the glyph, how much of either end may overlap its neighbours, how long it is the way it
/// grows, and whether it is an extender, repeated as often as the length needs — in design units.
/// </summary>
public readonly record struct MathGlyphPart(ushort Glyph, int StartConnector, int EndConnector, int FullAdvance, bool Extender);

/// <summary>How a glyph is built from parts to any length — bottom to top, or left to right — and the italic correction of what is built.</summary>
public sealed record MathGlyphAssembly(int ItalicCorrection, IReadOnlyList<MathGlyphPart> Parts);
