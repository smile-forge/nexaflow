using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Nexaflow.Media.Jpeg;
using Nexaflow.Media.Photoshop;

namespace Nexaflow.Media.Tiff;

/// <summary>
/// A TIFF's first image decoded whole: its pixels at the depth its file holds, the colour profile it carries, which way up it is meant to
/// be seen, and whether it is grey.
/// </summary>
/// <param name="IsDeep">Whether <see cref="Pixels"/> are sixteen-bit red, green, blue and alpha, eight bytes a pixel in this machine's byte
/// order — as they are where the file's samples are deeper than eight bits, or floating point; otherwise they are eight-bit blue, green, red
/// and alpha. The alpha is not multiplied in either way.</param>
/// <param name="Profile">The ICC profile the file embeds; null where it embeds none.</param>
/// <param name="Orientation">Its orientation tag, 1 to 8, as EXIF numbers them; 1 where it states none.</param>
/// <param name="IsGrey">Whether its samples are shades of grey alone, with no transparency.</param>
public sealed record TiffPicture(int Width, int Height, bool IsDeep, byte[] Pixels, byte[]? Profile, int Orientation, bool IsGrey)
{
    /// <summary>The bytes one row of <see cref="Pixels"/> takes.</summary>
    public int RowBytes => Width * (IsDeep ? 8 : 4);
}

/// <summary>
/// Reads a TIFF with no imaging library: classic TIFF and BigTIFF in either byte order; strips or tiles, chunky or planar; uncompressed,
/// PackBits, LZW, Deflate, JPEG (with its shared tables) and the fax codings (modified Huffman, T.4 one- and two-dimensional, T.6); the
/// horizontal and floating-point predictors; bilevel, grey and palette pictures of 1 to 16 bits, RGB and CMYK of 8 and 16, YCbCr however
/// subsampled, and grey and RGB of 16-, 32- and 64-bit floating point; associated and unassociated alpha. Its first image is read. Old-style
/// JPEG (compression 6), CIELab and signed integer samples are not read.
/// </summary>
public static class TiffDecoder
{
    private const int ImageWidth = 256, ImageLength = 257, BitsPerSample = 258, CompressionTag = 259, PhotometricTag = 262,
        FillOrderTag = 266, StripOffsets = 273, SamplesPerPixel = 277, RowsPerStrip = 278, StripByteCounts = 279, PlanarConfiguration = 284,
        T4Options = 292, T6Options = 293, PredictorTag = 317, ColorMap = 320, TileWidth = 322, TileLength = 323, TileOffsets = 324,
        TileByteCounts = 325, InkSet = 332, NumberOfInks = 334, ExtraSamplesTag = 338, SampleFormatTag = 339, JpegTablesTag = 347,
        YCbCrCoefficients = 529, YCbCrSubSampling = 530, ReferenceBlackWhite = 532, IccProfile = 34675;

    private const int WhiteIsZero = 0, BlackIsZero = 1, Rgb = 2, Palette = 3, Separated = 5, YCbCr = 6;

    private const int Uncompressed = 1, ModifiedHuffman = 2, FaxT4 = 3, FaxT6 = 4, Lzw = 5, Jpeg = 7, Deflate = 8, AdobeDeflate = 32946,
        PackBits = 32773;

