using Nexaflow.IO.Common.Imaging;

using Nexaflow.IO.Native.Windows;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.IO.Common.Imaging;

/// <summary>
/// Pictures read through Windows' own decoders as 8-bit RGB: a PNG at its size and in its colour, and bytes that are no picture
/// refused. That Windows reads Nexaflow.Media's PNG writer pixel for pixel is the writer's own test, in Tests.Components.
/// </summary>
[TestClass]
[CoversNode("owned-video")]
public class PictureDecoderTests
{
    [TestMethod]
    public void BytesThatAreNoPicture_AreRefused() =>
        Assert.ThrowsExactly<InvalidDataException>(() => new PictureDecoder().DecodeRgb("not a picture"u8.ToArray()));

    [TestMethod]
    public void APng_ReadsBackAtItsSize_InItsOneColour()
    {
        // A solid-colour PNG of the image sample set, which ImageSamples writes byte for byte.
        var picture = new PictureDecoder().DecodeRgb(File.ReadAllBytes(TestSampleData.Path("images", "photo_15.png")));

        Assert.AreEqual((180, 180), (picture.Width, picture.Height));
        int differing = 0;
        for (int p = 1; p < picture.Width * picture.Height; p++)
            if (!picture.Rgb.AsSpan(p * 3, 3).SequenceEqual(picture.Rgb.AsSpan(0, 3))) differing++;
        Assert.AreEqual(0, differing, "every pixel the one colour it was written in");
    }
}
