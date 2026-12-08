namespace Nexaflow.Features.Font.Models;

/// <summary>
/// A face's <c>cmap</c>: which characters it draws. Of the subtables a font carries, the widest Unicode one is read — full
/// Unicode (format 12/13) before the Basic Multilingual Plane (format 4), then the small formats — and a symbol font's own
/// encoding when it has nothing else.
/// </summary>
internal static class CharacterMap
{
    /// <summary>The most characters a map is read for — every Unicode scalar value, so a broken range cannot run away.</summary>
    private const int MaxCodePoint = 0x10FFFF;

    /// <summary>True when the face carries a Windows symbol subtable (platform 3, encoding 0).</summary>
    public static bool HasSymbolEncoding(ReadOnlySpan<byte> cmap)
    {
        if (cmap.Length < 4) return false;
        int count = SfntBytes.U16(cmap, 2);
        for (var i = 0; i < count && 4 + i * 8 + 8 <= cmap.Length; i++)
            if (SfntBytes.U16(cmap, 4 + i * 8) == 3 && SfntBytes.U16(cmap, 4 + i * 8 + 2) == 0) return true;
        return false;
    }

    /// <summary>Every character the face maps to a glyph other than the missing one, in order; empty for a map it cannot read.</summary>
    public static IReadOnlyList<int> CodePoints(ReadOnlySpan<byte> cmap)
    {
        if (cmap.Length < 4) return [];

        var best = -1;
        var bestRank = 0;
        int count = SfntBytes.U16(cmap, 2);
        for (var i = 0; i < count && 4 + i * 8 + 8 <= cmap.Length; i++)
        {
            var at = 4 + i * 8;
            var offset = SfntBytes.U32(cmap, at + 4);
            if (offset + 2 > (uint)cmap.Length) continue;

            var rank = Rank(SfntBytes.U16(cmap, at), SfntBytes.U16(cmap, at + 2), SfntBytes.U16(cmap, (int)offset));
            if (rank > bestRank) { bestRank = rank; best = (int)offset; }
        }
        if (best < 0) return [];

        var found = new SortedSet<int>();
        try
        {
            var table = cmap[best..];
            switch (SfntBytes.U16(table, 0))
            {
                case 0:       Format0(table, found);  break;
                case 4:       Format4(table, found);  break;
                case 6:       Format6(table, found);  break;
                case 12 or 13: Format12(table, found); break;
            }
        }
        catch (ArgumentOutOfRangeException) { /* a truncated subtable: what was read before the break is what it maps */ }
        catch (IndexOutOfRangeException) { }

        return [.. found];
    }

    /// <summary>How much a subtable is worth reading: full Unicode first, then the BMP, then a symbol map, then anything readable.</summary>
    private static int Rank(int platform, int encoding, int format)
    {
        if (format is not (0 or 4 or 6 or 12 or 13)) return 0;
        return (platform, encoding, format) switch
        {
            (3, 10, 12 or 13) or (0, 4 or 6, 12 or 13) => 6,
            (3, 1, _) or (0, 3, _) => 5,
            (0, _, _) => 4,
            (3, 0, _) => 3,
            _ => 1,
        };
    }

    private static void Format0(ReadOnlySpan<byte> t, SortedSet<int> found)
    {
        for (var c = 0; c < 256; c++)
            if (t[6 + c] != 0) found.Add(c);
    }

    private static void Format4(ReadOnlySpan<byte> t, SortedSet<int> found)
    {
        int segments = SfntBytes.U16(t, 6) / 2;
        int ends = 14, starts = 16 + segments * 2, deltas = starts + segments * 2, ranges = deltas + segments * 2;
        for (var s = 0; s < segments; s++)
        {
            int end = SfntBytes.U16(t, ends + s * 2);
            int start = SfntBytes.U16(t, starts + s * 2);
            int delta = SfntBytes.U16(t, deltas + s * 2);
            int rangeAt = ranges + s * 2;
            int range = SfntBytes.U16(t, rangeAt);
            for (var c = start; c <= end && c != 0xFFFF; c++)
            {
                int glyph;
                if (range == 0) glyph = (c + delta) & 0xFFFF;
                else
                {
                    glyph = SfntBytes.U16(t, rangeAt + range + (c - start) * 2);
                    if (glyph != 0) glyph = (glyph + delta) & 0xFFFF;
                }
                if (glyph != 0) found.Add(c);
            }
        }
    }

    private static void Format6(ReadOnlySpan<byte> t, SortedSet<int> found)
    {
        int first = SfntBytes.U16(t, 6);
        int count = SfntBytes.U16(t, 8);
        for (var i = 0; i < count; i++)
            if (SfntBytes.U16(t, 10 + i * 2) != 0) found.Add(first + i);
    }

    private static void Format12(ReadOnlySpan<byte> t, SortedSet<int> found)
    {
        var groups = SfntBytes.U32(t, 12);
        for (var g = 0u; g < groups; g++)
        {
            var at = 16 + (int)g * 12;
            var start = SfntBytes.U32(t, at);
            var end = Math.Min(SfntBytes.U32(t, at + 4), MaxCodePoint);
            var glyph = SfntBytes.U32(t, at + 8);
            for (var c = start; c <= end; c++)
                if (glyph != 0 || c != start) found.Add((int)c);
            if (found.Count > MaxCodePoint) return;
        }
    }
}