    /// <summary>Whether <paramref name="bytes"/> begin as a TIFF does.</summary>
    public static bool IsTiff(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 4
        && ((bytes[0] == 'I' && bytes[1] == 'I' && bytes[3] == 0 && bytes[2] is 42 or 43)
            || (bytes[0] == 'M' && bytes[1] == 'M' && bytes[2] == 0 && bytes[3] is 42 or 43));

    /// <summary>The first image <paramref name="tiff"/> holds.</summary>
    /// <exception cref="InvalidDataException">It is no TIFF, or one this does not read, or it is damaged.</exception>
    public static TiffPicture Decode(byte[] tiff)
    {
        var directory = TiffDirectory.Read(tiff) ?? throw new InvalidDataException("This is not a TIFF.");
        var layout = Layout.Of(directory);
        var canvas = new Canvas(layout.Width, layout.Height, layout.Deep);

        var planes = layout.Planar ? layout.Samples : 1;
        var chunks = layout.Across * layout.Down;
        for (var chunk = 0; chunk < chunks; chunk++)
        {
            var (left, top) = (chunk % layout.Across * layout.ChunkWidth, chunk / layout.Across * layout.ChunkHeight);
            var rows = layout.Tiled ? layout.ChunkHeight : Math.Min(layout.ChunkHeight, layout.Height - top);
            var decoded = new byte[planes][];
            for (var plane = 0; plane < planes; plane++)
                decoded[plane] = Decompressed(tiff, layout, (plane * chunks) + chunk, rows);
            layout.Place(decoded, rows, left, top, canvas);
        }

        return new TiffPicture(layout.Width, layout.Height, layout.Deep, canvas.Pixels,
                               directory.Bytes(IccProfile)?.ToArray(), directory.Orientation, layout.IsGrey);
    }

    /// <summary>One strip's or tile's samples, decompressed, in this machine's byte order, its predictor undone.</summary>
    private static byte[] Decompressed(byte[] tiff, Layout layout, int index, int rows)
    {
        if (index >= layout.Offsets.Length) throw new InvalidDataException("The TIFF names fewer strips or tiles than its picture needs.");
        var at = layout.Offsets[index];
        var count = layout.Counts is { } counts && index < counts.Length ? counts[index] : layout.ChunkBytes(rows);
        if (at < 0 || at > tiff.Length || count < 0) throw new InvalidDataException("A strip or tile of the TIFF lies outside the file.");
        var data = tiff.AsSpan((int)at, (int)Math.Min(count, tiff.Length - at));

        if (layout.Compression == Jpeg) return Jpegged(data, layout, rows);

        var expected = layout.ChunkBytes(rows);
        var bytes = new byte[expected];
        var coded = layout.ReversedBits && layout.Compression is Uncompressed or ModifiedHuffman or FaxT4 or FaxT6
            ? Reverse(data) : data;
        switch (layout.Compression)
        {
            case Uncompressed:
                if (coded.Length < expected) throw new InvalidDataException("A strip or tile of the TIFF ends before its pixels do.");
                coded[..expected].CopyTo(bytes);
                break;
            case PackBits:
                PhotoshopChannels.UnpackBits(coded, bytes);
                break;
            case Lzw:
                LzwDecode(coded, bytes);
                break;
            case Deflate or AdobeDeflate:
                Inflate(coded, bytes);
                break;
            default:
            {
                var coding = layout.Compression switch { ModifiedHuffman => FaxCoding.ModifiedHuffman, FaxT4 => FaxCoding.T4, _ => FaxCoding.T6 };
                bytes = FaxDecoder.Decode(coded, layout.ChunkWidth, rows, coding, layout.TwoDimensional);
                // A fax's black is a set bit, which is what WhiteIsZero means; BlackIsZero means the reverse.
                if (layout.Photometric == BlackIsZero) for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)~bytes[i];
                return bytes;
            }
        }

        layout.Native(bytes, rows);
        return bytes;
    }

    /// <summary>A JPEG-compressed strip or tile, its tables the shared ones where it has none of its own, as eight-bit chunky samples.</summary>
    private static byte[] Jpegged(ReadOnlySpan<byte> data, Layout layout, int rows)
    {
        byte[] stream;
        if (layout.JpegTables is { Length: > 4 } tables && data.Length > 2)
        {
            // The tables are a JPEG of their own, SOI to EOI; the strip begins with its own SOI. Spliced, they are one JPEG.
            stream = new byte[tables.Length - 2 + data.Length - 2];
            tables.AsSpan(0, tables.Length - 2).CopyTo(stream);
            data[2..].CopyTo(stream.AsSpan(tables.Length - 2));
        }
        else
        {
            stream = data.ToArray();
        }

        JpegImage image;
        try
        {
            image = JpegDecoder.Decode(stream, new JpegDecodeOptions { SourceColourSpace = layout.JpegSource, Parallel = false });
        }
        catch (JpegException ex)
        {
            throw new InvalidDataException($"A JPEG strip or tile of the TIFF cannot be read: {ex.Message}", ex);
        }

        var samples = layout.Samples;
        if (image.Components != samples || image.Precision != 8 || image.Width < Math.Min(layout.ChunkWidth, layout.Width) || image.Height < rows)
            throw new InvalidDataException("A JPEG strip or tile of the TIFF is not the picture its directory describes.");

        // The decoded picture, cut or padded to the strip's or tile's own width.
        var into = new byte[layout.ChunkWidth * rows * samples];
        var from = image.Samples.Span;
        var copied = Math.Min(image.Width, layout.ChunkWidth) * samples;
        for (var y = 0; y < rows; y++)
            from.Slice(y * image.Width * samples, copied).CopyTo(into.AsSpan(y * layout.ChunkWidth * samples));
        return into;
    }

