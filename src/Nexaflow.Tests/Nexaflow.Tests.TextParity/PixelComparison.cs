namespace Nexaflow.Tests.TextParity;

/// <summary>
/// How alike two pictures of one sample are, pixel by pixel over the part both cover, and a picture of where they differ: each pixel the
/// WPF picture's, dimmed, where the two agree, and red as strong as they part where they do.
/// </summary>
internal static class PixelComparison
{
    /// <summary>How far two pixels' channels may stand apart and still be one pixel drawn by two rasterisers — their edges' antialiasing.</summary>
    public const int Seen = 48;

    /// <summary>How far apart is a different thing drawn, not the same thing drawn differently.</summary>
    public const int Stark = 160;

    public static (PixelAgreement Agreement, byte[] Difference) Compare(Rendering wpf, Rendering avalonia)
    {
        var width = Math.Min(wpf.Width, avalonia.Width);
        var height = Math.Min(wpf.Height, avalonia.Height);
        var difference = new byte[width * height * 4];

        long seen = 0, stark = 0, total = 0;
        double sum = 0;

        for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
            {
                var a = ((y * wpf.Width) + x) * 4;
                var b = ((y * avalonia.Width) + x) * 4;
                var at = ((y * width) + x) * 4;

                var apart = 0;
                for (var channel = 0; channel < 4; channel++)
                {
                    var delta = Math.Abs(wpf.Pixels[a + channel] - avalonia.Pixels[b + channel]);
                    apart = Math.Max(apart, delta);
                    sum += delta;
                }

                total++;
                if (apart > Seen) seen++;
                if (apart > Stark) stark++;

                if (apart > Seen)
                    (difference[at], difference[at + 1], difference[at + 2], difference[at + 3]) = (0, 0, (byte)Math.Min(255, 96 + apart), 255);
                else
                    (difference[at], difference[at + 1], difference[at + 2], difference[at + 3]) =
                        ((byte)(wpf.Pixels[a] / 3), (byte)(wpf.Pixels[a + 1] / 3), (byte)(wpf.Pixels[a + 2] / 3), 255);
            }

        var agreement = new PixelAgreement(width, height, wpf.Width != avalonia.Width || wpf.Height != avalonia.Height,
                                           total == 0 ? 0 : (double)seen / total, total == 0 ? 0 : (double)stark / total,
                                           total == 0 ? 0 : sum / (total * 4));
        return (agreement, difference);
    }
}

/// <summary>How alike two pictures are.</summary>
/// <param name="Seen">The share of pixels apart by more than antialiasing parts them.</param>
/// <param name="Stark">The share of pixels so far apart that something different is drawn there.</param>
/// <param name="MeanApart">How far apart a channel stands on average, out of 255.</param>
internal sealed record PixelAgreement(int Width, int Height, bool SizesDiffer, double Seen, double Stark, double MeanApart);
