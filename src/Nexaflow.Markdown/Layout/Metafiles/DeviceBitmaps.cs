using Nexaflow.Markdown.Prose;

namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// A bitmap as a metafile keeps one — a device-independent bitmap's header and colour table, its pixels apart — read into pixels, or handed
/// to the medium as the file it would be where it is compressed in a way only a codec reads (run lengths, a JPEG, a PNG).
/// </summary>
internal static class DeviceBitmaps
{
    private const uint Rgb = 0, RunLength8 = 1, RunLength4 = 2, BitFields = 3, Jpeg = 4, Png = 5, AlphaBitFields = 6;

    /// <summary>
    /// The bitmap whose header and colour table stand in <paramref name="info"/> and whose pixels stand in <paramref name="bits"/>, as a picture
    /// — its alpha kept, as multiplied in already, where <paramref name="alpha"/> says the metafile blends with it; otherwise every pixel solid,
    /// but for those of the colour <paramref name="clear"/> names, which are left out. Null where they hold no bitmap the medium reads.
    /// </summary>
    public static LayoutPicture? Picture(ILayoutMedium medium, byte[] info, byte[] bits, bool alpha = false, uint? clear = null)
    {
        if (Pixels(info, bits, alpha, clear) is { } pixels) return medium.Picture(pixels);
        if (info.Length < 40 || bits.Length == 0) return null;

        var bytes = new MetafileBytes(info);
        var compression = bytes.U32(16);
        if (compression == Jpeg) return medium.Decoded(new EmbeddedPicture("image/jpeg", bits, null, null), 12);
        if (compression == Png) return medium.Decoded(new EmbeddedPicture("image/png", bits, null, null), 12);

        // Run lengths: the file a BMP would be — a file header before the bitmap — which the codec reads.
        var file = new byte[14 + info.Length + bits.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BitConverter.TryWriteBytes(file.AsSpan(2), file.Length);
        BitConverter.TryWriteBytes(file.AsSpan(10), 14 + info.Length);
        info.CopyTo(file, 14);
        bits.CopyTo(file, 14 + info.Length);
        return medium.Decoded(new EmbeddedPicture("image/bmp", file, null, null), 12);
    }

    /// <summary>How many pixels across and down the bitmap whose header stands in <paramref name="info"/> is — nought where it holds none.</summary>
    public static (int Across, int Down) Size(byte[] info)
    {
        var bytes = new MetafileBytes(info);
        return bytes.U32(0) == 12 ? (bytes.U16(4), bytes.U16(6)) : (Math.Abs(bytes.I32(4)), Math.Abs(bytes.I32(8)));
    }

    /// <summary>
    /// The part of a bitmap a record names — its corner and size, in its pixels — counted from the top: a bitmap kept bottom row first counts
    /// its rows from the bottom.
    /// </summary>
    public static LayoutRect Source(byte[] info, int x, int y, int wide, int tall)
    {
        var bytes = new MetafileBytes(info);
        var down = bytes.U32(0) == 12 ? bytes.I16(6) : bytes.I32(8);
        return new LayoutRect(x, down > 0 ? down - y - tall : y, wide, tall);
    }

    /// <summary>A bitmap packed whole — its header and colour table, then its pixels — parted into the two.</summary>
    public static (byte[] Info, byte[] Bits) Parted(byte[] packed)
    {
        var bytes = new MetafileBytes(packed);
        var header = bytes.U32(0);
        if (header < 12 || header > packed.Length) return ([], []);

        var core = header == 12;
        var depth = core ? bytes.U16(10) : bytes.U16(14);
        var compression = core ? 0 : bytes.U32(16);
        var used = core ? 0 : bytes.U32(32);
        var entries = depth <= 8 ? (used > 0 ? (int)Math.Min(used, 256) : 1 << depth) : (int)Math.Min(used, 256);
        var masks = header == 40 && compression is BitFields ? 12 : header == 40 && compression is AlphaBitFields ? 16 : 0;
        var length = (int)Math.Min(packed.Length, header + masks + (entries * (core ? 3 : 4)));
        return (packed[..length], packed[length..]);
    }

    /// <summary>
    /// An uncompressed bitmap's pixels, top row first, four bytes to each — blue, green, red, alpha — or null where it is compressed or holds
    /// none: solid, but for its alpha where <paramref name="alpha"/> says it is blended with it, and for the colour <paramref name="clear"/>
    /// names, left out.
    /// </summary>
    public static LayoutPixels? Pixels(byte[] info, byte[] bits, bool alpha = false, uint? clear = null)
    {
        var bytes = new MetafileBytes(info);
        var header = bytes.U32(0);
        bool core = header == 12;
        if (!core && header < 40) return null;

        int across, down, depth;
        uint compression;
        if (core) (across, down, depth, compression) = (bytes.U16(4), bytes.I16(6), bytes.U16(10), Rgb);
        else (across, down, depth, compression) = (bytes.I32(4), bytes.I32(8), bytes.U16(14), bytes.U32(16));

        if (across <= 0 || down == 0 || compression is not (Rgb or BitFields or AlphaBitFields)) return null;
        if (depth is not (1 or 4 or 8 or 16 or 24 or 32)) return null;

        var topDown = down < 0;
        down = Math.Abs(down);
        if ((long)across * down > 64L * 1024 * 1024) return null;

        // The colour table: as many entries as it says it uses, or as many as its depth can name.
        var tableAt = (int)header;
        uint red = 0, green = 0, blue = 0, opacity = 0;
        if (compression is BitFields or AlphaBitFields)
        {
            // The masks stand in the header from its fifty-two-byte version on, and after the forty-byte one otherwise.
            var masksAt = header >= 52 ? 40 : (int)header;
            (red, green, blue) = (bytes.U32(masksAt), bytes.U32(masksAt + 4), bytes.U32(masksAt + 8));
            opacity = compression == AlphaBitFields || header >= 56 ? bytes.U32(masksAt + 12) : 0;
            if (header < 52) tableAt += compression == AlphaBitFields ? 16 : 12;
        }
        else if (depth == 16) (red, green, blue) = (0x7C00, 0x03E0, 0x001F);

        var entries = depth <= 8 ? (core ? 1 << depth : (int)(bytes.U32(32) is var used and > 0 ? used : 1u << depth)) : 0;
        var entry = core ? 3 : 4;
        var table = new uint[Math.Max(entries, 0)];
        for (var at = 0; at < table.Length; at++)
        {
            var from = tableAt + (at * entry);
            table[at] = 0xFF000000u | ((uint)bytes.U8(from + 2) << 16) | ((uint)bytes.U8(from + 1) << 8) | bytes.U8(from);
        }

        var stride = ((across * depth) + 31) / 32 * 4;
        if ((long)stride * down > bits.Length) down = bits.Length / Math.Max(stride, 1);
        if (down == 0) return null;

        var output = new byte[across * down * 4];
        var hasAlpha = false;
        for (var row = 0; row < down; row++)
        {
            var source = (topDown ? row : down - 1 - row) * stride;
            var target = row * across * 4;
            for (var x = 0; x < across; x++)
            {
                uint argb = depth switch
                {
                    1 => Entry(table, (bits[source + (x >> 3)] >> (7 - (x & 7))) & 1),
                    4 => Entry(table, (bits[source + (x >> 1)] >> ((x & 1) == 0 ? 4 : 0)) & 0xF),
                    8 => Entry(table, bits[source + x]),
                    16 => Masked(BitConverter.ToUInt16(bits, source + (x * 2)), red, green, blue, 0),
                    24 => 0xFF000000u | ((uint)bits[source + (x * 3) + 2] << 16) | ((uint)bits[source + (x * 3) + 1] << 8) | bits[source + (x * 3)],
                    _ => compression == Rgb
                        ? ((uint)bits[source + (x * 4) + 3] << 24) | ((uint)bits[source + (x * 4) + 2] << 16) | ((uint)bits[source + (x * 4) + 1] << 8) | bits[source + (x * 4)]
                        : Masked(BitConverter.ToUInt32(bits, source + (x * 4)), red, green, blue, opacity),
                };

                if (depth == 32 && (argb >> 24) != 0) hasAlpha = true;

                output[target + (x * 4)] = (byte)argb;
                output[target + (x * 4) + 1] = (byte)(argb >> 8);
                output[target + (x * 4) + 2] = (byte)(argb >> 16);
                output[target + (x * 4) + 3] = (byte)(argb >> 24);
            }
        }

        // A bitmap blended with alpha keeps its own, multiplied in already; every other is solid — a 32-bit one's spare byte is no alpha to GDI.
        var blended = alpha && depth == 32 && hasAlpha;
        if (!blended)
            for (var at = 3; at < output.Length; at += 4) output[at] = 255;

        // A colour left out — GDI's 0x00BBGGRR, the pixel's blue, green, red — is left wholly clear.
        if (clear is { } left)
            for (var at = 0; at < output.Length; at += 4)
                if (output[at] == (byte)(left >> 16) && output[at + 1] == (byte)(left >> 8) && output[at + 2] == (byte)left)
                    output[at] = output[at + 1] = output[at + 2] = output[at + 3] = 0;

        return new LayoutPixels(output, across, down, blended || clear is not null ? LayoutPixelFormat.Pbgra32 : LayoutPixelFormat.Bgra32);
    }

    private static uint Entry(uint[] table, int index) => index < table.Length ? table[index] : 0xFF000000u;

    /// <summary>A pixel whose channels stand where the masks say, each stretched to eight bits.</summary>
    private static uint Masked(uint pixel, uint red, uint green, uint blue, uint opacity)
    {
        static uint Channel(uint pixel, uint mask)
        {
            if (mask == 0) return 0;
            var shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
            var width = System.Numerics.BitOperations.PopCount(mask);
            var value = (pixel & mask) >> shift;
            return width >= 8 ? value >> (width - 8) : (value * 255) / ((1u << width) - 1);
        }

        var alpha = opacity == 0 ? 255u : Channel(pixel, opacity);
        return (alpha << 24) | (Channel(pixel, red) << 16) | (Channel(pixel, green) << 8) | Channel(pixel, blue);
    }
}
