using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.VisualTree;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// How the painter draws letters: smoothed in grey, in the colours a screen's pixels are made of (ClearType) or not at all, hinted to the
/// pixel grid or not, each baseline on a whole pixel or not — a text options' say, as the settings of the Skia font letters are drawn with,
/// set as Avalonia's own Skia drawing sets them.
/// <para>
/// <strong>Word's greys.</strong> Letters smoothed in grey are drawn with the levels Word draws them with (<see cref="WordLevels"/>): the
/// system smooths a letter's edge in eight steps, and the screen shows each step darker than Skia blends it — Skia lightens the coverage of a
/// grey-smoothed glyph by a curve of its own, and Windows shows it near as it is, a little heavier in the middle. A table of the eight levels
/// as Word's screen shows them stands in for Skia's curve, so a page drawn here reads as heavy as Word's. Letters smoothed in colour keep
/// Skia's own drawing: nothing they are held against says otherwise.
/// </para>
/// </summary>
/// <param name="WordGreys">Whether letters smoothed in grey are drawn with Word's levels of grey (<see cref="WordLevels"/>).</param>
public sealed record PaintedLetters(SKFontEdging Edging, SKFontHinting Hinting, bool AutoHinted, bool BaselineSnapped, bool WordGreys)
{
    /// <summary>How a picture's letters are drawn: smoothed in grey (<see cref="AvaloniaPainter.Painted"/>).</summary>
    public static PaintedLetters Picture { get; } = Of(new TextOptions { TextRenderingMode = TextRenderingMode.Antialias });

    /// <summary>
    /// How letters written to a document of outlines are drawn — a sheet for the printer: as a picture's, but with no levels of grey of a
    /// screen's, which only a raster has and which a writer of outlines cannot carry.
    /// </summary>
    public static PaintedLetters Outlined { get; } = Picture with { WordGreys = false };

    /// <summary>
    /// What <paramref name="options"/> say, as Avalonia's Skia drawing reads them: smoothed in colour where they say nothing, fully hinted where
    /// they ask for no lighter hinting, and on whole pixels unless they ask for letters left where they fall.
    /// </summary>
    public static PaintedLetters Of(TextOptions options) => new(
        options.TextRenderingMode switch
        {
            TextRenderingMode.Alias => SKFontEdging.Alias,
            TextRenderingMode.Antialias => SKFontEdging.Antialias,
            _ => SKFontEdging.SubpixelAntialias,
        },
        options.TextHintingMode switch
        {
            TextHintingMode.None => SKFontHinting.None,
            TextHintingMode.Light => SKFontHinting.Slight,
            _ => SKFontHinting.Full,
        },
        options.TextHintingMode == TextHintingMode.Light,
        options.BaselinePixelAlignment != BaselinePixelAlignment.Unaligned,
        options.TextRenderingMode == TextRenderingMode.Antialias);

    /// <summary>
    /// The text options <paramref name="visual"/> draws in: each the nearest said on it or on what holds it — as Avalonia hands a window's
    /// options down to everything drawn in it.
    /// </summary>
    public static TextOptions Inherited(Visual visual)
    {
        var (smoothing, hinting, baseline) = (TextRenderingMode.Unspecified, TextHintingMode.Unspecified, BaselinePixelAlignment.Unspecified);

        for (Visual? at = visual; at is not null; at = at.GetVisualParent())
        {
            if (smoothing == TextRenderingMode.Unspecified) smoothing = TextOptions.GetTextRenderingMode(at);
            if (hinting == TextHintingMode.Unspecified) hinting = TextOptions.GetTextHintingMode(at);
            if (baseline == BaselinePixelAlignment.Unspecified) baseline = TextOptions.GetBaselinePixelAlignment(at);
        }

        return new TextOptions { TextRenderingMode = smoothing, TextHintingMode = hinting, BaselinePixelAlignment = baseline };
    }