    private static byte[] Reverse(ReadOnlySpan<byte> data)
    {
        var reversed = new byte[data.Length];
        for (var i = 0; i < data.Length; i++)
        {
            var b = data[i];
            b = (byte)(((b & 0xF0) >> 4) | ((b & 0x0F) << 4));
            b = (byte)(((b & 0xCC) >> 2) | ((b & 0x33) << 2));
            reversed[i] = (byte)(((b & 0xAA) >> 1) | ((b & 0x55) << 1));
        }
        return reversed;
    }

    private static void Inflate(ReadOnlySpan<byte> data, Span<byte> into)
    {
        using var compressed = new MemoryStream(data.ToArray(), writable: false);
        using var zlib = new ZLibStream(compressed, CompressionMode.Decompress);
        if (zlib.ReadAtLeast(into, into.Length, throwOnEndOfStream: false) < into.Length)
            throw new InvalidDataException("A Deflate strip or tile of the TIFF ends before its pixels do.");
    }

    /// <summary>
    /// TIFF's LZW: codes most significant bit first, nine bits wide growing to twelve a code before the table needs it (the "early change"
    /// every TIFF writer uses), 256 clearing the table and 257 ending the data.
    /// </summary>
    private static void LzwDecode(ReadOnlySpan<byte> data, Span<byte> into)
    {
        const int Clear = 256, End = 257, Most = 4096;
        var prefix = new short[Most];
        var suffix = new byte[Most];
        var length = new short[Most];
        for (var i = 0; i < 256; i++) (suffix[i], length[i], prefix[i]) = ((byte)i, 1, -1);

        int next = 258, width = 9, old = -1, written = 0;
        long bit = 0, bits = (long)data.Length * 8;
        while (written < into.Length && bit + width <= bits)
        {
            var code = 0;
            for (var i = 0; i < width; i++, bit++) code = (code << 1) | ((data[(int)(bit >> 3)] >> (7 - (int)(bit & 7))) & 1);

            if (code == End) break;
            if (code == Clear)
            {
                (next, width, old) = (258, 9, -1);
                continue;
            }

            if (code < next && code != Clear && code != End)
            {
                var first = Emit(code, into, ref written, prefix, suffix, length);
                if (old >= 0 && next < Most) Add(old, first);
            }
            else if (code == next && old >= 0)
            {
                var first = Emit(old, into, ref written, prefix, suffix, length);
                if (written < into.Length) into[written++] = first;
                if (next < Most) Add(old, first);
            }
            else
            {
                throw new InvalidDataException("An LZW strip or tile of the TIFF holds a code its table does not.");
            }

            old = code;
            if (next == (1 << width) - 1 && width < 12) width++;
        }

        if (written < into.Length) throw new InvalidDataException("An LZW strip or tile of the TIFF ends before its pixels do.");

        void Add(int after, byte last)
        {
            prefix[next] = (short)after;
            suffix[next] = last;
            length[next] = (short)(length[after] + 1);
            next++;
        }
    }

