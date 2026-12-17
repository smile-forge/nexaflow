namespace Nexaflow.Fonts;

/// <summary>A glyph's box as its outline reaches, in design units, its origin on the baseline.</summary>
public readonly record struct GlyphBounds(int XMin, int YMin, int XMax, int YMax);
