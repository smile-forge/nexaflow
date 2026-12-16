using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Nexaflow.IO.Native.Windows;
using Nexaflow.Media.Tiff;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// TIFFs read with no imaging library, each written here as the specification lays it out (<see cref="TiffBuilder"/>): every kind of
/// picture, compression, byte order, strip and tile layout and predictor reads as Windows' own decoder reads it; fax-coded pictures, floating
/// point and BigTIFF as they were written; a JPEG strip, with its tables shared or its own, as Windows reads it; the orientation, profile and
/// greyness the directory states; and a damaged or unknown file is refused.
/// </summary>
[TestClass]
[CoversNode("images-codecs")]
public class TiffDecoderTests
{
    private const int Width = 37, Height = 23;

    [TestMethod]
    [DataRow("grey8", 1, false, false, false, 1), DataRow("grey8", 32773, false, false, false, 1), DataRow("grey8", 5, true, false, false, 2)]
    [DataRow("grey8", 8, false, true, false, 2), DataRow("grey16", 5, false, false, false, 2), DataRow("grey16", 1, true, false, false, 1)]
    [DataRow("grey4", 32773, false, false, false, 1), DataRow("grey2", 5, false, true, false, 1), DataRow("white1", 1, false, false, false, 1)]
    [DataRow("rgb8", 1, false, false, false, 1), DataRow("rgb8", 5, false, false, false, 2), DataRow("rgb8", 8, true, true, false, 2)]
    [DataRow("rgb8", 5, false, false, true, 2), DataRow("rgb8", 8, false, true, true, 1), DataRow("rgb16", 8, false, false, false, 2)]
    [DataRow("rgb16", 1, true, true, true, 1), DataRow("rgba8", 5, false, false, false, 2), DataRow("rgba8", 1, true, false, true, 1)]
    [DataRow("premultiplied8", 8, false, false, false, 1), DataRow("palette8", 5, false, false, false, 1), DataRow("palette4", 1, true, true, false, 1)]
    [DataRow("palette1", 32773, false, false, false, 1)]
    public void APicture_ReadsAsWindowsReadsIt(string kind, int compression, bool bigEndian, bool tiled, bool planar, int predictor)
    {
        var tiff = Built(kind, compression, new TiffBuilder { BigEndian = bigEndian }, tiled, planar, predictor);

        AgreesWithWindows(tiff, TiffDecoder.Decode(tiff), tolerance: kind.Contains("16") ? 1 : 0);
    }

    [TestMethod]
    public void CmykInks_AreReadAsTheLightTheyLeave()
    {
        var random = new Random(11);
        var inks = new byte[Width * Height * 4];
        random.NextBytes(inks);
        var builder = Described(new TiffBuilder(), 8, 4, photometric: 5).Short(332, 1);

        var picture = TiffDecoder.Decode(builder.Build([inks]));

        for (var p = 0; p < Width * Height; p++)
        {
            var white = 255 - inks[(p * 4) + 3];
            for (var c = 0; c < 3; c++)
            {
                var expected = (255 - inks[(p * 4) + c]) * white / 255;
                Assert.AreEqual(expected, picture.Pixels[(p * 4) + 2 - c], 1, $"pixel {p}, channel {c}");
            }
        }
    }