    /// <summary>The string <paramref name="code"/> stands for written out, as much as fits; its first byte.</summary>
    private static byte Emit(int code, Span<byte> into, ref int written, short[] prefix, byte[] suffix, short[] length)
    {
        var end = written + length[code];
        var at = code;
        for (var place = end - 1; place >= written; place--)
        {
            if (place < into.Length) into[place] = suffix[at];
            if (place > written) at = prefix[at];
        }
        written = Math.Min(end, into.Length);
        return suffix[at];
    }

    /// <summary>The picture being decoded into: sixteen-bit RGBA or eight-bit BGRA, the alpha not multiplied in.</summary>
    private sealed class Canvas(int width, int height, bool deep)
    {
        public byte[] Pixels { get; } = (long)width * height * (deep ? 8 : 4) <= Array.MaxLength
            ? new byte[width * height * (deep ? 8 : 4)]
            : throw new InvalidDataException($"A {width}x{height} picture is too large to hold.");

        public void Put(int x, int y, int r, int g, int b, int a)
        {
            var at = (y * width) + x;
            if (deep)
            {
                var rgba = MemoryMarshal.Cast<byte, ushort>(Pixels.AsSpan(at * 8, 8));
                (rgba[0], rgba[1], rgba[2], rgba[3]) = ((ushort)r, (ushort)g, (ushort)b, (ushort)a);
            }
            else
            {
                at *= 4;
                (Pixels[at], Pixels[at + 1], Pixels[at + 2], Pixels[at + 3]) = (Narrow(b), Narrow(g), Narrow(r), Narrow(a));
            }
        }

        private static byte Narrow(int level) => (byte)(((level * 255) + 32767) / 65535);
    }

    /// <summary>What the directory says of how the picture's samples are laid out and what they mean.</summary>
    private sealed class Layout
    {
        public int Width, Height, Bits, Samples, Photometric, ColourSamples, AlphaKind, Compression, Predictor;
        public bool Float, Planar, Tiled, ReversedBits, TwoDimensional, BigEndian, Deep, IsGrey;
        public int ChunkWidth, ChunkHeight, Across, Down;
        public long[] Offsets = [];
        public long[]? Counts;
        public ushort[]? Colours;
        public int SubAcross = 1, SubDown = 1;
        public double[] Luma = [0.299, 0.587, 0.114];
        public double[] Reference = [0, 255, 128, 255, 128, 255];
        public byte[]? JpegTables;
        public JpegColourSpace? JpegSource;

