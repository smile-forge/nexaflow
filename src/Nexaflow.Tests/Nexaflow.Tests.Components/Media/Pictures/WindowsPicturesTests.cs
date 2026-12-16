using Nexaflow.Media.Pictures;
using Nexaflow.Media.Png;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// Pictures read whole through the Windows Imaging Component for an editor: a 16-bit PNG written by <see cref="PngEncoder"/> reads back
/// exactly at its depth, and a shallow one at eight bits.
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
    public void AnEightBitPng_ReadsAtEightBits()
    {
        var rgb = new byte[Width * Height * 3];
        for (int i = 0; i < rgb.Length; i++) rgb[i] = (byte)(i * 7);

        var frame = WindowsPictures.Frame(PngEncoder.EncodeRgb(rgb, Width, Height));

        Assert.IsNotNull(frame);
        Assert.IsFalse(frame.IsDeep, "an 8-bit PNG is read at eight bits");
        Assert.AreEqual((rgb[2], rgb[1], rgb[0], (byte)255), (frame.Pixels[0], frame.Pixels[1], frame.Pixels[2], frame.Pixels[3]), "blue, green, red, alpha");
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
    public void BytesThatAreNoPicture_ReadAsNone()
    {
        Assert.IsNull(WindowsPictures.Frame([1, 2, 3, 4]));
        Assert.IsNull(WindowsPictures.Frame([]));
    }

    private static ushort[] Samples(WindowsFrame frame)
    {
        var samples = new ushort[frame.Pixels.Length / 2];
        Buffer.BlockCopy(frame.Pixels, 0, samples, 0, frame.Pixels.Length);
        return samples;
    }
}
