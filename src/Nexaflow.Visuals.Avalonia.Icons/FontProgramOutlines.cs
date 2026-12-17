using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Nexaflow.Fonts;

namespace Nexaflow.Visuals.Avalonia.Icons;

/// <summary>
/// A glyph's outline as the font's own outline tables give it — TrueType's <c>glyf</c> or OpenType's <c>CFF</c> — read from the face's
/// tables as Skia holds them (<see cref="SkiaFace"/>) by Nexaflow.Fonts (<see cref="FontOutlines"/>). Skia draws a colour font's glyph
/// from its colour layers and gives no path for it, so a colour emoji has no outline to tint there; its monochrome outline — the one WPF
/// draws, through DirectWrite — is still in the font where the font carries one. Each face's outlines are read once, each glyph once.
/// </summary>
internal static class FontProgramOutlines
{
    private static readonly ConditionalWeakTable<GlyphTypeface, Holder> Faces = [];

    /// <summary>A face's outlines, or none where its tables hold none that read.</summary>
    private sealed record Holder(FontOutlines? Outlines);

    /// <summary>
    /// The outlines of <paramref name="run"/>'s glyphs, placed as the run draws them with its baseline at
    /// (<paramref name="x"/>, <paramref name="baseline"/>); null where the run's face holds no outline for any of them.
    /// </summary>
    public static Geometry? Of(GlyphRun run, double x, double baseline)
    {
        var outlines = Faces.GetValue(run.GlyphTypeface, static glyphs =>
        {
            var face = SkiaFace.Of(glyphs);
            return new Holder(FontOutlines.Read(face.Table));
        }).Outlines;
        if (outlines is null) return null;

        var size = run.FontRenderingEmSize;
        var geometry = new StreamGeometry();
        var drewAny = false;
        using (var context = geometry.Open())
        {
            context.SetFillRule(FillRule.NonZero);
            var pen = x;
            foreach (var glyph in run.GlyphInfos)
            {
                var origin = new Point(pen + glyph.GlyphOffset.X, baseline + glyph.GlyphOffset.Y);
                foreach (var contour in outlines.Glyph(glyph.GlyphIndex))
                {
                    drewAny = true;
                    context.BeginFigure(Place(contour.Start, origin, size), isFilled: true);
                    foreach (var segment in contour.Segments)
                    {
                        switch (segment.Kind)
                        {
                            case GlyphSegmentKind.Line:
                                context.LineTo(Place(segment.First, origin, size));
                                break;
                            case GlyphSegmentKind.Quadratic:
                                context.QuadraticBezierTo(Place(segment.First, origin, size), Place(segment.Second, origin, size));
                                break;
                            default:
                                context.CubicBezierTo(Place(segment.First, origin, size), Place(segment.Second, origin, size), Place(segment.Third, origin, size));
                                break;
                        }
                    }
                    context.EndFigure(isClosed: true);
                }
                pen += glyph.GlyphAdvance;
            }
        }
        return drewAny ? geometry : null;
    }

    /// <summary>A point of the outline, in ems with y up, where the glyph at <paramref name="origin"/> and <paramref name="size"/> draws it.</summary>
    private static Point Place(OutlinePoint em, Point origin, double size) => new(origin.X + (em.X * size), origin.Y - (em.Y * size));
}