        public static Layout Of(TiffDirectory directory)
        {
            var layout = new Layout
            {
                Width = (int)Math.Min(directory.Number(ImageWidth, 0), int.MaxValue),
                Height = (int)Math.Min(directory.Number(ImageLength, 0), int.MaxValue),
                Samples = (int)directory.Number(SamplesPerPixel, 1),
                Compression = (int)directory.Number(CompressionTag, Uncompressed),
                Predictor = (int)directory.Number(PredictorTag, 1),
                Planar = directory.Number(PlanarConfiguration, 1) == 2,
                ReversedBits = directory.Number(FillOrderTag, 1) == 2,
                BigEndian = directory.BigEndian,
                Tiled = directory.Has(TileWidth),
            };
            if (layout.Width <= 0 || layout.Height <= 0 || layout.Samples is < 1 or > 16)
                throw new InvalidDataException("The TIFF's directory does not say how large its picture is.");

            var bits = directory.Numbers(BitsPerSample) ?? [1];
            if (bits.Length == 0 || bits.Any(b => b != bits[0])) throw new InvalidDataException("The TIFF's samples are of different depths, which this does not read.");
            layout.Bits = (int)bits[0];
            var format = directory.Number(SampleFormatTag, 1);
            layout.Float = format == 3;
            if (!(layout.Float ? layout.Bits is 16 or 32 or 64 : format is 1 or 4 && layout.Bits is 1 or 2 or 4 or 8 or 16))
                throw new InvalidDataException($"The TIFF's samples ({layout.Bits}-bit, format {format}) are of a kind this does not read.");

            var fax = layout.Compression is ModifiedHuffman or FaxT4 or FaxT6;
            layout.Photometric = (int)directory.Number(PhotometricTag, fax ? WhiteIsZero : layout.Samples >= 3 ? Rgb : BlackIsZero);
            layout.ColourSamples = layout.Photometric switch
            {
                WhiteIsZero or BlackIsZero or Palette => 1,
                Rgb or YCbCr => 3,
                Separated when directory.Number(InkSet, 1) == 1 && directory.Number(NumberOfInks, 4) == 4 => 4,
                _ => throw new InvalidDataException($"The TIFF's colours (photometric {layout.Photometric}) are of a kind this does not read."),
            };
            if (layout.Samples < layout.ColourSamples) throw new InvalidDataException("The TIFF has fewer samples than its colours need.");
            if (layout.Samples > layout.ColourSamples)
            {
                var extra = directory.Numbers(ExtraSamplesTag);
                layout.AlphaKind = extra is [var kind, ..] && kind is 1 or 2 ? (int)kind : 0;
            }

            if (layout.Photometric == Palette)
            {
                if (layout.Float || layout.Bits > 8) throw new InvalidDataException("The TIFF's palette indices are of a kind this does not read.");
                var map = directory.Numbers(ColorMap);
                if (map is null || map.Length != 3 << layout.Bits) throw new InvalidDataException("The TIFF's palette is missing or malformed.");
                layout.Colours = map.Select(v => (ushort)v).ToArray();
            }
            if (layout.Photometric is Rgb or Separated && layout.Bits < 8 && !layout.Float)
                throw new InvalidDataException("The TIFF's colour samples are shallower than eight bits, which this does not read.");

            switch (layout.Compression)
            {
                case Uncompressed or PackBits or Lzw or Deflate or AdobeDeflate:
                    break;
                case ModifiedHuffman or FaxT4 or FaxT6:
                    if (layout.Bits != 1 || layout.Samples != 1 || layout.Photometric is not (WhiteIsZero or BlackIsZero))
                        throw new InvalidDataException("A fax-coded TIFF must be bilevel.");
                    var options = directory.Number(layout.Compression == FaxT6 ? T6Options : T4Options, 0);
                    if ((options & 2) != 0) throw new InvalidDataException("The TIFF's fax coding uses uncompressed mode, which this does not read.");
                    layout.TwoDimensional = layout.Compression == FaxT4 && (options & 1) != 0;
                    break;
                case Jpeg:
                    if (layout.Bits != 8 || layout.Planar) throw new InvalidDataException("The TIFF's JPEG strips are of a kind this does not read.");
                    layout.JpegTables = directory.Bytes(JpegTablesTag)?.ToArray();
                    layout.JpegSource = layout.Photometric switch
                    {
                        YCbCr => JpegColourSpace.YCbCr,
                        Rgb => JpegColourSpace.Rgb,
                        Separated => JpegColourSpace.Cmyk,
                        _ => JpegColourSpace.Grey,
                    };
                    break;
                default:
                    throw new InvalidDataException($"The TIFF's compression ({layout.Compression}) is one this does not read.");
            }
            if (layout.Predictor is not (1 or 2 or 3)
                || (layout.Predictor == 2 && (layout.Bits < 8 || layout.Float))
                || (layout.Predictor == 3 && !layout.Float))
                throw new InvalidDataException($"The TIFF's predictor ({layout.Predictor}) is one this does not read for its samples.");

            if (layout.Photometric == YCbCr && layout.Compression != Jpeg)
            {
                if (layout.Bits != 8 || layout.Float) throw new InvalidDataException("The TIFF's YCbCr samples are of a kind this does not read.");
                var sub = directory.Numbers(YCbCrSubSampling) ?? [2, 2];
                (layout.SubAcross, layout.SubDown) = sub is [var h, var v] && h is 1 or 2 or 4 && v is 1 or 2 or 4 ? ((int)h, (int)v)
                    : throw new InvalidDataException("The TIFF's YCbCr subsampling is malformed.");
                if (layout.Planar && (layout.SubAcross, layout.SubDown) != (1, 1))
                    throw new InvalidDataException("The TIFF's YCbCr is subsampled across planes, which TIFF does not allow.");
                if (directory.Reals(YCbCrCoefficients) is [var red, var green, var blue] && green > 0) layout.Luma = [red, green, blue];
                if (directory.Reals(ReferenceBlackWhite) is { Length: 6 } reference) layout.Reference = reference;
            }

            if (layout.Tiled)
            {
                layout.ChunkWidth = (int)Math.Min(directory.Number(TileWidth, 0), int.MaxValue);
                layout.ChunkHeight = (int)Math.Min(directory.Number(TileLength, 0), int.MaxValue);
                if (layout.ChunkWidth <= 0 || layout.ChunkHeight <= 0) throw new InvalidDataException("The TIFF's tiles have no size.");
                layout.Offsets = directory.Numbers(TileOffsets) ?? throw new InvalidDataException("The TIFF does not say where its tiles are.");
                layout.Counts = directory.Numbers(TileByteCounts);
            }
            else
            {
                layout.ChunkWidth = layout.Width;
                layout.ChunkHeight = (int)Math.Clamp(directory.Number(RowsPerStrip, layout.Height), 1, layout.Height);
                layout.Offsets = directory.Numbers(StripOffsets) ?? throw new InvalidDataException("The TIFF does not say where its strips are.");
                layout.Counts = directory.Numbers(StripByteCounts);
            }
            if (layout.Counts is null && layout.Compression != Uncompressed)
                throw new InvalidDataException("The TIFF does not say how long its strips or tiles are.");
            layout.Across = (int)(((long)layout.Width + layout.ChunkWidth - 1) / layout.ChunkWidth);
            layout.Down = (int)(((long)layout.Height + layout.ChunkHeight - 1) / layout.ChunkHeight);

            layout.Deep = (layout.Bits > 8 || layout.Float) && layout.Photometric != Palette;
            layout.IsGrey = layout.Photometric is WhiteIsZero or BlackIsZero && layout.AlphaKind == 0;
            return layout;
        }

