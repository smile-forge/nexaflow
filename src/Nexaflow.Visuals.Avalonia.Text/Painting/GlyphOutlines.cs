using Avalonia.Media;
using SkiaSharp;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Avalonia;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// The outlines of glyphs, cut by Skia from the face they are set in — what text is filled as, rather than set, where content
/// packs or clips by the shape of its words, and what a single glyph is cut as to be filled.
/// </summary>
internal static class GlyphOutlines
{
    /// <summary>
    /// How far past their outlines glyphs set at <paramref name="size"/> reach once drawn, in device-independent pixels: the pixel smoothing
    /// their edges touches, or a seventh of their em where they are set smaller than seven pixels — as WPF counts the ink of words and of
    /// placed glyphs alike.
    /// </summary>
    public static double Smoothed(double size) => Math.Min(1, size / 7);

    /// <summary>
    /// Adds the outline of every glyph of <paramref name="glyphs"/> to <paramref name="into"/>, the run's baseline starting at
    /// (<paramref name="x"/>, <paramref name="baseline"/>) and its glyphs placed as Avalonia places them to draw them.
    /// </summary>
    public static void Into(SKPath into, GlyphRun glyphs, double x, double baseline)
    {
        if (Font(glyphs.GlyphTypeface, glyphs.FontRenderingEmSize) is not { } font) return;

        using (font)
        {
            var pen = 0.0;
            foreach (var glyph in glyphs.GlyphInfos)
            {
                using var outline = font.GetGlyphPath(glyph.GlyphIndex);
                if (outline is not null && !outline.IsEmpty)
                {
                    outline.Transform(SKMatrix.CreateTranslation((float)(x + pen + glyph.GlyphOffset.X), (float)(baseline + glyph.GlyphOffset.Y)));
                    into.AddPath(outline);
                }

                pen += glyph.GlyphAdvance;
            }
        }
    }

    /// <summary>The outline of one glyph at <paramref name="size"/>, its origin on its baseline — or null where the face has no outline for it.</summary>
    public static SKPath? Of(GlyphTypeface face, ushort glyph, double size)
    {
        if (Font(face, size) is not { } font) return null;

        using (font)
        {
            var outline = font.GetGlyphPath(glyph);
            if (outline is not null && !outline.IsEmpty) return outline;

            outline?.Dispose();
            return null;
        }
    }

    /// <summary>
    /// The face at <paramref name="size"/> as Skia sets it, emboldened or slanted where Avalonia simulates a weight or a slant the
    /// face lacks — or null where Skia could not open the face.
    /// </summary>
    private static SKFont? Font(GlyphTypeface face, double size)
    {
        if (FaceTables.Of(face).Skia is not { } skia) return null;

        return new SKFont(skia, (float)size)
        {
            Embolden = face.FontSimulations.HasFlag(FontSimulations.Bold),
            SkewX = face.FontSimulations.HasFlag(FontSimulations.Oblique) ? -0.2f : 0,
            Subpixel = true,
            LinearMetrics = true,
            Hinting = SKFontHinting.None,
        };
    }

    /// <summary>
    /// How far <paramref name="glyphs"/>' ink reaches, by the outlines of their glyphs as Skia cuts them — measured from the start of the
    /// run's baseline, y down — or null where they draw nothing. Avalonia's own ink bounds are rounded out to whole pixels; WPF's are the
    /// glyphs' own, so these are measured from the outlines (<see cref="Measured"/>), each glyph's once for each face and size.
    /// </summary>
    public static Rect? Ink(GlyphRun glyphs)
    {
        var face = glyphs.GlyphTypeface;
        var size = glyphs.FontRenderingEmSize;
        var held = Bounds.GetValue(face, static _ => new ConcurrentDictionary<(double Size, ushort Glyph), SKRect>());

        SKFont? font = null;
        try
        {
            Rect? reach = null;
            var pen = 0.0;

            foreach (var glyph in glyphs.GlyphInfos)
            {
                if (!held.TryGetValue((size, glyph.GlyphIndex), out var bounds))
                {
                    font ??= Font(face, size);
                    if (font is null)
                    {
                        var rounded = glyphs.InkBounds;
                        return rounded.Width > 0 || rounded.Height > 0 ? rounded.Translate(new Vector(-glyphs.BaselineOrigin.X, -glyphs.BaselineOrigin.Y)) : null;
                    }

                    bounds = Measured(font, glyph.GlyphIndex);
                    held[(size, glyph.GlyphIndex)] = bounds;
                }

                if (bounds.Width > 0 || bounds.Height > 0)
                {
                    var placed = new Rect(pen + glyph.GlyphOffset.X + bounds.Left, glyph.GlyphOffset.Y + bounds.Top, bounds.Width, bounds.Height);
                    reach = reach is { } known ? known.Union(placed) : placed;
                }

                pen += glyph.GlyphAdvance;
            }

            return reach;
        }
        finally
        {
            font?.Dispose();
        }
    }

    /// <summary>Each face's glyphs' ink, by size and glyph, kept as long as the face is.</summary>
    private static readonly ConditionalWeakTable<GlyphTypeface, ConcurrentDictionary<(double Size, ushort Glyph), SKRect>> Bounds = new();

    /// <summary>
    /// One glyph's ink, from its origin, y down: the bounds of its outline's points, as DirectWrite takes a glyph's black box from them —
    /// not the bounds Skia keeps of the glyph's rendered image, which are rounded out to whole pixels.
    /// </summary>
    private static SKRect Measured(SKFont font, ushort glyph)
    {
        using var outline = font.GetGlyphPath(glyph);

        return outline is null || outline.IsEmpty ? SKRect.Empty : outline.Bounds;
    }
}
