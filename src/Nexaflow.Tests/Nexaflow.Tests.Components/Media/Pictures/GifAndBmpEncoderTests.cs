using Nexaflow.IO.Native.Windows;
using Nexaflow.Media.Bmp;
using Nexaflow.Media.Gif;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// Pictures written as a GIF and a BMP with no imaging library, read back by Windows' own decoder: a picture of 256 colours or fewer as it
/// was, through as many codes as fill LZW's table again and again; one of more as at most 256, each pixel near its own colour; a BMP as it
/// was, its rows stored from the bottom up.
/// </summary>
[TestClass]
[CoversNode("images-codecs")]
public class GifAndBmpEncoderTests
{
    [TestMethod]
    [DataRow(1), DataRow(3), DataRow(17), DataRow(256)]
    public void APictureOfAFewColours_WrittenAsAGif_ReadsBackAsItWas(int colours)
    {
        var bgra = Picture(61, 37, colours, new Random(colours));

        var read = new PictureDecoder().DecodePremultipliedBgra(GifEncoder.EncodeBgra(bgra, 61, 37));

        Assert.AreEqual((61, 37), (read.Width, read.Height));
        CollectionAssert.AreEqual(bgra, read.Bgra);
    }

    [TestMethod]
    public void ALargeNoisyPicture_FillsTheCodeTableAgainAndAgain_AndReadsBackAsItWas()
    {
        var bgra = Picture(400, 300, 200, new Random(7));

        var read = new PictureDecoder().DecodePremultipliedBgra(GifEncoder.EncodeBgra(bgra, 400, 300));

        CollectionAssert.AreEqual(bgra, read.Bgra);
    }

    [TestMethod]
    public void APictureOfManyColours_IsWrittenInAtMost256_EachPixelNearItsOwn()
    {
        const int Side = 96;
        var bgra = new byte[Side * Side * 4];
        for (var y = 0; y < Side; y++)
        for (var x = 0; x < Side; x++)
        {
            var at = ((y * Side) + x) * 4;
            (bgra[at], bgra[at + 1], bgra[at + 2], bgra[at + 3]) = ((byte)(x * 255 / (Side - 1)), (byte)(y * 255 / (Side - 1)), (byte)((x + y) * 255 / (2 * (Side - 1))), 255);
        }

        var read = new PictureDecoder().DecodePremultipliedBgra(GifEncoder.EncodeBgra(bgra, Side, Side)).Bgra;

        var distinct = Enumerable.Range(0, Side * Side).Select(p => (read[p * 4], read[(p * 4) + 1], read[(p * 4) + 2])).Distinct().Count();
        Assert.IsTrue(distinct <= 256, $"{distinct} colours");
        Assert.IsTrue(distinct > 200, $"only {distinct} of the 256 a GIF holds were used");
        var errors = Enumerable.Range(0, bgra.Length).Where(i => i % 4 != 3).Select(i => Math.Abs(bgra[i] - read[i])).ToList();
        Assert.IsTrue(errors.Max() <= 24, $"a pixel strayed {errors.Max()} from its own colour");
        Assert.IsTrue(errors.Average() <= 4, $"pixels strayed {errors.Average():F1} on average");
    }

    [TestMethod]
    public void APicture_WrittenAsABmp_ReadsBackAsItWas_ItsBottomRowFirst()
    {
        var bgra = Picture(19, 7, 300, new Random(5));

        var bmp = BmpEncoder.EncodeBgra(bgra, 19, 7);
        var read = new PictureDecoder().DecodePremultipliedBgra(bmp);

        CollectionAssert.AreEqual(bgra, read.Bgra);
        CollectionAssert.AreEqual(bgra[(6 * 19 * 4)..(7 * 19 * 4)], bmp[54..(54 + (19 * 4))], "the first row stored is the bottom one");
    }

    /// <summary>An opaque picture of <paramref name="colours"/> random colours, each used.</summary>
    private static byte[] Picture(int width, int height, int colours, Random random)
    {
        var palette = Enumerable.Range(0, colours).Select(_ => (B: (byte)random.Next(256), G: (byte)random.Next(256), R: (byte)random.Next(256))).ToArray();
        var bgra = new byte[width * height * 4];
        for (var p = 0; p < width * height; p++)
        {
            var (b, g, r) = palette[p < colours ? p : random.Next(colours)];
            (bgra[p * 4], bgra[(p * 4) + 1], bgra[(p * 4) + 2], bgra[(p * 4) + 3]) = (b, g, r, 255);
        }
        return bgra;
    }
}