        private int ChunkSamples => Planar ? 1 : Samples;

        private bool Subsampled => (SubAcross, SubDown) != (1, 1);

        /// <summary>The bytes one row of a strip or tile takes, as its samples are packed.</summary>
        private long RowBytes => ((long)ChunkWidth * ChunkSamples * Bits + 7) / 8;

        /// <summary>The bytes a strip or tile of <paramref name="rows"/> rows decompresses to.</summary>
        public int ChunkBytes(int rows)
        {
            var bytes = Subsampled && Photometric == YCbCr && Compression != Jpeg
                ? ((long)(ChunkWidth + SubAcross - 1) / SubAcross) * ((rows + SubDown - 1) / SubDown) * ((SubAcross * SubDown) + 2)
                : RowBytes * rows;
            return bytes <= Array.MaxLength ? (int)bytes : throw new InvalidDataException("A strip or tile of the TIFF is too large to hold.");
        }

        /// <summary>
        /// Samples deeper than a byte put in this machine's byte order, and the predictor undone — the floating-point one leaves them in
        /// this machine's order itself.
        /// </summary>
        public void Native(byte[] bytes, int rows)
        {
            var rowBytes = (int)RowBytes;
            if (Predictor == 3)
            {
                var size = Bits / 8;
                var values = ChunkWidth * ChunkSamples;
                var row = new byte[rowBytes];
                for (var y = 0; y < rows; y++)
                {
                    var at = bytes.AsSpan(y * rowBytes, rowBytes);
                    for (var i = ChunkSamples; i < values * size; i++) at[i] += at[i - ChunkSamples];
                    at.CopyTo(row);
                    // Each value's bytes were stored a plane apiece, most significant first.
                    for (var v = 0; v < values; v++)
                        for (var b = 0; b < size; b++)
                            at[(v * size) + b] = row[((size - b - 1) * values) + v];
                }
                return;
            }

            if (Bits >= 16 && BigEndian)
            {
                var all = bytes.AsSpan();
                switch (Bits)
                {
                    case 16:
                        Span<ushort> words = MemoryMarshal.Cast<byte, ushort>(all);
                        BinaryPrimitives.ReverseEndianness(words, words);
                        break;
                    case 32:
                        Span<uint> doubleWords = MemoryMarshal.Cast<byte, uint>(all);
                        BinaryPrimitives.ReverseEndianness(doubleWords, doubleWords);
                        break;
                    default:
                        Span<ulong> quadWords = MemoryMarshal.Cast<byte, ulong>(all);
                        BinaryPrimitives.ReverseEndianness(quadWords, quadWords);
                        break;
                }
            }

            if (Predictor != 2) return;
            var stride = ChunkSamples;
            for (var y = 0; y < rows; y++)
            {
                var at = bytes.AsSpan(y * rowBytes, rowBytes);
                if (Bits == 8)
                {
                    for (var i = stride; i < at.Length; i++) at[i] += at[i - stride];
                }
                else
                {
                    var words = MemoryMarshal.Cast<byte, ushort>(at);
                    for (var i = stride; i < words.Length; i++) words[i] += words[i - stride];
                }
            }
        }

