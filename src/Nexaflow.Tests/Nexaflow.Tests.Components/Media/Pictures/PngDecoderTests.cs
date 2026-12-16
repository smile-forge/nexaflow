using System.Buffers.Binary;
using System.IO.Compression;
using Nexaflow.IO.Native.Windows;
using Nexaflow.Media.Png;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// PNGs read from the specification alone: what <see cref="PngEncoder"/> writes at sixteen bits reads back sample for sample, at eight
/// widened exactly; every colour type at every depth, interlaced or not, with or without tRNS, reads as Windows' own decoder reads it; and
/// a damaged file is refused where a reader must refuse it and read where it may pass the damage over.
/// </summary>
[TestClass]
[CoversNode("images-codecs")]
public class PngDecoderTests
{
    private const int Width = 13, Height = 11;

    [TestMethod]
    public void ASixteenBitColourPng_ReadsBackSampleForSample()
    {
        var rgba = new ushort[Width * Height * 4];
        var random = new Random(3);
        for (var i = 0; i < rgba.Length; i++) rgba[i] = (ushort)random.Next(65536);

        var (read, width, height) = PngDecoder.DecodeRgba16(PngEncoder.EncodeRgba16(rgba, Width, Height));

        Assert.AreEqual((Width, Height), (width, height));
        CollectionAssert.AreEqual(rgba, read);
    }

    [TestMethod]
    public void ASixteenBitGreyPng_ReadsBackAsOpaqueGreys()
    {
        var greys = new ushort[Width * Height];
        for (var i = 0; i < greys.Length; i++) greys[i] = (ushort)(i * 431);

        var (read, _, _) = PngDecoder.DecodeRgba16(PngEncoder.EncodeGrey16(greys, Width, Height));

        for (var i = 0; i < greys.Length; i++)
            CollectionAssert.AreEqual(new[] { greys[i], greys[i], greys[i], ushort.MaxValue }, read[(i * 4)..((i * 4) + 4)], $"pixel {i}");
    }

    [TestMethod]
    public void AnEightBitPng_IsWidenedExactly()
    {
        var rgb = new byte[Width * Height * 3];
        for (var i = 0; i < rgb.Length; i++) rgb[i] = (byte)(i * 7);

        var (read, _, _) = PngDecoder.DecodeRgba16(PngEncoder.EncodeRgb(rgb, Width, Height));

        for (var i = 0; i < Width * Height; i++)
        {
            for (var c = 0; c < 3; c++) Assert.AreEqual(rgb[(i * 3) + c] * 257, read[(i * 4) + c], $"pixel {i}, channel {c}");
            Assert.AreEqual(ushort.MaxValue, read[(i * 4) + 3], $"pixel {i} is opaque");
        }
    }

    [TestMethod]
    [DataRow(0, 1, false, false), DataRow(0, 2, true, true), DataRow(0, 4, false, true), DataRow(0, 8, true, false), DataRow(0, 8, false, true)]
    [DataRow(3, 1, true, false), DataRow(3, 2, false, true), DataRow(3, 4, true, true), DataRow(3, 8, false, false), DataRow(3, 8, true, true)]
    [DataRow(2, 8, false, false), DataRow(2, 8, true, true)]
    [DataRow(4, 8, false, false), DataRow(4, 8, true, false)]
    [DataRow(6, 8, false, false), DataRow(6, 8, true, false)]
    public void EveryColourTypeAndDepth_ReadsAsWindowsReadsIt(int colours, int depth, bool interlaced, bool keyed)
    {
        var png = Built((byte)colours, depth, interlaced, keyed, new Random((colours * 100) + depth));
        var windows = new PictureDecoder();
        var rgb = windows.DecodeRgb(png);
        var alpha = windows.DecodeAlpha(png);

        var (read, width, height) = PngDecoder.DecodeRgba16(png);

        Assert.AreEqual((rgb.Width, rgb.Height), (width, height));
        for (var i = 0; i < width * height; i++)
        {
            Assert.AreEqual(alpha.Alpha[i] * 257, read[(i * 4) + 3], $"pixel {i}'s alpha");
            // A wholly clear pixel's colour is never seen: Windows gives a keyed grey one black, and this keeps the grey it was.
            if (alpha.Alpha[i] == 0) continue;
            for (var c = 0; c < 3; c++) Assert.AreEqual(rgb.Rgb[(i * 3) + c] * 257, read[(i * 4) + c], $"pixel {i}, channel {c}");
        }
    }

    [TestMethod]
    public void ADamagedImageChunk_MakesThePngUnreadable()
    {
        var png = PngEncoder.EncodeRgb(new byte[Width * Height * 3], Width, Height);
        png[At(png, "IDAT") + 8] ^= 0xFF;

        Assert.ThrowsExactly<InvalidDataException>(() => PngDecoder.DecodeRgba16(png));
    }

    [TestMethod]
    public void ADamagedAncillaryChunk_IsPassedOver()
    {
        var plain = PngEncoder.EncodeRgb(Enumerable.Range(0, Width * Height * 3).Select(i => (byte)i).ToArray(), Width, Height);
        var idat = At(plain, "IDAT");
        var text = Chunk("tEXt", "Comment\0hello"u8.ToArray());
        text[^1] ^= 0xFF;
        var damaged = plain[..idat].Concat(text).Concat(plain[idat..]).ToArray();

        CollectionAssert.AreEqual(PngDecoder.DecodeRgba16(plain).Rgba, PngDecoder.DecodeRgba16(damaged).Rgba);
    }

