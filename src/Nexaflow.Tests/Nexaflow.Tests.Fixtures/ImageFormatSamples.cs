using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// The picture formats beyond the album's BMP, PNG, GIF and JPEG, one valid file of each, kept in a folder of their own so the
/// album in <c>image/</c> stays the size its tests count on: an icon holding a PNG (as Windows writes one), a baseline RGB TIFF
/// under both its extensions, a lossless WebP, and the layered formats the image editor opens — OpenRaster, and Photoshop's PSD
/// and its large-document PSB, each a single RGB layer stored raw.
/// </summary>
internal sealed class ImageFormatSamples : ISampleSet
{
    private const int Width = 48;
    private const int Height = 32;

    public string SubDirectory => "image-formats";

    public IReadOnlyList<SampleFile> Files { get; } =
    [
        SampleFile.Raw("icon.ico", Ico()),
        SampleFile.Raw("gradient.tif", Tiff()),
        SampleFile.Raw("gradient.tiff", Tiff()),
        // A 1×1 lossless WebP (VP8L): the smallest picture a decoder must read whole — header, transform-free prefix codes, one pixel.
        SampleFile.Raw("pixel.webp", Convert.FromBase64String("UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEAcQERGIiP4HAA==")),
        SampleFile.Raw("layered.ora", OpenRaster()),
        SampleFile.Raw("layered.psd", Photoshop(large: false)),
        SampleFile.Raw("layered.psb", Photoshop(large: true)),
    ];

    /// <summary>The picture every format here carries: red across, green down, a steady blue.</summary>
    private static (byte R, byte G, byte B) Pixel(int x, int y) =>
        ((byte)(x * 255 / (Width - 1)), (byte)(y * 255 / (Height - 1)), 160);

    private static byte[] Png()
    {
        var rows = new byte[(1 + (Width * 3)) * Height];
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var (r, g, b) = Pixel(x, y);
                var at = (y * (1 + (Width * 3))) + 1 + (x * 3);
                rows[at] = r;
                rows[at + 1] = g;
                rows[at + 2] = b;
            }