        /// <summary>A strip's or tile's samples — one buffer, or one a plane — laid into the picture.</summary>
        public void Place(byte[][] decoded, int rows, int left, int top, Canvas canvas)
        {
            if (Compression == Jpeg)
            {
                PlaceJpegged(decoded[0], rows, left, top, canvas);
                return;
            }
            if (Photometric == YCbCr)
            {
                PlaceYCbCr(decoded, rows, left, top, canvas);
                return;
            }

            var rowBytes = (int)RowBytes;
            var widen = Float ? 0 : 65535 / ((1 << Bits) - 1);
            Span<int> levels = stackalloc int[Samples];
            var across = Math.Min(ChunkWidth, Width - left);
            var down = Math.Min(rows, Height - top);
            for (var y = 0; y < down; y++)
            for (var x = 0; x < across; x++)
            {
                for (var s = 0; s < Samples; s++)
                {
                    var (buffer, index) = Planar ? (decoded[s], x) : (decoded[0], (x * Samples) + s);
                    levels[s] = Level(buffer, y * rowBytes, index, widen, s == 0 && Photometric == Palette);
                }
                Put(levels, left + x, top + y, canvas);
            }
        }

        /// <summary>One sample as a sixteen-bit level — a palette index as it is — from the row beginning at <paramref name="row"/>.</summary>
        private int Level(byte[] buffer, int row, int index, int widen, bool raw)
        {
            if (Float)
            {
                var value = Bits switch
                {
                    16 => (double)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(buffer, row + (index * 2))),
                    32 => BitConverter.ToSingle(buffer, row + (index * 4)),
                    _ => BitConverter.ToDouble(buffer, row + (index * 8)),
                };
                return double.IsNaN(value) ? 0 : (int)Math.Round(Math.Clamp(value, 0, 1) * 65535);
            }

            var sample = Bits switch
            {
                8 => buffer[row + index],
                16 => BitConverter.ToUInt16(buffer, row + (index * 2)),
                _ => (buffer[row + (index * Bits / 8)] >> (8 - Bits - (index * Bits % 8))) & ((1 << Bits) - 1),
            };
            return raw ? sample : sample * widen;
        }

        /// <summary>A pixel's samples, as levels, put into the picture as the photometric says they mean.</summary>
        private void Put(ReadOnlySpan<int> levels, int x, int y, Canvas canvas)
        {
            int r, g, b;
            switch (Photometric)
            {
                case WhiteIsZero:
                    r = g = b = 65535 - levels[0];
                    break;
                case BlackIsZero:
                    r = g = b = levels[0];
                    break;
                case Palette:
                    var entries = 1 << Bits;
                    var index = Math.Min(levels[0], entries - 1);
                    (r, g, b) = (Colours![index], Colours[entries + index], Colours[(2 * entries) + index]);
                    break;
                case Separated:
                    long white = 65535 - levels[3];
                    (r, g, b) = ((int)((65535 - levels[0]) * white / 65535), (int)((65535 - levels[1]) * white / 65535), (int)((65535 - levels[2]) * white / 65535));
                    break;
                default:
                    (r, g, b) = (levels[0], levels[1], levels[2]);
                    break;
            }

            var a = 65535;
            if (AlphaKind != 0)
            {
                a = levels[ColourSamples];
                if (AlphaKind == 1)
                    (r, g, b) = a == 0 ? (0, 0, 0) : (Unmultiplied(r, a), Unmultiplied(g, a), Unmultiplied(b, a));
            }
            canvas.Put(x, y, r, g, b, a);
        }

