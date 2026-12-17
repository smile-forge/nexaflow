namespace Nexaflow.Media.Gif;

/// <summary>
/// A palette chosen from a picture's colours by median cut (Heckbert): the colours, counted five bits a channel, split again and again —
/// always the part whose pixels times its widest spread is greatest, across that spread, where half its pixels lie each side — until there
/// are as many parts as colours wanted, each part's colour the mean of the pixels in it; then each pixel is given the nearest of them.
/// </summary>
internal static class MedianCut
{
    private const int Shift = 3;
    private const int Side = 256 >> Shift;

    /// <summary>At most <paramref name="most"/> colours for <paramref name="colours"/> (0xRRGGBB), and each pixel's nearest among them.</summary>
    public static (int[] Palette, byte[] Indices) Chosen(int[] colours, int most)
    {
        var counts = new long[Side * Side * Side];
        var sums = new long[Side * Side * Side * 3];
        foreach (var colour in colours)
        {
            var (r, g, b) = (colour >> 16 & 0xFF, colour >> 8 & 0xFF, colour & 0xFF);
            var cell = Cell(r >> Shift, g >> Shift, b >> Shift);
            counts[cell]++;
            sums[cell * 3] += r;
            sums[(cell * 3) + 1] += g;
            sums[(cell * 3) + 2] += b;
        }

        var parts = new List<Part> { Part.Fitted(counts, new Part(0, Side - 1, 0, Side - 1, 0, Side - 1, 0)) };
        while (parts.Count < most)
        {
            var widest = -1;
            long greatest = 0;
            for (var p = 0; p < parts.Count; p++)
            {
                var weight = parts[p].Pixels * parts[p].Spread;
                if (parts[p].Spread > 0 && weight > greatest) (widest, greatest) = (p, weight);
            }
            if (widest < 0) break;

            var (low, high) = parts[widest].Split(counts);
            parts[widest] = low;
            parts.Add(high);
        }

        var palette = parts.Select(part => part.Mean(counts, sums)).ToArray();
        var nearest = new Dictionary<int, byte>();
        var indices = new byte[colours.Length];
        for (var i = 0; i < colours.Length; i++)
        {
            if (!nearest.TryGetValue(colours[i], out var place))
            {
                place = Nearest(palette, colours[i]);
                nearest.Add(colours[i], place);
            }
            indices[i] = place;
        }
        return (palette, indices);
    }

    private static int Cell(int r, int g, int b) => (((r * Side) + g) * Side) + b;

    private static byte Nearest(int[] palette, int colour)
    {
        var (r, g, b) = (colour >> 16 & 0xFF, colour >> 8 & 0xFF, colour & 0xFF);
        var (best, closest) = (0, int.MaxValue);
        for (var p = 0; p < palette.Length; p++)
        {
            int dr = (palette[p] >> 16 & 0xFF) - r, dg = (palette[p] >> 8 & 0xFF) - g, db = (palette[p] & 0xFF) - b;
            var distance = (dr * dr) + (dg * dg) + (db * db);
            if (distance < closest) (best, closest) = (p, distance);
        }
        return (byte)best;
    }

    /// <summary>A box of cells, its bounds inclusive, and the pixels in it.</summary>
    private readonly record struct Part(int R0, int R1, int G0, int G1, int B0, int B1, long Pixels)
    {
        /// <summary>How far apart its farthest cells lie along its longest side.</summary>
        public int Spread => Math.Max(R1 - R0, Math.Max(G1 - G0, B1 - B0));

        /// <summary><paramref name="part"/> shrunk to the cells that hold pixels, and how many they hold.</summary>
        public static Part Fitted(long[] counts, Part part)
        {
            int r0 = Side, r1 = -1, g0 = Side, g1 = -1, b0 = Side, b1 = -1;
            long pixels = 0;
            for (var r = part.R0; r <= part.R1; r++)
            for (var g = part.G0; g <= part.G1; g++)
            for (var b = part.B0; b <= part.B1; b++)
            {
                var count = counts[Cell(r, g, b)];
                if (count == 0) continue;
                pixels += count;
                (r0, r1) = (Math.Min(r0, r), Math.Max(r1, r));
                (g0, g1) = (Math.Min(g0, g), Math.Max(g1, g));
                (b0, b1) = (Math.Min(b0, b), Math.Max(b1, b));
            }
            return new Part(r0, r1, g0, g1, b0, b1, pixels);
        }

        /// <summary>Halves, across its longest side, where half its pixels lie below the cut; each shrunk to its cells.</summary>
        public (Part Low, Part High) Split(long[] counts)
        {
            var axis = R1 - R0 >= G1 - G0 && R1 - R0 >= B1 - B0 ? 0 : G1 - G0 >= B1 - B0 ? 1 : 2;
            var (from, to) = axis switch { 0 => (R0, R1), 1 => (G0, G1), _ => (B0, B1) };
            long below = 0;
            var cut = from;
            for (var at = from; at < to; at++)
            {
                below += Slice(counts, axis, at);
                cut = at;
                if (below * 2 >= Pixels) break;
            }

            var low = axis switch { 0 => this with { R1 = cut }, 1 => this with { G1 = cut }, _ => this with { B1 = cut } };
            var high = axis switch { 0 => this with { R0 = cut + 1 }, 1 => this with { G0 = cut + 1 }, _ => this with { B0 = cut + 1 } };
            return (Fitted(counts, low), Fitted(counts, high));
        }

        /// <summary>The mean of the pixels in it, as 0xRRGGBB.</summary>
        public int Mean(long[] counts, long[] sums)
        {
            long r = 0, g = 0, b = 0;
            for (var ri = R0; ri <= R1; ri++)
            for (var gi = G0; gi <= G1; gi++)
            for (var bi = B0; bi <= B1; bi++)
            {
                var cell = Cell(ri, gi, bi);
                (r, g, b) = (r + sums[cell * 3], g + sums[(cell * 3) + 1], b + sums[(cell * 3) + 2]);
            }
            return (int)(((r + (Pixels / 2)) / Pixels) << 16 | ((g + (Pixels / 2)) / Pixels) << 8 | ((b + (Pixels / 2)) / Pixels));
        }

        private long Slice(long[] counts, int axis, int at)
        {
            long pixels = 0;
            for (var r = axis == 0 ? at : R0; r <= (axis == 0 ? at : R1); r++)
            for (var g = axis == 1 ? at : G0; g <= (axis == 1 ? at : G1); g++)
            for (var b = axis == 2 ? at : B0; b <= (axis == 2 ? at : B1); b++)
                pixels += counts[Cell(r, g, b)];
            return pixels;
        }
    }
}
