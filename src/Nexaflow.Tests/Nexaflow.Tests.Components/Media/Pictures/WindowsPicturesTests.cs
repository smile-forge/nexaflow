using Nexaflow.Media.Pictures;
using Nexaflow.Media.Png;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// Pictures read whole and written through the Windows Imaging Component for an editor: a 16-bit PNG written by <see cref="PngEncoder"/>
/// reads back exactly at its depth, a shallow one at eight bits (or widened exactly when asked), and a picture written as a BMP or a
/// GIF reads back as it was.
/// </summary>
[TestClass]
[CoversNode("images-codecs")]
public class WindowsPicturesTests
{
    private const int Width = 19, Height = 7;

    [TestMethod]
    public void ASixteenBitColourPng_ReadsBackSampleForSample_AsADeepFrame()
    {
        var rgba = new ushort[Width * Height * 4];
        var random = new Random(3);
        for (int i = 0; i < rgba.Length; i++) rgba[i] = (ushort)random.Next(65536);

        var frame = WindowsPictures.Frame(PngEncoder.EncodeRgba16(rgba, Width, Height));

        Assert.IsNotNull(frame);
        Assert.IsTrue(frame.IsDeep, "a 16-bit PNG is read at its depth");
        Assert.AreEqual((Width, Height, Width * 8), (frame.Width, frame.Height, frame.RowBytes));
        CollectionAssert.AreEqual(rgba, Samples(frame));
    }

    [TestMethod]
    public void ASixteenBitGreyPng_ReadsBackAsOpaqueGreys()
    {
        var greys = new ushort[Width * Height];
        for (int i = 0; i < greys.Length; i++) greys[i] = (ushort)(i * 431);

        var frame = WindowsPictures.Frame(PngEncoder.EncodeGrey16(greys, Width, Height));

        Assert.IsNotNull(frame);
        Assert.IsTrue(frame.IsDeep);
        var samples = Samples(frame);
        for (int i = 0; i < greys.Length; i++)
            CollectionAssert.AreEqual(new[] { greys[i], greys[i], greys[i], ushort.MaxValue }, samples[(i * 4)..(i * 4 + 4)], $"pixel {i}");
    }

    [TestMethod]
    public void AnEightBitPng_ReadsAtEightBits_AndWidensExactlyWhenAskedDeep()
    {
        var rgb = new byte[Width * Height * 3];
        for (int i = 0; i < rgb.Length; i++) rgb[i] = (byte)(i * 7);
        var png = PngEncoder.EncodeRgb(rgb, Width, Height);

        var shallow = WindowsPictures.Frame(png);
        var deep = WindowsPictures.DeepFrame(png);

        Assert.IsNotNull(shallow);
        Assert.IsFalse(shallow.IsDeep, "an 8-bit PNG is read at eight bits");
        Assert.AreEqual((rgb[2], rgb[1], rgb[0], (byte)255), (shallow.Pixels[0], shallow.Pixels[1], shallow.Pixels[2], shallow.Pixels[3]), "blue, green, red, alpha");
        Assert.IsNotNull(deep);
        Assert.IsTrue(deep.IsDeep);
        var samples = Samples(deep);
        for (int i = 0; i < Width * Height; i++)
            for (int c = 0; c < 3; c++)
                Assert.AreEqual(rgb[i * 3 + c] * 257, samples[i * 4 + c], $"pixel {i}, channel {c}");
    }

    [TestMethod]
    public void APictureWithoutAProfile_HasNone_AndStandsUpright()
    {
        var frame = WindowsPictures.Frame(PngEncoder.EncodeRgb(new byte[3], 1, 1));

        Assert.IsNotNull(frame);
        Assert.IsNull(frame.Profile);
        Assert.AreEqual(1, frame.Orientation);
    }

    [TestMethod]
    [DataRow(WindowsContainer.Bmp)]
    [DataRow(WindowsContainer.Gif)]
    public void APictureOfFewColours_WrittenAsBmpOrGif_ReadsBackAsItWas(WindowsContainer container)
    {
        var bgra = new byte[Width * Height * 4];
        byte[][] colours = [[0, 0, 255, 255], [0, 200, 0, 255], [90, 30, 10, 255]];
        for (int i = 0; i < Width * Height; i++) colours[i % colours.Length].CopyTo(bgra, i * 4);

        var written = WindowsPictures.Encode(new BgraPicture(Width, Height, bgra), container);
        var read = WindowsPictures.Pixels(written);

        Assert.IsNotNull(read);
        Assert.AreEqual((Width, Height), (read.Width, read.Height));
        CollectionAssert.AreEqual(bgra, read.Bgra);
    }

    [TestMethod]
    public void BytesThatAreNoPicture_ReadAsNone()
    {
        Assert.IsNull(WindowsPictures.Frame([1, 2, 3, 4]));
        Assert.IsNull(WindowsPictures.DeepFrame([]));
    }

    private static ushort[] Samples(WindowsFrame frame)
    {
        var samples = new ushort[frame.Pixels.Length / 2];
        Buffer.BlockCopy(frame.Pixels, 0, samples, 0, frame.Pixels.Length);
        return samples;
    }
}
