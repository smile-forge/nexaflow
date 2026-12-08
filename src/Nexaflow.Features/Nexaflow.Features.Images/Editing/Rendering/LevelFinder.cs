using SkiaSharp;

namespace Nexaflow.Features.Images.Editing.Rendering;

/// <summary>
/// How far a picture leans: the angle its horizon and its verticals stand off level, read from the edges in it. Each strong edge
/// votes for its own direction, folded onto the nearer of level and upright, and the lean is where the votes gather — so a horizon,
/// a shoreline, a building's sides and a door frame all speak for the same tilt, while a picture with no lines in it, whose edges
/// point every way, says nothing.
/// </summary>
public static class LevelFinder
{
    /// <summary>The most a picture is taken to lean by mistake, in degrees; a line steeper than this is meant to be.</summary>
    public const double MostLean = 10;

    /// <summary>A lean smaller than this, in degrees, is level already.</summary>
    public const double Level = 0.15;

    /// <summary>The longest edge a picture is read at: its lines show, and a large photo is read quickly.</summary>
    public const int SampleEdge = 1024;

    private const double Step = 0.1;

    /// <summary>The share of the strongest edges that vote; the rest are texture and noise.</summary>
    private const double StrongShare = 0.1;

    /// <summary>The least share of the votes that must gather within half a degree of the lean for it to be believed.</summary>
    private const double Gathered = 0.12;