        using var png = new MemoryStream();
        png.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), Height);
        header[8] = 8;   // bit depth
        header[9] = 2;   // truecolour
        Chunk(png, "IHDR", header);
        using (var compressed = new MemoryStream())
        {
            using (var z = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true)) z.Write(rows);
            Chunk(png, "IDAT", compressed.ToArray());
        }
        Chunk(png, "IEND", []);
        return png.ToArray();

        static void Chunk(Stream s, string type, byte[] data)
        {
            var typed = new byte[4 + data.Length];
            Encoding.ASCII.GetBytes(type, typed);
            data.CopyTo(typed, 4);
            Span<byte> word = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(word, data.Length);
            s.Write(word);
            s.Write(typed);
            BinaryPrimitives.WriteUInt32BigEndian(word, Crc32(typed));
            s.Write(word);
        }
    }

    /// <summary>The CRC-32 a PNG chunk ends with, over its type and data (ISO 3309, reflected).</summary>
    private static uint Crc32(byte[] bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++) crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc ^ 0xFFFFFFFFu;
    }

    /// <summary>
    /// An icon of one 48×32 image in the classic layout every reader of icons takes: a 32-bit BGRA bitmap stored bottom-up under a
    /// BITMAPINFOHEADER whose height counts the image and its mask, then the 1-bit AND mask (all clear — the alpha decides).
    /// </summary>
    private static byte[] Ico()
    {
        const int header = 40;
        var pixels = Width * Height * 4;
        var maskRow = ((Width + 31) / 32) * 4;
        var image = header + pixels + (maskRow * Height);
        var ico = new byte[6 + 16 + image];

        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(2), 1);   // an icon
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(4), 1);   // one image
        ico[6] = Width;
        ico[7] = Height;
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(10), 1);  // planes
        BinaryPrimitives.WriteUInt16LittleEndian(ico.AsSpan(12), 32); // bits per pixel
        BinaryPrimitives.WriteInt32LittleEndian(ico.AsSpan(14), image);
        BinaryPrimitives.WriteInt32LittleEndian(ico.AsSpan(18), 22);

        var dib = ico.AsSpan(22);
        BinaryPrimitives.WriteInt32LittleEndian(dib, header);
        BinaryPrimitives.WriteInt32LittleEndian(dib[4..], Width);
        BinaryPrimitives.WriteInt32LittleEndian(dib[8..], Height * 2);  // the image, then its mask
        BinaryPrimitives.WriteUInt16LittleEndian(dib[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(dib[14..], 32);
        BinaryPrimitives.WriteInt32LittleEndian(dib[20..], pixels + (maskRow * Height));

        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var (r, g, b) = Pixel(x, y);
                var at = header + ((((Height - 1 - y) * Width) + x) * 4);   // bottom-up
                dib[at] = b;
                dib[at + 1] = g;
                dib[at + 2] = r;
                dib[at + 3] = 255;
            }
        return ico;
    }

    /// <summary>A little-endian baseline TIFF: one strip of uncompressed 8-bit RGB, and the ten tags a baseline reader needs.</summary>
    private static byte[] Tiff()
    {
        var pixels = Width * Height * 3;
        const int ifd = 8;
        const int tags = 10;
        var bits = ifd + 2 + (tags * 12) + 4;   // BitsPerSample's three values, past the directory
        var strip = bits + 6;
        var tiff = new byte[strip + pixels];
        tiff[0] = (byte)'I';
        tiff[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(tiff.AsSpan(4), ifd);
        BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(ifd), tags);

        var at = ifd + 2;
        Tag(256, 3, 1, Width);              // ImageWidth
        Tag(257, 3, 1, Height);             // ImageLength
        Tag(258, 3, 3, bits);               // BitsPerSample → 8,8,8
        Tag(259, 3, 1, 1);                  // Compression: none
        Tag(262, 3, 1, 2);                  // Photometric: RGB
        Tag(273, 4, 1, strip);              // StripOffsets
        Tag(277, 3, 1, 3);                  // SamplesPerPixel
        Tag(278, 3, 1, Height);             // RowsPerStrip
        Tag(279, 4, 1, pixels);             // StripByteCounts
        Tag(284, 3, 1, 1);                  // PlanarConfiguration: chunky
        // The next directory's offset (none) stays zero.

        for (var i = 0; i < 3; i++) BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(bits + (i * 2)), 8);
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var (r, g, b) = Pixel(x, y);
                var p = strip + (((y * Width) + x) * 3);
                tiff[p] = r;
                tiff[p + 1] = g;
                tiff[p + 2] = b;
            }
        return tiff;

        void Tag(ushort id, ushort type, int count, int value)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at), id);
            BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at + 2), type);
            BinaryPrimitives.WriteInt32LittleEndian(tiff.AsSpan(at + 4), count);
            if (type == 3 && count == 1) BinaryPrimitives.WriteUInt16LittleEndian(tiff.AsSpan(at + 8), (ushort)value);
            else BinaryPrimitives.WriteInt32LittleEndian(tiff.AsSpan(at + 8), value);
            at += 12;
        }
    }

    /// <summary>
    /// OpenRaster: a zip whose first entry is its media type, stored, then the layer stack, the one layer as PNG, the flattened
    /// picture and its thumbnail.
    /// </summary>
    private static byte[] OpenRaster()
    {
        var png = Png();
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add("mimetype", Encoding.ASCII.GetBytes("image/openraster"), CompressionLevel.NoCompression);
            Add("stack.xml", Encoding.UTF8.GetBytes(
                $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<image version=\"0.0.5\" w=\"{Width}\" h=\"{Height}\">\n" +
                "  <stack>\n    <layer name=\"Background\" src=\"data/background.png\" x=\"0\" y=\"0\" opacity=\"1.0\" visibility=\"visible\"/>\n  </stack>\n</image>\n"),
                CompressionLevel.Optimal);
            Add("data/background.png", png, CompressionLevel.Optimal);
            Add("mergedimage.png", png, CompressionLevel.Optimal);
            Add("Thumbnails/thumbnail.png", png, CompressionLevel.Optimal);

            void Add(string name, byte[] content, CompressionLevel level)
            {
                var entry = zip.CreateEntry(name, level);
                entry.LastWriteTime = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);
                using var s = entry.Open();
                s.Write(content);
            }
        }
        return ms.ToArray();
    }

    /// <summary>
    /// A Photoshop document of one RGB picture: the header, empty colour-mode, resource and layer sections, and the merged image
    /// stored raw, a plane per channel. The large-document form (PSB) differs in its version and its layer section's 8-byte length.
    /// </summary>
    private static byte[] Photoshop(bool large)
    {
        using var ms = new MemoryStream();
        var word = new byte[8];

        ms.Write("8BPS"u8);
        U16(large ? (ushort)2 : (ushort)1);
        ms.Write(new byte[6]);   // reserved
        U16(3);                  // channels
        U32(Height);
        U32(Width);
        U16(8);                  // bits per channel
        U16(3);                  // RGB
        U32(0);                  // colour mode data
        U32(0);                  // image resources
        if (large)
        {
            BinaryPrimitives.WriteUInt64BigEndian(word, 0);
            ms.Write(word);      // layer and mask information
        }
        else U32(0);
        U16(0);                  // image data: raw

        for (var channel = 0; channel < 3; channel++)
            for (var y = 0; y < Height; y++)
                for (var x = 0; x < Width; x++)
                {
                    var (r, g, b) = Pixel(x, y);
                    ms.WriteByte(channel switch { 0 => r, 1 => g, _ => b });
                }
        return ms.ToArray();

        void U16(ushort v)
        {
            BinaryPrimitives.WriteUInt16BigEndian(word, v);
            ms.Write(word[..2]);
        }

        void U32(int v)
        {
            BinaryPrimitives.WriteInt32BigEndian(word, v);
            ms.Write(word[..4]);
        }
    }
}
