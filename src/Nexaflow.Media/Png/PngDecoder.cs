using System.Buffers.Binary;
using System.IO.Compression;

namespace Nexaflow.Media.Png;

/// <summary>
/// Reads a PNG with no imaging library, from its specification alone: every colour type at every depth it allows — grey of 1, 2, 4, 8
/// and 16 bits, a palette of 1, 2, 4 and 8, colour, grey with alpha and colour with alpha of 8 and 16 — with the transparency a tRNS chunk
/// gives grey, colour and a palette, its rows interlaced (Adam7) or not, each row's filter undone. A critical chunk whose checksum is wrong,
/// or one this does not know, makes the file unreadable; an ancillary one is passed over, as libpng does. Of an animated PNG its default
/// image is read. Gamma, chromaticities and an embedded profile are left to whatever draws the samples.
/// </summary>
public static class PngDecoder
{
    private static ReadOnlySpan<byte> Signature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private const byte Grey = 0, Truecolour = 2, Indexed = 3, GreyWithAlpha = 4, TruecolourWithAlpha = 6;

    // Adam7: where each pass's first pixel lies, and how far apart its pixels are; a picture not interlaced is one pass of every pixel.
    private static ReadOnlySpan<byte> PassLeft => [0, 4, 0, 2, 0, 1, 0];
    private static ReadOnlySpan<byte> PassTop => [0, 0, 4, 0, 2, 0, 1];
    private static ReadOnlySpan<byte> PassAcross => [8, 8, 4, 4, 2, 2, 1];
    private static ReadOnlySpan<byte> PassDown => [8, 8, 8, 4, 4, 2, 2];

    /// <summary>
    /// The picture <paramref name="png"/> holds as sixteen-bit red, green, blue and alpha, the alpha not multiplied in, row by row: grey
    /// spread to all three, samples shallower than sixteen bits widened exactly (an 8-bit 255 is 65535, a 1-bit 1 the same), and a pixel
    /// its tRNS chunk names transparent given an alpha of 0. A palette index past the palette's end is opaque black, as libpng draws it.
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes are not a PNG this reads.</exception>
    public static (ushort[] Rgba, int Width, int Height) DecodeRgba16(ReadOnlySpan<byte> png)
    {
        var image = Read(png);
        var rgba = new ushort[image.Header.Width * image.Header.Height * 4];
        var data = image.Data.AsSpan();
        var passes = image.Header.Interlaced ? 7 : 1;
        for (var pass = 0; pass < passes; pass++)
        {
            var (left, top, across, down) = image.Header.Interlaced
                ? (PassLeft[pass], PassTop[pass], PassAcross[pass], PassDown[pass])
                : ((byte)0, (byte)0, (byte)1, (byte)1);
            var (wide, high) = image.Header.PassSize(left, top, across, down);
            if (wide == 0 || high == 0) continue;

            var rowBytes = image.Header.RowBytes(wide);
            Span<byte> above = new byte[rowBytes];
            for (var y = 0; y < high; y++)
            {
                var filter = data[0];
                var row = data.Slice(1, rowBytes);
                Unfilter(filter, row, above, image.Header.PixelBytes);
                Expand(image, row, wide, rgba, top + (y * down), left, across);
                above = row;
                data = data[(1 + rowBytes)..];
            }
        }

        return (rgba, image.Header.Width, image.Header.Height);
    }

    /// <summary>What IHDR says, and what follows from it for laying the samples out.</summary>
    private sealed record Header(int Width, int Height, int Depth, byte Colours, bool Interlaced)
    {
        public int Channels => Colours switch
        {
            Grey or Indexed => 1,
            GreyWithAlpha => 2,
            Truecolour => 3,
            _ => 4,
        };

        /// <summary>How many bytes a filter looks back: a whole pixel, or one byte where a pixel is smaller.</summary>
        public int PixelBytes => Math.Max(1, Channels * Depth / 8);

        public int RowBytes(int pixels) => checked((int)(((long)pixels * Channels * Depth + 7) / 8));

        public (int Wide, int High) PassSize(int left, int top, int across, int down) =>
            ((Width - left + across - 1) / across, (Height - top + down - 1) / down);

        /// <summary>The bytes every pass's rows take, each with the byte naming its filter.</summary>
        public long Inflated(bool interlaced)
        {
            if (!interlaced) return (long)Height * (1 + RowBytes(Width));
            long total = 0;
            for (var pass = 0; pass < 7; pass++)
            {
                var (wide, high) = PassSize(PassLeft[pass], PassTop[pass], PassAcross[pass], PassDown[pass]);
                if (wide > 0 && high > 0) total += (long)high * (1 + RowBytes(wide));
            }
            return total;
        }
    }