        /// <summary>A level whose alpha <paramref name="a"/> was multiplied in, with it divided out again.</summary>
        private static int Unmultiplied(int level, int a) => (int)Math.Min(65535, ((long)level * 65535 + (a / 2)) / a);

        private void PlaceJpegged(byte[] samples, int rows, int left, int top, Canvas canvas)
        {
            Span<int> levels = stackalloc int[Samples];
            var across = Math.Min(ChunkWidth, Width - left);
            var down = Math.Min(rows, Height - top);
            for (var y = 0; y < down; y++)
            for (var x = 0; x < across; x++)
            {
                var at = ((y * ChunkWidth) + x) * Samples;
                for (var s = 0; s < Samples; s++) levels[s] = samples[at + s] * 257;
                if (Photometric == YCbCr)
                {
                    // The JPEG decoder has turned YCbCr into RGB already.
                    canvas.Put(left + x, top + y, levels[0], levels[1], levels[2], AlphaKind != 0 ? levels[3] : 65535);
                    continue;
                }
                Put(levels, left + x, top + y, canvas);
            }
        }

        /// <summary>YCbCr turned to RGB as TIFF says (6.0, section 21): where it is subsampled, blocks of luma, then the two chroma samples they share.</summary>
        private void PlaceYCbCr(byte[][] decoded, int rows, int left, int top, Canvas canvas)
        {
            var (h, v) = (SubAcross, SubDown);
            var blocksAcross = (ChunkWidth + h - 1) / h;
            var blocksDown = (rows + v - 1) / v;
            var unit = (h * v) + 2;
            var rowBytes = (int)RowBytes;
            for (var by = 0; by < blocksDown; by++)
            for (var bx = 0; bx < blocksAcross; bx++)
            {
                var block = ((by * blocksAcross) + bx) * unit;
                for (var dy = 0; dy < v; dy++)
                for (var dx = 0; dx < h; dx++)
                {
                    var (x, y) = ((bx * h) + dx, (by * v) + dy);
                    if (x >= ChunkWidth || y >= rows || left + x >= Width || top + y >= Height) continue;
                    var (luma, cb, cr) = !Subsampled
                        ? Planar
                            ? (decoded[0][(y * rowBytes) + x], decoded[1][(y * rowBytes) + x], decoded[2][(y * rowBytes) + x])
                            : (decoded[0][(y * rowBytes) + (x * Samples)], decoded[0][(y * rowBytes) + (x * Samples) + 1], decoded[0][(y * rowBytes) + (x * Samples) + 2])
                        : (decoded[0][block + (dy * h) + dx], decoded[0][block + (h * v)], decoded[0][block + (h * v) + 1]);
                    var (r, g, b) = ToRgb(luma, cb, cr);
                    canvas.Put(left + x, top + y, r * 257, g * 257, b * 257, 65535);
                }
            }
        }

        private (int R, int G, int B) ToRgb(int luma, int cb, int cr)
        {
            var y = (luma - Reference[0]) * 255 / Math.Max(1, Reference[1] - Reference[0]);
            var blue = (cb - Reference[2]) * 127 / Math.Max(1, Reference[3] - Reference[2]);
            var red = (cr - Reference[4]) * 127 / Math.Max(1, Reference[5] - Reference[4]);
            var r = y + (red * (2 - (2 * Luma[0])));
            var b = y + (blue * (2 - (2 * Luma[2])));
            var g = (y - (Luma[2] * b) - (Luma[0] * r)) / Luma[1];
            return (Byte(r), Byte(g), Byte(b));
        }

        private static int Byte(double value) => (int)Math.Clamp(Math.Round(value), 0, 255);
    }
}
