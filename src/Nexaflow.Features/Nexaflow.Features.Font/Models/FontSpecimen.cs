using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace Nexaflow.Features.Font.Models;

/// <summary>
/// A picture of a face for the assistant to look at: the sample text large, wrapped, and a line of letters, digits and symbols
/// small beneath it — the compare row as the page sets it. Drawn by Skia straight from the face's own bytes, shaped by HarfBuzz so
/// any script lays out as it should, on any thread. It is for the model's eyes, not the page, so it is dark ink on white whatever
/// the theme: what is being judged is the glyph shapes, and those read best at full contrast.
/// </summary>
public static class FontSpecimen
{
    private const float MaxTextWidth = 1200;
    private const float Pad = 20;
    private const float Gap = 14;

    private static readonly SKColor Ink = new(0x1A, 0x1A, 0x1A);
    private static readonly SKColor Paper = SKColors.White;

    /// <summary>The picture, as PNG bytes.</summary>
    /// <param name="face">The face the sample text is set in.</param>
    /// <param name="specimenFace">The face the small specimen line is set in — the family's representative, as on the page.</param>
    /// <param name="sizePixels">The sample text's size, in pixels at 96 dpi.</param>
    /// <param name="specimenSizePixels">The specimen line's size, in pixels at 96 dpi.</param>
    public static byte[] RenderPng(FontFace face, FontFace specimenFace, string text, double sizePixels, string specimen, double specimenSizePixels)
    {
        using var typeface = Load(face);
        using var specimenTypeface = ReferenceEquals(face, specimenFace) ? null : Load(specimenFace);

        using var big = new SKFont(typeface, (float)sizePixels);
        using var small = new SKFont(specimenTypeface ?? typeface, (float)specimenSizePixels);
        using var bigShaper = new SKShaper(big.Typeface);
        using var smallShaper = new SKShaper(small.Typeface);

        var bigLines = Wrap(bigShaper, big, text);
        var smallLines = Wrap(smallShaper, small, specimen);

        var width = Math.Max(Widest(bigShaper, big, bigLines), Widest(smallShaper, small, smallLines)) + Pad * 2;
        var height = Pad * 2 + bigLines.Count * big.Spacing + Gap + smallLines.Count * small.Spacing;

        using var bitmap = new SKBitmap((int)Math.Ceiling(Math.Max(width, 1)), (int)Math.Ceiling(height));
        using (var canvas = new SKCanvas(bitmap))
        using (var paint = new SKPaint { Color = Ink, IsAntialias = true })
        {
            canvas.Clear(Paper);
            var y = Pad;
            y = Draw(canvas, bigShaper, big, bigLines, y, paint);
            Draw(canvas, smallShaper, small, smallLines, y + Gap, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static SKTypeface Load(FontFace face)
    {
        using var data = SKData.CreateCopy(face.ToSfnt());
        return SKTypeface.FromData(data) ?? throw new InvalidDataException($"Skia could not load {face}.");
    }

    private static float Draw(SKCanvas canvas, SKShaper shaper, SKFont font, IReadOnlyList<string> lines, float top, SKPaint paint)
    {
        var baseline = top - font.Metrics.Ascent;
        foreach (var line in lines)
        {
            canvas.DrawShapedText(shaper, line, Pad, baseline, SKTextAlign.Left, font, paint);
            baseline += font.Spacing;
        }
        return top + lines.Count * font.Spacing;
    }

    /// <summary>The text broken at spaces into lines no wider than the picture allows; a single word wider than that stands alone.</summary>
    private static List<string> Wrap(SKShaper shaper, SKFont font, string text)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = "";
            foreach (var word in paragraph.Split(' '))
            {
                var tried = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && shaper.Shape(tried, 0, 0, font).Width > MaxTextWidth)
                {
                    lines.Add(line);
                    line = word;
                }
                else line = tried;
            }
            lines.Add(line);
        }
        return lines;
    }

    private static float Widest(SKShaper shaper, SKFont font, IReadOnlyList<string> lines) =>
        lines.Count == 0 ? 0 : lines.Max(line => shaper.Shape(line, 0, 0, font).Width);
}
