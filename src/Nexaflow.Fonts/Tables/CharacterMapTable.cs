namespace Nexaflow.Fonts;

/// <summary>
/// A face's <c>cmap</c>: which characters it draws, and with which glyph. Listing every character reads the widest subtable — full
/// Unicode (format 12/13) before the Basic Multilingual Plane (format 4), then the small formats, and a symbol font's own encoding when
/// it has nothing else. Finding one character's glyph reads the face's Unicode subtable: the full repertoire's (format 12) first, else
/// the basic plane's (format 4).
/// </summary>
public sealed class CharacterMapTable
{
    /// <summary>The most characters a map is read for — every Unicode scalar value, so a broken range cannot run away.</summary>
    private const int MaxCodePoint = 0x10FFFF;

    private readonly ReadOnlyMemory<byte> _cmap;
    private readonly int _at;
    private readonly int _format;

    private CharacterMapTable(ReadOnlyMemory<byte> cmap, int at, int format) => (_cmap, _at, _format) = (cmap, at, format);

    /// <summary>The map <paramref name="cmap"/> holds, its Unicode subtable found; one that maps nothing where it has none.</summary>
    public static CharacterMapTable Read(ReadOnlyMemory<byte> cmap)
    {
        var span = cmap.Span;
        var tables = SfntBytes.U16OrZero(span, 2);
        (int At, int Format) best = (0, 0);
        var rank = 0;

        for (var index = 0; index < tables; index++)
        {
            var record = 4 + (8 * index);
            var platform = SfntBytes.U16OrZero(span, record);
            var encoding = SfntBytes.U16OrZero(span, record + 2);
            var at = (int)Math.Min(SfntBytes.U32OrZero(span, record + 4), int.MaxValue);
            if (at <= 0 || at + 4 > span.Length) continue;

            var format = SfntBytes.U16OrZero(span, at);
            var unicode = platform == 0 || (platform == 3 && encoding is 1 or 10);
            if (!unicode) continue;

            var ranked = format switch
            {
                12 => 2,
                4 => 1,
                _ => 0,
            };

            if (ranked > rank)
            {
                rank = ranked;
                best = (at, format);
            }
        }

        return new CharacterMapTable(cmap, best.At, best.Format);
    }

    /// <summary>The glyph <paramref name="codepoint"/> is drawn with — nought where the face has none.</summary>
    public ushort Glyph(int codepoint)
    {
        var cmap = _cmap.Span;
        var at = _at;
        if (at <= 0) return 0;

        if (_format == 12)
        {
            var groups = (int)Math.Min(SfntBytes.U32OrZero(cmap, at + 12), int.MaxValue);
            var (low, high) = (0, groups - 1);
            while (low <= high)
            {
                var middle = (low + high) >>> 1;
                var group = at + 16 + (12 * middle);
                var start = SfntBytes.U32OrZero(cmap, group);
                var end = SfntBytes.U32OrZero(cmap, group + 4);
                if (codepoint < start) high = middle - 1;
                else if (codepoint > end) low = middle + 1;
                else return (ushort)(SfntBytes.U32OrZero(cmap, group + 8) + (uint)(codepoint - start));
            }

            return 0;
        }

        if (_format != 4 || codepoint > 0xFFFF) return 0;

        var segmentsTwice = SfntBytes.U16OrZero(cmap, at + 6);
        var segments = segmentsTwice / 2;
        var ends = at + 14;
        var starts = ends + segmentsTwice + 2;
        var deltas = starts + segmentsTwice;
        var ranges = deltas + segmentsTwice;

        var (first, last) = (0, segments - 1);
        while (first <= last)
        {
            var middle = (first + last) >>> 1;
            var end = SfntBytes.U16OrZero(cmap, ends + (2 * middle));
            var start = SfntBytes.U16OrZero(cmap, starts + (2 * middle));
            if (codepoint > end) first = middle + 1;
            else if (codepoint < start) last = middle - 1;
            else
            {
                var delta = SfntBytes.U16OrZero(cmap, deltas + (2 * middle));
                var rangeAt = ranges + (2 * middle);
                var range = SfntBytes.U16OrZero(cmap, rangeAt);
                if (range == 0) return (ushort)((codepoint + delta) & 0xFFFF);

                var glyph = SfntBytes.U16OrZero(cmap, rangeAt + range + (2 * (codepoint - start)));
                return glyph == 0 ? (ushort)0 : (ushort)((glyph + delta) & 0xFFFF);
            }
        }

        return 0;
    }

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
