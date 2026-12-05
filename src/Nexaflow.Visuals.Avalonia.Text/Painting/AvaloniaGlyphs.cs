using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>Glyphs a typesetter placed, as the glyph run Avalonia draws, its baseline starting where the typesetter said.</summary>
public sealed class AvaloniaGlyphs : IShapedGlyphs
{
    public AvaloniaGlyphs(GlyphTypeface face, double size, LayoutPoint origin, ushort[] indices, double[] advances, LayoutVector[]? offsets)
    {
        var glyphs = new GlyphInfo[indices.Length];
        for (var at = 0; at < glyphs.Length; at++)
        {
            var offset = offsets is { } shifted && at < shifted.Length ? new Vector(shifted[at].X, shifted[at].Y) : default;
            glyphs[at] = new GlyphInfo(indices[at], at, at < advances.Length ? advances[at] : 0, offset);
        }

        Run = new GlyphRun(face, size, ReadOnlyMemory<char>.Empty, glyphs, new Point(origin.X, origin.Y));
    }

    /// <summary>The glyphs as Avalonia draws them.</summary>
    public GlyphRun Run { get; }

    /// <summary>
    /// How far the glyphs' ink reaches once drawn: their outlines, and the pixel past them on every side that smoothing their edges can
    /// touch — the box WPF gives placed glyphs, which a typesetter stacks what it sets by.
    /// </summary>
    public LayoutRect Covers
    {
        get
        {
            var origin = Run.BaselineOrigin;
            var reach = GlyphOutlines.Smoothed(Run.FontRenderingEmSize);

            return GlyphOutlines.Ink(Run) is { } ink
                ? new LayoutRect(origin.X + ink.X - reach, origin.Y + ink.Y - reach, ink.Width + (2 * reach), ink.Height + (2 * reach))
                : LayoutRect.Empty;
        }
    }
}