    /// <summary>A PNG's header, palette, transparency and image data inflated.</summary>
    private sealed record Image(Header Header, byte[] Palette, byte[] Transparency, byte[] Data);

    private static Image Read(ReadOnlySpan<byte> png)
    {
        if (png.Length < Signature.Length || !png[..Signature.Length].SequenceEqual(Signature))
            throw new InvalidDataException("This is not a PNG.");

        Header? header = null;
        byte[] palette = [], transparency = [];
        using var compressed = new MemoryStream();
        var at = Signature.Length;
        while (true)
        {
            if (png.Length - at < 12) throw new InvalidDataException("The PNG ends before its IEND chunk.");
            var length = BinaryPrimitives.ReadUInt32BigEndian(png[at..]);
            if (length > (uint)(png.Length - at - 12)) throw new InvalidDataException("A chunk of the PNG runs past its end.");
            var type = png.Slice(at + 4, 4);
            var body = png.Slice(at + 8, (int)length);
            var stated = BinaryPrimitives.ReadUInt32BigEndian(png[(at + 8 + (int)length)..]);
            at += 12 + (int)length;

            // A chunk whose name begins with a capital is one a reader cannot do without.
            var critical = (type[0] & 0x20) == 0;
            if ((PngEncoder.Crc32.Update(PngEncoder.Crc32.Update(0xFFFFFFFFu, type), body) ^ 0xFFFFFFFFu) != stated)
            {
                if (critical) throw new InvalidDataException($"The PNG's {Name(type)} chunk is damaged.");
                continue;
            }

            if (type.SequenceEqual("IHDR"u8) && header is null) header = HeaderOf(body);
            else if (header is null) throw new InvalidDataException("The PNG does not begin with its IHDR chunk.");
            else if (type.SequenceEqual("PLTE"u8)) palette = body.ToArray();
            else if (type.SequenceEqual("tRNS"u8)) transparency = body.ToArray();
            else if (type.SequenceEqual("IDAT"u8)) compressed.Write(body);
            else if (type.SequenceEqual("IEND"u8)) break;
            else if (critical) throw new InvalidDataException($"The PNG has a critical {Name(type)} chunk this does not read.");
        }

        if (header.Colours == Indexed && (palette.Length == 0 || palette.Length % 3 != 0 || palette.Length > 256 * 3))
            throw new InvalidDataException("The PNG's palette is missing or malformed.");
        if (!TransparencyFits(header, transparency, palette)) transparency = [];
        if ((long)header.Width * header.Height * 4 > Array.MaxLength)
            throw new InvalidDataException($"A {header.Width}x{header.Height} picture is too large to hold.");

        var inflated = header.Inflated(header.Interlaced);
        if (inflated > Array.MaxLength) throw new InvalidDataException($"A {header.Width}x{header.Height} picture is too large to hold.");
        var data = new byte[inflated];
        compressed.Position = 0;
        try
        {
            using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
            zlib.ReadExactly(data);
        }
        catch (EndOfStreamException)
        {
            throw new InvalidDataException("The PNG's image data ends before its last row.");
        }

        return new Image(header, palette, transparency, data);
    }

    private static Header HeaderOf(ReadOnlySpan<byte> body)
    {
        if (body.Length != 13) throw new InvalidDataException("The PNG's IHDR chunk is malformed.");
        var width = BinaryPrimitives.ReadInt32BigEndian(body);
        var height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
        var (depth, colours) = (body[8], body[9]);
        var allowed = colours switch
        {
            Grey => depth is 1 or 2 or 4 or 8 or 16,
            Indexed => depth is 1 or 2 or 4 or 8,
            Truecolour or GreyWithAlpha or TruecolourWithAlpha => depth is 8 or 16,
            _ => false,
        };
        if (width <= 0 || height <= 0 || !allowed || body[10] != 0 || body[11] != 0 || body[12] > 1)
            throw new InvalidDataException("The PNG's IHDR chunk names a picture this does not read.");
        return new Header(width, height, depth, colours, body[12] == 1);
    }

    /// <summary>Whether tRNS holds what its colour type gives it room for; one that does not is passed over, as libpng does.</summary>
    private static bool TransparencyFits(Header header, byte[] transparency, byte[] palette) => header.Colours switch
    {
        Grey => transparency.Length == 2,
        Truecolour => transparency.Length == 6,
        Indexed => transparency.Length <= palette.Length / 3,
        _ => false,
    };