    /// <summary>Windows reads no uncompressed subsampled YCbCr, so the colours are checked against TIFF's own conversion (6.0, section 21).</summary>
    [TestMethod]
    public void SubsampledYCbCr_ReadsAsTiffConvertsIt()
    {
        var random = new Random(13);
        var (across, down) = ((Width + 1) / 2, (Height + 1) / 2);
        var units = new byte[across * down * 6];
        random.NextBytes(units);
        var builder = Described(new TiffBuilder(), 8, 3, photometric: 6).Short(530, 2, 2).Short(278, Height);

        var picture = TiffDecoder.Decode(builder.Build([units]));

        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var unit = (((y / 2) * across) + (x / 2)) * 6;
            double luma = units[unit + ((y % 2) * 2) + (x % 2)], cb = units[unit + 4] - 128, cr = units[unit + 5] - 128;
            var red = luma + (1.402 * cr);
            var blue = luma + (1.772 * cb);
            var green = (luma - (0.114 * blue) - (0.299 * red)) / 0.587;
            var at = ((y * Width) + x) * 4;
            Assert.AreEqual(Math.Clamp(Math.Round(red), 0, 255), picture.Pixels[at + 2], 1, $"({x}, {y}) red");
            Assert.AreEqual(Math.Clamp(Math.Round(green), 0, 255), picture.Pixels[at + 1], 1, $"({x}, {y}) green");
            Assert.AreEqual(Math.Clamp(Math.Round(blue), 0, 255), picture.Pixels[at], 1, $"({x}, {y}) blue");
        }
    }

    [TestMethod]
    [DataRow(2, false, false, false), DataRow(3, false, false, false), DataRow(3, true, false, false), DataRow(4, false, false, false)]
    [DataRow(4, false, true, false), DataRow(4, false, false, true)]
    public void AFaxCodedPicture_ReadsAsItWasDrawn(int compression, bool twoDimensional, bool reversedBits, bool blackIsZero)
    {
        var black = Drawing(77, 41);
        var coded = TiffBuilder.Fax(black, 77, compression, twoDimensional);
        if (reversedBits) coded = coded.Select(Reverse).ToArray();
        var builder = new TiffBuilder().Long(256, 77).Long(257, 41).Short(258, 1).Short(259, compression).Short(262, blackIsZero ? 1 : 0)
                                       .Short(277, 1).Long(278, 41);
        if (twoDimensional) builder.Long(292, 1);
        if (reversedBits) builder.Short(266, 2);

        var picture = TiffDecoder.Decode(builder.Build([coded]));

        Assert.IsTrue(picture.IsGrey);
        for (var p = 0; p < black.Length; p++)
            Assert.AreEqual(black[p] ? 0 : 255, picture.Pixels[p * 4], $"pixel {p % 77}, {p / 77}");
    }

    [TestMethod]
    public void AFaxCodedPicture_ReadsAsWindowsReadsIt()
    {
        var tiff = new TiffBuilder().Long(256, 77).Long(257, 41).Short(258, 1).Short(259, 4).Short(262, 0).Short(277, 1).Long(278, 41)
                                    .Build([TiffBuilder.Fax(Drawing(77, 41), 77, 4, false)]);

        AgreesWithWindows(tiff, TiffDecoder.Decode(tiff), tolerance: 0);
    }

    [TestMethod]
    [DataRow(1, 1), DataRow(1, 3), DataRow(3, 1), DataRow(3, 3)]
    public void FloatingPointSamples_AreReadDeep_ClampedToTheirRange(int samples, int predictor)
    {
        var random = new Random(17);
        var values = new float[Width * Height * samples];
        for (var i = 0; i < values.Length; i++) values[i] = (float)((random.NextDouble() * 1.2) - 0.1);
        var raw = new byte[values.Length * 4];
        if (predictor == 3) raw = FloatPredicted(values, samples);
        else MemoryMarshal.AsBytes(values.AsSpan()).CopyTo(raw);
        var builder = Described(new TiffBuilder(), 32, samples, photometric: samples == 1 ? 1 : 2).Short(259, 8).Short(339, 3).Short(317, predictor);

        var picture = TiffDecoder.Decode(builder.Build([TiffBuilder.Deflate(raw)]));

        Assert.IsTrue(picture.IsDeep);
        var rgba = MemoryMarshal.Cast<byte, ushort>(picture.Pixels);
        for (var p = 0; p < Width * Height; p++)
            for (var c = 0; c < 3; c++)
            {
                var value = values[(p * samples) + (samples == 1 ? 0 : c)];
                Assert.AreEqual((int)Math.Round(Math.Clamp((double)value, 0, 1) * 65535), rgba[(p * 4) + c], $"pixel {p}, channel {c}");
            }
    }

    [TestMethod]
    [DataRow(false), DataRow(true)]
    public void ABigTiff_ReadsAsTheSamePictureAsAClassicOne(bool bigEndian)
    {
        var classic = Built("rgb16", 5, new TiffBuilder { BigEndian = bigEndian }, tiled: false, planar: false, predictor: 2);
        var big = Built("rgb16", 5, new TiffBuilder { BigEndian = bigEndian, BigTiff = true }, tiled: false, planar: false, predictor: 2);

        CollectionAssert.AreEqual(TiffDecoder.Decode(classic).Pixels, TiffDecoder.Decode(big).Pixels);
    }

    [TestMethod]
    [DataRow(false), DataRow(true)]
    public void AJpegStrip_ReadsAsWindowsReadsIt(bool sharedTables)
    {
        var jpeg = File.ReadAllBytes(TestSampleData.Path("images", "photo_23.jpg"));
        var (width, height) = JpegSize(jpeg);
        var (tables, strip) = sharedTables ? SplitTables(jpeg) : (null, jpeg);
        var builder = new TiffBuilder().Long(256, width).Long(257, height).Short(258, 8, 8, 8).Short(259, 7).Short(262, 6).Short(277, 3)
                                       .Long(278, height);
        if (tables is not null) builder.Undefined(347, tables);
        var tiff = builder.Build([strip]);

        var picture = TiffDecoder.Decode(tiff);
        var windows = new PictureDecoder().DecodeRgb(tiff);

        Assert.AreEqual((windows.Width, windows.Height), (picture.Width, picture.Height));
        double total = 0;
        for (var p = 0; p < width * height; p++)
            for (var c = 0; c < 3; c++) total += Math.Abs(windows.Rgb[(p * 3) + c] - picture.Pixels[(p * 4) + 2 - c]);
        Assert.IsTrue(total / (width * height * 3) < 3, $"the pictures differ by {total / (width * height * 3):F2} on average");
    }

    [TestMethod]
    public void TheOrientationProfileAndGreyness_AreReadFromTheDirectory()
    {
        var profile = Enumerable.Range(0, 300).Select(i => (byte)i).ToArray();
        var builder = Described(new TiffBuilder(), 8, 1, photometric: 1).Short(274, 6).Undefined(34675, profile);

        var picture = TiffDecoder.Decode(builder.Build([new byte[Width * Height]]));

        Assert.AreEqual(6, picture.Orientation);
        CollectionAssert.AreEqual(profile, picture.Profile);
        Assert.IsTrue(picture.IsGrey);
        var plain = TiffDecoder.Decode(Built("rgba8", 1, new TiffBuilder(), false, false, 1));
        Assert.IsFalse(plain.IsGrey);
        Assert.IsNull(plain.Profile, "a TIFF with no profile tag has none");
        Assert.AreEqual(1, plain.Orientation);
    }

    [TestMethod]
    public void AJpegsExifOrientation_IsRead()
    {
        var exif = new TiffBuilder { BigEndian = true }.Short(274, 8).Build([]);
        var app1 = "Exif\0\0"u8.ToArray().Concat(exif).ToArray();
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE1, (byte)((app1.Length + 2) >> 8), (byte)(app1.Length + 2) }
            .Concat(app1).Concat(new byte[] { 0xFF, 0xDA, 0x00, 0x02, 0xFF, 0xD9 }).ToArray();

        Assert.AreEqual(8, ExifOrientation.OfJpeg(jpeg));
        Assert.AreEqual(1, ExifOrientation.OfJpeg(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }));
    }

    [TestMethod]
    public void ADamagedOrUnknownTiff_IsRefused()
    {
        var lzw = Built("rgb8", 5, new TiffBuilder(), false, false, 1);
        var truncated = Described(new TiffBuilder(), 8, 3, photometric: 2).Short(259, 5).Build([TiffBuilder.Lzw(new byte[Width * Height])]);
        var oldJpeg = Described(new TiffBuilder(), 8, 3, photometric: 2).Short(259, 6).Build([new byte[16]]);

        Assert.IsNotNull(TiffDecoder.Decode(lzw));
        Assert.ThrowsExactly<InvalidDataException>(() => TiffDecoder.Decode(truncated));
        Assert.ThrowsExactly<InvalidDataException>(() => TiffDecoder.Decode(oldJpeg));
        Assert.ThrowsExactly<InvalidDataException>(() => TiffDecoder.Decode([1, 2, 3, 4, 5, 6, 7, 8]));
        Assert.IsFalse(TiffDecoder.IsTiff([0x89, 0x50, 0x4E, 0x47]));
    }

    /// <summary>The tags every picture here has: its size, depth, samples and photometric, uncompressed, one strip of every row.</summary>
    private static TiffBuilder Described(TiffBuilder builder, int bits, int samples, int photometric) =>
        builder.Long(256, Width).Long(257, Height).Short(258, Enumerable.Repeat((long)bits, samples).ToArray()).Short(259, 1)
               .Short(262, photometric).Short(277, samples).Long(278, Height);

    /// <summary>A TIFF of random samples of the kind named, compressed and laid out as asked.</summary>
    private static byte[] Built(string kind, int compression, TiffBuilder builder, bool tiled, bool planar, int predictor)
    {
        var (bits, samples, photometric) = kind switch
        {
            "white1" => (1, 1, 0),
            "grey2" => (2, 1, 1),
            "grey4" => (4, 1, 1),
            "grey8" => (8, 1, 1),
            "grey16" => (16, 1, 1),
            "rgb8" => (8, 3, 2),
            "rgb16" => (16, 3, 2),
            "rgba8" or "premultiplied8" => (8, 4, 2),
            "palette1" => (1, 1, 3),
            "palette4" => (4, 1, 3),
            _ => (8, 1, 3),
        };
        var random = new Random(kind.Length * 31 + compression);
        var values = new int[Width * Height * samples];
        for (var p = 0; p < Width * Height; p++)
        {
            var alpha = random.Next(256);
            for (var s = 0; s < samples; s++)
            {
                var value = random.Next(1 << bits);
                if (kind == "premultiplied8") value = s == 3 ? alpha : random.Next(alpha + 1);
                values[(p * samples) + s] = value;
            }
        }

        Described(builder, bits, samples, photometric).Short(259, compression);
        if (predictor != 1) builder.Short(317, predictor);
        if (planar) builder.Short(284, 2);
        if (samples == 4) builder.Short(338, kind == "premultiplied8" ? 1 : 2);
        if (photometric == 3)
        {
            var entries = 1 << bits;
            var map = new long[entries * 3];
            for (var i = 0; i < map.Length; i++) map[i] = random.Next(256) * 257;
            builder.Short(320, map);
        }

        var (chunkWidth, chunkHeight) = tiled ? (16, 16) : (Width, 5);
        if (tiled) builder.Long(322, chunkWidth).Long(323, chunkHeight);
        else builder.Long(278, chunkHeight);

        var chunks = new List<byte[]>();
        var planes = planar ? samples : 1;
        var perPixel = planar ? 1 : samples;
        for (var plane = 0; plane < planes; plane++)
        for (var top = 0; top < Height; top += chunkHeight)
        for (var left = 0; left < Width; left += chunkWidth)
        {
            var rows = tiled ? chunkHeight : Math.Min(chunkHeight, Height - top);
            var rowBytes = ((chunkWidth * perPixel * bits) + 7) / 8;
            var raw = new byte[rowBytes * rows];
            for (var y = 0; y < rows; y++)
            {
                var row = new int[chunkWidth * perPixel];
                for (var x = 0; x < chunkWidth; x++)
                for (var s = 0; s < perPixel; s++)
                {
                    var (px, py) = (left + x, top + y);
                    if (px < Width && py < Height) row[(x * perPixel) + s] = values[(((py * Width) + px) * samples) + (planar ? plane : s)];
                }
                if (predictor == 2)
                    for (var i = row.Length - 1; i >= perPixel; i--) row[i] = (row[i] - row[i - perPixel]) & ((1 << bits) - 1);
                Pack(row, bits, builder.BigEndian, raw.AsSpan(y * rowBytes, rowBytes));
            }
            chunks.Add(compression switch
            {
                5 => TiffBuilder.Lzw(raw),
                8 => TiffBuilder.Deflate(raw),
                32773 => TiffBuilder.PackBits(raw, rowBytes),
                _ => raw,
            });
        }
        return builder.Build(chunks, tiled);
    }

    private static void Pack(int[] row, int bits, bool bigEndian, Span<byte> into)
    {
        for (var i = 0; i < row.Length; i++)
        {
            switch (bits)
            {
                case 8:
                    into[i] = (byte)row[i];
                    break;
                case 16:
                    if (bigEndian) BinaryPrimitives.WriteUInt16BigEndian(into[(i * 2)..], (ushort)row[i]);
                    else BinaryPrimitives.WriteUInt16LittleEndian(into[(i * 2)..], (ushort)row[i]);
                    break;
                default:
                    var bit = i * bits;
                    into[bit >> 3] |= (byte)(row[i] << (8 - bits - (bit & 7)));
                    break;
            }
        }
    }

    /// <summary>Floats as the floating-point predictor stores them: each row's bytes a plane apiece, most significant first, then differenced.</summary>
    private static byte[] FloatPredicted(float[] values, int samples)
    {
        var raw = new byte[values.Length * 4];
        var perRow = Width * samples;
        for (var y = 0; y < Height; y++)
        {
            var row = raw.AsSpan(y * perRow * 4, perRow * 4);
            for (var v = 0; v < perRow; v++)
            {
                var bits = BitConverter.SingleToUInt32Bits(values[(y * perRow) + v]);
                for (var b = 0; b < 4; b++) row[(b * perRow) + v] = (byte)(bits >> (24 - (b * 8)));
            }
            for (var i = row.Length - 1; i >= samples; i--) row[i] -= row[i - samples];
        }
        return raw;
    }

    /// <summary>A bilevel drawing: a frame, a filled disc, diagonal stripes and scattered dots, so every fax code mode is met.</summary>
    private static bool[] Drawing(int width, int height)
    {
        var random = new Random(19);
        var black = new bool[width * height];
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var frame = x == 0 || y == 0 || x == width - 1 || y == height - 1;
            var disc = ((x - 25) * (x - 25)) + ((y - 20) * (y - 20)) < 120;
            var stripe = x > 45 && (x + y) % 7 < 3;
            black[(y * width) + x] = frame || disc || stripe || random.Next(40) == 0;
        }
        return black;
    }

    private static byte Reverse(byte b)
    {
        var reversed = 0;
        for (var i = 0; i < 8; i++) reversed |= ((b >> i) & 1) << (7 - i);
        return (byte)reversed;
    }

    /// <summary>A JPEG's tables — its quantisation and Huffman segments — as a JPEG of their own, and the JPEG without them.</summary>
    private static (byte[] Tables, byte[] Remainder) SplitTables(byte[] jpeg)
    {
        var tables = new List<byte> { 0xFF, 0xD8 };
        var rest = new List<byte> { 0xFF, 0xD8 };
        var at = 2;
        while (jpeg[at + 1] != 0xDA)
        {
            var length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
            var segment = jpeg.AsSpan(at, length + 2).ToArray();
            (jpeg[at + 1] is 0xDB or 0xC4 ? tables : rest).AddRange(segment);
            at += length + 2;
        }
        tables.AddRange([0xFF, 0xD9]);
        rest.AddRange(jpeg.AsSpan(at).ToArray());
        return ([.. tables], [.. rest]);
    }

    private static (int Width, int Height) JpegSize(byte[] jpeg)
    {
        var at = 2;
        while (jpeg[at + 1] is not (0xC0 or 0xC1 or 0xC2)) at += BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2)) + 2;
        return (BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 7)), BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 5)));
    }

    /// <summary>The picture as Windows reads it and as the decoder did: alpha everywhere, colour where a pixel is opaque.</summary>
    private static void AgreesWithWindows(byte[] tiff, TiffPicture picture, int tolerance)
    {
        var windows = new PictureDecoder();
        var rgb = windows.DecodeRgb(tiff);
        var alpha = windows.DecodeAlpha(tiff);
        Assert.AreEqual((rgb.Width, rgb.Height), (picture.Width, picture.Height));

        var deep = picture.IsDeep ? MemoryMarshal.Cast<byte, ushort>(picture.Pixels).ToArray() : null;
        for (var p = 0; p < picture.Width * picture.Height; p++)
        {
            int Channel(int rgba) => deep is null
                ? picture.Pixels[(p * 4) + (rgba == 3 ? 3 : 2 - rgba)]
                : ((deep[(p * 4) + rgba] * 255) + 32767) / 65535;

            Assert.AreEqual(alpha.Alpha[p], Channel(3), tolerance, $"pixel {p}'s alpha");
            if (alpha.Alpha[p] != 255) continue;
            for (var c = 0; c < 3; c++) Assert.AreEqual(rgb.Rgb[(p * 3) + c], Channel(c), tolerance, $"pixel {p}, channel {c}");
        }
    }
}