    /// <summary>The clockwise turn, in degrees, that levels <paramref name="picture"/>; null where it has no lines to go by, or stands level already.</summary>
    public static double? Straightening(SKImage picture)
    {
        double scale = Math.Min(1, (double)SampleEdge / Math.Max(picture.Width, picture.Height));
        int width = Math.Max(3, (int)(picture.Width * scale)), height = Math.Max(3, (int)(picture.Height * scale));
        var info = new SKImageInfo(width, height, SKColorType.Gray8, SKAlphaType.Opaque);
        using var grey = new SKBitmap(info);
        using (var canvas = new SKCanvas(grey))
        {
            canvas.Clear(SKColors.Black);
            canvas.DrawImage(picture, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
        var rows = grey.GetPixelSpan();
        var pixels = new byte[width * height];
        for (int y = 0; y < height; y++) rows.Slice(y * grey.RowBytes, width).CopyTo(pixels.AsSpan(y * width, width));
        return Straightening(pixels, width, height);
    }

    /// <summary>The clockwise turn that levels a grey picture, row by row, <paramref name="width"/> wide.</summary>
    internal static double? Straightening(byte[] grey, int width, int height)
    {
        if (width < 3 || height < 3) return null;

        // Scharr's gradient at each inner pixel: Sobel's leans an edge off its true direction by up to a degree between the axes,
        // Scharr's weights keep it within a few hundredths.
        var gx = new float[width * height];
        var gy = new float[width * height];
        var magnitude = new float[width * height];
        float strongest = 0;
        for (int y = 1; y < height - 1; y++)
            for (int x = 1; x < width - 1; x++)
            {
                int i = y * width + x;
                float dx = 3 * grey[i - width + 1] + 10 * grey[i + 1] + 3 * grey[i + width + 1] - 3 * grey[i - width - 1] - 10 * grey[i - 1] - 3 * grey[i + width - 1];
                float dy = 3 * grey[i + width - 1] + 10 * grey[i + width] + 3 * grey[i + width + 1] - 3 * grey[i - width - 1] - 10 * grey[i - width] - 3 * grey[i - width + 1];
                gx[i] = dx;
                gy[i] = dy;
                magnitude[i] = MathF.Sqrt(dx * dx + dy * dy);
                strongest = Math.Max(strongest, magnitude[i]);
            }
        if (strongest <= 0) return null;

        // The structure tensor: the gradient's products averaged over a few pixels, so an edge's direction is read from its run
        // rather than from each pixel of its staircase, which leans it the wrong way by the better part of a degree.
        var xx = new float[width * height];
        var yy = new float[width * height];
        var xy = new float[width * height];
        for (int i = 0; i < xx.Length; i++)
        {
            xx[i] = gx[i] * gx[i];
            yy[i] = gy[i] * gy[i];
            xy[i] = gx[i] * gy[i];
        }
        BoxBlur(xx, width, height, TensorReach);
        BoxBlur(yy, width, height, TensorReach);
        BoxBlur(xy, width, height, TensorReach);

        float threshold = StrongThreshold(magnitude, strongest);
        int bins = (int)Math.Round(2 * MostLean / Step) + 1;
        var votes = new double[bins];
        double cast = 0;
        for (int i = 0; i < magnitude.Length; i++)
        {
            if (magnitude[i] < threshold || magnitude[i] <= 0) continue;
            // An edge runs across its gradient; its direction folded onto the nearer of level and upright.
            double across = 0.5 * Math.Atan2(2 * xy[i], xx[i] - yy[i]);
            double along = across * 180 / Math.PI + 90;
            double lean = along % 90;
            if (lean > 45) lean -= 90;
            else if (lean <= -45) lean += 90;
            cast += magnitude[i];
            if (Math.Abs(lean) > MostLean) continue;
            votes[(int)Math.Round((lean + MostLean) / Step)] += magnitude[i];
        }
        if (cast <= 0) return null;

        var smoothed = Smoothed(votes, 3);
        int peak = 0;
        for (int b = 1; b < bins; b++) if (smoothed[b] > smoothed[peak]) peak = b;

        double near = 0;
        int reach = (int)Math.Round(0.5 / Step);
        for (int b = Math.Max(0, peak - reach); b <= Math.Min(bins - 1, peak + reach); b++) near += votes[b];
        if (near / cast < Gathered) return null;

        // Between the bins, where the peak's shoulders put it.
        double offset = 0;
        if (peak > 0 && peak < bins - 1)
        {
            double left = smoothed[peak - 1], middle = smoothed[peak], right = smoothed[peak + 1];
            double curve = left - 2 * middle + right;
            if (curve < 0) offset = Math.Clamp(0.5 * (left - right) / curve, -0.5, 0.5);
        }
        double found = (peak + offset) * Step - MostLean;
        return Math.Abs(found) < Level ? null : -found;
    }

    /// <summary>How far, in pixels either way, the gradient's products are averaged for each edge's direction.</summary>
    private const int TensorReach = 3;

    /// <summary>Each value replaced by the mean of the square <paramref name="reach"/> pixels round it, rows then columns.</summary>
    private static void BoxBlur(float[] plane, int width, int height, int reach)
    {
        var line = new float[Math.Max(width, height)];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++) line[x] = plane[y * width + x];
            for (int x = 0; x < width; x++)
            {
                float sum = 0;
                int from = Math.Max(0, x - reach), to = Math.Min(width - 1, x + reach);
                for (int k = from; k <= to; k++) sum += line[k];
                plane[y * width + x] = sum / (to - from + 1);
            }
        }
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++) line[y] = plane[y * width + x];
            for (int y = 0; y < height; y++)
            {
                float sum = 0;
                int from = Math.Max(0, y - reach), to = Math.Min(height - 1, y + reach);
                for (int k = from; k <= to; k++) sum += line[k];
                plane[y * width + x] = sum / (to - from + 1);
            }
        }
    }

    /// <summary>The magnitude above which the strongest <see cref="StrongShare"/> of the edges lie.</summary>
    private static float StrongThreshold(float[] magnitude, float strongest)
    {
        const int Levels = 1024;
        var counts = new int[Levels];
        int edges = 0;
        foreach (var m in magnitude)
        {
            if (m <= 0) continue;
            counts[Math.Min(Levels - 1, (int)(m / strongest * (Levels - 1)))]++;
            edges++;
        }
        int wanted = (int)(edges * StrongShare), seen = 0;
        for (int level = Levels - 1; level >= 0; level--)
        {
            seen += counts[level];
            if (seen >= wanted) return level * strongest / (Levels - 1);
        }
        return 0;
    }

    private static double[] Smoothed(double[] votes, double sigma)
    {
        int reach = (int)Math.Ceiling(3 * sigma);
        var kernel = new double[2 * reach + 1];
        for (int k = -reach; k <= reach; k++) kernel[k + reach] = Math.Exp(-k * k / (2 * sigma * sigma));
        var smoothed = new double[votes.Length];
        for (int b = 0; b < votes.Length; b++)
            for (int k = -reach; k <= reach; k++)
                if (b + k >= 0 && b + k < votes.Length) smoothed[b] += votes[b + k] * kernel[k + reach];
        return smoothed;
    }
}