    /// <summary>Undoes <paramref name="filter"/> on <paramref name="row"/>, each byte predicted from the row above and the pixel to its left.</summary>
    private static void Unfilter(byte filter, Span<byte> row, ReadOnlySpan<byte> above, int pixelBytes)
    {
        switch (filter)
        {
            case 0:
                return;
            case 1:
                for (var i = pixelBytes; i < row.Length; i++) row[i] += row[i - pixelBytes];
                return;
            case 2:
                for (var i = 0; i < row.Length; i++) row[i] += above[i];
                return;
            case 3:
                for (var i = 0; i < row.Length; i++) row[i] += (byte)(((i >= pixelBytes ? row[i - pixelBytes] : 0) + above[i]) >> 1);
                return;
            case 4:
                for (var i = 0; i < row.Length; i++)
                {
                    var (leftOf, upLeft) = i >= pixelBytes ? (row[i - pixelBytes], above[i - pixelBytes]) : ((byte)0, (byte)0);
                    row[i] += (byte)PngEncoder.Paeth(leftOf, above[i], upLeft);
                }
                return;
            default:
                throw new InvalidDataException($"A row of the PNG names filter {filter}, which PNG does not have.");
        }
    }

    /// <summary>One unfiltered row of a pass laid into the picture as sixteen-bit RGBA.</summary>
    private static void Expand(Image image, ReadOnlySpan<byte> row, int wide, Span<ushort> rgba, int y, int left, int across)
    {
        var header = image.Header;
        var depth = header.Depth;
        var widen = 65535 / ((1 << depth) - 1);
        var channels = header.Channels;
        for (var x = 0; x < wide; x++)
        {
            var at = ((y * header.Width) + left + (x * across)) * 4;
            switch (header.Colours)
            {
                case Grey:
                {
                    var grey = Sample(row, x, 0, channels, depth);
                    rgba[at] = rgba[at + 1] = rgba[at + 2] = (ushort)(grey * widen);
                    rgba[at + 3] = Keyed(image.Transparency, 0, grey, depth) ? (ushort)0 : ushort.MaxValue;
                    break;
                }
                case Truecolour:
                {
                    var (r, g, b) = (Sample(row, x, 0, channels, depth), Sample(row, x, 1, channels, depth), Sample(row, x, 2, channels, depth));
                    (rgba[at], rgba[at + 1], rgba[at + 2]) = ((ushort)(r * widen), (ushort)(g * widen), (ushort)(b * widen));
                    var clear = Keyed(image.Transparency, 0, r, depth) && Keyed(image.Transparency, 2, g, depth) && Keyed(image.Transparency, 4, b, depth);
                    rgba[at + 3] = clear ? (ushort)0 : ushort.MaxValue;
                    break;
                }
                case Indexed:
                {
                    var index = Sample(row, x, 0, channels, depth);
                    if (index * 3 < image.Palette.Length)
                    {
                        (rgba[at], rgba[at + 1], rgba[at + 2]) = ((ushort)(image.Palette[index * 3] * 257), (ushort)(image.Palette[(index * 3) + 1] * 257),
                                                                  (ushort)(image.Palette[(index * 3) + 2] * 257));
                        rgba[at + 3] = index < image.Transparency.Length ? (ushort)(image.Transparency[index] * 257) : ushort.MaxValue;
                    }
                    else
                    {
                        (rgba[at], rgba[at + 1], rgba[at + 2], rgba[at + 3]) = ((ushort)0, (ushort)0, (ushort)0, ushort.MaxValue);
                    }
                    break;
                }
                case GreyWithAlpha:
                    rgba[at] = rgba[at + 1] = rgba[at + 2] = (ushort)(Sample(row, x, 0, channels, depth) * widen);
                    rgba[at + 3] = (ushort)(Sample(row, x, 1, channels, depth) * widen);
                    break;
                default:
                    for (var c = 0; c < 4; c++) rgba[at + c] = (ushort)(Sample(row, x, c, channels, depth) * widen);
                    break;
            }
        }
    }

    /// <summary>Channel <paramref name="channel"/> of pixel <paramref name="x"/>, as the row stores it, packed below a byte or across two.</summary>
    private static int Sample(ReadOnlySpan<byte> row, int x, int channel, int channels, int depth)
    {
        var index = (x * channels) + channel;
        if (depth == 8) return row[index];
        if (depth == 16) return BinaryPrimitives.ReadUInt16BigEndian(row[(index * 2)..]);
        var bit = index * depth;
        return (row[bit >> 3] >> (8 - depth - (bit & 7))) & ((1 << depth) - 1);
    }

    /// <summary>Whether <paramref name="sample"/> is the one tRNS names at <paramref name="at"/>, at the picture's depth.</summary>
    private static bool Keyed(byte[] transparency, int at, int sample, int depth) =>
        transparency.Length > at && (BinaryPrimitives.ReadUInt16BigEndian(transparency.AsSpan(at)) & ((1 << depth) - 1)) == sample;

    private static string Name(ReadOnlySpan<byte> type) => System.Text.Encoding.ASCII.GetString(type);
}