    /// <summary>
    /// <paramref name="face"/> at <paramref name="size"/> as these letters are drawn in it — emboldened and slanted where the face simulates a
    /// weight or a slant it lacks, as Avalonia's Skia font does — or null where Skia could not open the face.
    /// </summary>
    internal SKFont? Font(GlyphTypeface face, double size)
    {
        if (FaceTables.Of(face).Skia is not { } typeface) return null;

        // What the face simulates and its typeface does not carry already — a typeface the system simulates (SystemFaces) is bold or slanted itself.
        var simulated = face.FontSimulations;
        var slanted = simulated.HasFlag(FontSimulations.Oblique) && typeface.FontSlant == SKFontStyleSlant.Upright;
        return new SKFont(typeface, (float)size, 1, slanted ? -0.3f : 0)
        {
            LinearMetrics = true,
            Embolden = simulated.HasFlag(FontSimulations.Bold) && typeface.FontWeight < 600,
            Edging = Edging,
            Hinting = Hinting,
            ForceAutoHinting = AutoHinted,
            Subpixel = Edging != SKFontEdging.Alias,
            BaselineSnap = BaselineSnapped,
        };
    }

    /// <summary>
    /// <paramref name="run"/> as the text blob these letters draw it with, its glyphs placed as Avalonia places them — each along by the
    /// advances before it and moved by its own offset, from the run's baseline origin — made once for each run and each way of drawing it;
    /// null where its face cannot be drawn.
    /// </summary>
    internal SKTextBlob? Blob(GlyphRun run)
    {
        var made = Blobs.GetOrCreateValue(run);
        lock (made)
        {
            foreach (var (letters, blob) in made)
                if (letters == this) return blob;

            var built = Built(run);
            made.Add((this, built));
            return built;
        }
    }

    private static readonly ConditionalWeakTable<GlyphRun, List<(PaintedLetters Letters, SKTextBlob? Blob)>> Blobs = [];

    private SKTextBlob? Built(GlyphRun run)
    {
        var glyphs = run.GlyphInfos;
        if (glyphs.Count == 0 || Font(run.GlyphTypeface, run.FontRenderingEmSize) is not { } font) return null;

        using (font)
        using (var builder = new SKTextBlobBuilder())
        {
            var placed = builder.AllocatePositionedRun(font, glyphs.Count);
            var indices = placed.Glyphs;
            var positions = placed.Positions;

            var along = 0.0;
            for (var at = 0; at < glyphs.Count; at++)
            {
                var glyph = glyphs[at];
                indices[at] = glyph.GlyphIndex;
                positions[at] = new SKPoint((float)(along + glyph.GlyphOffset.X), (float)glyph.GlyphOffset.Y);
                along += glyph.GlyphAdvance;
            }

            return builder.Build();
        }
    }

    /// <summary>
    /// What a letter smoothed in grey covers of a pixel, as Word's screen shows it, for each level the glyph's own coverage comes in: the
    /// system's eight steps — 32, 64 … 255 — shown as 34, 60, 88, 116, 150, 184, 220 and 255, and anything between them between those.
    /// </summary>
    internal static SKMaskFilter WordLevels => Levels.Value;

    private static readonly Lazy<SKMaskFilter> Levels = new(() => SKMaskFilter.CreateTable(WordTable()));

    private static readonly (int Drawn, int Shown)[] WordSteps =
        [(0, 0), (32, 34), (64, 60), (96, 88), (128, 116), (159, 150), (191, 184), (223, 220), (255, 255)];

    private static byte[] WordTable()
    {
        var table = new byte[256];
        for (var step = 1; step < WordSteps.Length; step++)
        {
            var (from, to) = (WordSteps[step - 1], WordSteps[step]);
            for (var level = from.Drawn; level <= to.Drawn; level++)
                table[level] = (byte)Math.Round(from.Shown + ((to.Shown - from.Shown) * (double)(level - from.Drawn) / (to.Drawn - from.Drawn)));
        }

        return table;
    }
}