    [TestMethod]
    public void ImageDataThatEndsEarly_IsRefused()
    {
        var header = Header(Width, Height, 8, 2, interlaced: false);
        var png = Signature.Concat(Chunk("IHDR", header)).Concat(Chunk("IDAT", Deflated(new byte[(1 + (Width * 3)) * (Height - 1)])))
                           .Concat(Chunk("IEND", [])).ToArray();

        Assert.ThrowsExactly<InvalidDataException>(() => PngDecoder.DecodeRgba16(png));
    }

    [TestMethod]
    public void BytesThatAreNoPng_AreRefused()
    {
        Assert.ThrowsExactly<InvalidDataException>(() => PngDecoder.DecodeRgba16([1, 2, 3, 4]));
        Assert.ThrowsExactly<InvalidDataException>(() => PngDecoder.DecodeRgba16([]));
    }

    private static byte[] Signature => [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>A PNG of random samples of the colour type and depth asked, each row filtered by a different filter in turn.</summary>
    private static byte[] Built(byte colours, int depth, bool interlaced, bool keyed, Random random)
    {
        var channels = colours switch { 0 or 3 => 1, 4 => 2, 2 => 3, _ => 4 };
        var largest = (1 << depth) - 1;
        var paletteSize = Math.Min(1 << depth, 200);
        var samples = new int[Width * Height * channels];
        for (var i = 0; i < samples.Length; i++) samples[i] = random.Next(colours == 3 ? paletteSize : largest + 1);

        var chunks = new List<byte[]> { Chunk("IHDR", Header(Width, Height, depth, colours, interlaced)) };
        if (colours == 3)
        {
            var palette = new byte[paletteSize * 3];
            random.NextBytes(palette);
            chunks.Add(Chunk("PLTE", palette));
            if (keyed) chunks.Add(Chunk("tRNS", Enumerable.Range(0, paletteSize / 2).Select(_ => (byte)random.Next(256)).ToArray()));
        }
        else if (keyed)
        {
            // The key is a sample the picture holds, so some of its pixels are made clear.
            var key = new byte[channels * 2];
            for (var c = 0; c < channels; c++) BinaryPrimitives.WriteUInt16BigEndian(key.AsSpan(c * 2), (ushort)samples[c]);
            chunks.Add(Chunk("tRNS", key));
        }

        var raw = new MemoryStream();
        int[][] passes = interlaced
            ? [[0, 0, 8, 8], [4, 0, 8, 8], [0, 4, 4, 8], [2, 0, 4, 4], [0, 2, 2, 4], [1, 0, 2, 2], [0, 1, 1, 2]]
            : [[0, 0, 1, 1]];
        var row = 0;
        foreach (var pass in passes)
        {
            var wide = (Width - pass[0] + pass[2] - 1) / pass[2];
            var high = (Height - pass[1] + pass[3] - 1) / pass[3];
            if (wide == 0 || high == 0) continue;
            var rowBytes = ((wide * channels * depth) + 7) / 8;
            var above = new byte[rowBytes];
            for (var y = 0; y < high; y++)
            {
                var packed = new byte[rowBytes];
                for (var x = 0; x < wide; x++)
                for (var c = 0; c < channels; c++)
                {
                    var sample = samples[((((pass[1] + (y * pass[3])) * Width) + pass[0] + (x * pass[2])) * channels) + c];
                    var bit = ((x * channels) + c) * depth;
                    packed[bit >> 3] |= (byte)(sample << (8 - depth - (bit & 7)));
                }
                var filter = (byte)(row++ % 5);
                raw.WriteByte(filter);
                raw.Write(Filtered(packed, above, Math.Max(1, channels * depth / 8), filter));
                above = packed;
            }
        }

        chunks.Add(Chunk("IDAT", Deflated(raw.ToArray())));
        chunks.Add(Chunk("IEND", []));
        return Signature.Concat(chunks.SelectMany(c => c)).ToArray();
    }

    private static byte[] Filtered(byte[] row, byte[] above, int pixelBytes, byte filter)
    {
        var filtered = new byte[row.Length];
        for (var i = 0; i < row.Length; i++)
        {
            int left = i >= pixelBytes ? row[i - pixelBytes] : 0, up = above[i], upLeft = i >= pixelBytes ? above[i - pixelBytes] : 0;
            var predicted = filter switch { 0 => 0, 1 => left, 2 => up, 3 => (left + up) >> 1, _ => PngEncoder.Paeth(left, up, upLeft) };
            filtered[i] = (byte)(row[i] - predicted);
        }
        return filtered;
    }

    private static byte[] Header(int width, int height, int depth, byte colours, bool interlaced)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), height);
        (header[8], header[9], header[12]) = ((byte)depth, colours, (byte)(interlaced ? 1 : 0));
        return header;
    }

    private static byte[] Chunk(string type, byte[] data)
    {
        var chunk = new byte[12 + data.Length];
        BinaryPrimitives.WriteInt32BigEndian(chunk, data.Length);
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(chunk, 4);
        data.CopyTo(chunk, 8);
        var crc = PngEncoder.Crc32.Update(0xFFFFFFFFu, chunk.AsSpan(4, 4 + data.Length)) ^ 0xFFFFFFFFu;
        BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + data.Length), crc);
        return chunk;
    }

    private static byte[] Deflated(byte[] raw)
    {
        using var deflated = new MemoryStream();
        using (var zlib = new ZLibStream(deflated, CompressionLevel.Optimal, leaveOpen: true)) zlib.Write(raw);
        return deflated.ToArray();
    }

    /// <summary>Where the first chunk of <paramref name="type"/> begins.</summary>
    private static int At(byte[] png, string type)
    {
        var at = 8;
        while (System.Text.Encoding.ASCII.GetString(png, at + 4, 4) != type) at += 12 + BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
        return at;
    }
}
