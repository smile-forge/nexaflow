using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing.SceneDepth;

namespace Nexaflow.Features.Images.Editing.CuttingOut;

/// <summary>
/// Where a photo's main subject stands, from its scene depth: the part of the scene nearer than the rest — split from what lies
/// behind by Otsu's threshold on how near each part is — that sits most around the middle of the frame. A floor or a table edge
/// along the bottom is near too, but lies at the frame's edge, so the subject the photo was taken of wins. What is found is the box
/// round it and a point at its heart, from which picture selection cuts it out along its own edges.
/// </summary>
public static class MainSubject
{
    /// <summary>The subject, in the photo's upright pixels: the box round it, and the point it is picked at.</summary>
    public sealed record Found(PictureBox Box, PicturePoint Heart);

    /// <summary>How wide the frame's middle is taken to be, as a share of its sides: the spread of the weight a part gets for being central.</summary>
    private const double CentreSpread = 0.25;

    /// <summary>The least the near and the far must differ in nearness, on its 0 to 1 scale, for anything to stand out.</summary>
    private const double LeastSeparation = 0.12;

    /// <summary>The least and most of the frame a subject may cover: a speck is no subject, nor is everything.</summary>
    private const double LeastShare = 0.005, MostShare = 0.9;

    /// <summary>The box is let out by this share of the photo's sides, so picture selection sees the subject's edges whole.</summary>
    private const double Margin = 0.02;

    /// <summary>The subject on a photo <paramref name="width"/> × <paramref name="height"/>; null where nothing stands out from the rest.</summary>
    public static Found? Find(SceneDepthPlane plane, int width, int height)
    {
        int w = plane.Width, h = plane.Height;
        var nearness = plane.Nearness;
        if (w < 2 || h < 2 || nearness.Length < w * h) return null;

        if (Threshold(nearness) is not { } threshold) return null;

        var label = new int[w * h];
        var stack = new Stack<int>();
        Part? best = null;
        int next = 0;
        for (int start = 0; start < w * h; start++)
        {
            if (label[start] != 0 || nearness[start] < threshold) continue;
            var part = new Part(++next, w, h);
            label[start] = part.Label;
            stack.Push(start);
            while (stack.TryPop(out int at))
            {
                part.Add(at % w, at / w);
                foreach (int beside in Neighbours(at, w, h))
                {
                    if (label[beside] != 0 || nearness[beside] < threshold) continue;
                    label[beside] = part.Label;
                    stack.Push(beside);
                }
            }
            if (best is null || part.Weight > best.Weight) best = part;
        }
        if (best is null) return null;
        double share = (double)best.Count / (w * h);
        if (share < LeastShare || share > MostShare) return null;

        double sx = (double)width / w, sy = (double)height / h;
        double mx = Margin * width, my = Margin * height;
        var box = new PictureBox(Math.Max(0, best.Left * sx - mx), Math.Max(0, best.Top * sy - my),
                                 Math.Min(width, (best.Right + 1) * sx + mx), Math.Min(height, (best.Bottom + 1) * sy + my));
        var (hx, hy) = best.Heart(label);
        return new Found(box, new PicturePoint((hx + 0.5) * sx, (hy + 0.5) * sy, Include: true));
    }

    /// <summary>Otsu's threshold on nearness: where it splits best into near and far; null where the two are too alike to tell apart.</summary>
    internal static float? Threshold(ReadOnlySpan<float> nearness)
    {
        const int Levels = 256;
        var counts = new double[Levels];
        foreach (var n in nearness) counts[Math.Clamp((int)(n * (Levels - 1)), 0, Levels - 1)]++;
        double total = nearness.Length, sum = 0;
        for (int i = 0; i < Levels; i++) sum += i * counts[i];

        double farCount = 0, farSum = 0, bestSpread = -1;
        int bestLevel = -1;
        double bestFarMean = 0, bestNearMean = 0;
        for (int i = 0; i < Levels - 1; i++)
        {
            farCount += counts[i];
            farSum += i * counts[i];
            double nearCount = total - farCount;
            if (farCount == 0 || nearCount == 0) continue;
            double farMean = farSum / farCount, nearMean = (sum - farSum) / nearCount;
            double spread = farCount * nearCount * (farMean - nearMean) * (farMean - nearMean);
            if (spread <= bestSpread) continue;
            bestSpread = spread;
            bestLevel = i;
            bestFarMean = farMean;
            bestNearMean = nearMean;
        }
        if (bestLevel < 0 || (bestNearMean - bestFarMean) / (Levels - 1) < LeastSeparation) return null;
        return (bestLevel + 1f) / (Levels - 1);
    }

    private static IEnumerable<int> Neighbours(int at, int w, int h)
    {
        int x = at % w, y = at / w;
        if (x > 0) yield return at - 1;
        if (x < w - 1) yield return at + 1;
        if (y > 0) yield return at - w;
        if (y < h - 1) yield return at + w;
    }

    /// <summary>One connected part of the near: its size, its box, and how much of it lies around the frame's middle.</summary>
    private sealed class Part(int label, int w, int h)
    {
        public int Label { get; } = label;
        public int Count { get; private set; }
        public double Weight { get; private set; }
        public int Left { get; private set; } = int.MaxValue;
        public int Top { get; private set; } = int.MaxValue;
        public int Right { get; private set; } = -1;
        public int Bottom { get; private set; } = -1;
        private double _x, _y;
        private int _mostCentralX, _mostCentralY;
        private double _mostCentral = -1;

        public void Add(int x, int y)
        {
            double dx = (x + 0.5) / w - 0.5, dy = (y + 0.5) / h - 0.5;
            double weight = Math.Exp(-(dx * dx + dy * dy) / (2 * CentreSpread * CentreSpread));
            Count++;
            Weight += weight;
            _x += weight * x;
            _y += weight * y;
            if (weight > _mostCentral)
            {
                _mostCentral = weight;
                _mostCentralX = x;
                _mostCentralY = y;
            }
            Left = Math.Min(Left, x);
            Top = Math.Min(Top, y);
            Right = Math.Max(Right, x);
            Bottom = Math.Max(Bottom, y);
        }

        /// <summary>Where the part is picked: its centre of weight where that lies on it, else its point nearest the frame's middle.</summary>
        public (int X, int Y) Heart(int[] labels)
        {
            int cx = (int)Math.Round(_x / Weight), cy = (int)Math.Round(_y / Weight);
            return cx >= 0 && cx < w && cy >= 0 && cy < h && labels[cy * w + cx] == Label ? (cx, cy) : (_mostCentralX, _mostCentralY);
        }
    }
}
