using System.IO;
using System.IO.Compression;
using Nexaflow.IO.Common.OpenRaster;
using Nexaflow.Media.Photoshop;
using Nexaflow.Media.Tiff;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Features.Images.Editing.Codecs;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// The corpus's picture formats beyond the album's are what they say they are: each one read whole by the reader the app reads it
/// with — Skia for the icon and the WebP; the app's own readers for the TIFFs, Photoshop's two forms and OpenRaster.
/// A file the sweep opens without the viewer crashing proves little if the viewer could not read it.
/// </summary>
[TestClass]
public class ImageFormatSamplesTests
{
    private static string Sample(string name) => TestSampleData.Path("image-formats", name);

    [TestMethod]
    [CoversNode("images")]
    [DataRow("gradient.tif", 48, 32)]
    [DataRow("gradient.tiff", 48, 32)]
    public void ATiff_IsReadByTheAppsOwnDecoder_ToItsSize(string name, int width, int height)
    {
        var picture = TiffDecoder.Decode(File.ReadAllBytes(Sample(name)));

        Assert.AreEqual((width, height), (picture.Width, picture.Height), name);
    }

    [TestMethod]
    [CoversNode("images")]
    public void AnIcon_IsReadBySkia_ToItsSize()
    {
        using var picture = new SkiaImageDecoder().Decode(File.ReadAllBytes(Sample("icon.ico")), ImageContainer.Ico, maxLongEdge: null);

        Assert.AreEqual((48, 32), (picture.StoredFullSize.Width, picture.StoredFullSize.Height));
    }

    /// <summary>WebP is read by Skia, which carries its own decoder, so it reads on a machine with no WebP codec installed — a server's.</summary>
    [TestMethod]
    [CoversNode("images")]
    public void AWebp_IsReadByTheAppsOwnDecoder_ToItsSize()
    {
        using var picture = new SkiaImageDecoder().Decode(File.ReadAllBytes(Sample("pixel.webp")), ImageContainer.Webp, maxLongEdge: null);

        Assert.AreEqual(ImageContainer.Webp, picture.Container);
        Assert.AreEqual((1, 1), (picture.StoredFullSize.Width, picture.StoredFullSize.Height));
    }

    [TestMethod]
    [CoversNode("images-psd")]
    [DataRow("layered.psd", false)]
    [DataRow("layered.psb", true)]
    public void APhotoshopDocument_ReadsAsAnRgbPictureOfItsSize(string name, bool large)
    {
        using var stream = File.OpenRead(Sample(name));
        var header = PhotoshopReader.Read(stream).Header;

        Assert.AreEqual(large, header.IsLarge, name);
        Assert.AreEqual((48, 32, 3, 8), (header.Width, header.Height, header.Channels, header.Depth), name);
    }

    [TestMethod]
    [CoversNode("images-ora")]
    public void AnOpenRasterPackage_OpensOnItsMediaType_AndStacksItsOneLayer()
    {
        using var zip = ZipFile.OpenRead(Sample("layered.ora"));
        Assert.AreEqual("mimetype", zip.Entries[0].FullName, "the media type comes first");

        using var stack = new MemoryStream();
        using (var entry = zip.GetEntry("stack.xml")!.Open()) entry.CopyTo(stack);
        var image = OpenRasterPackage.Parse(stack.ToArray());

        Assert.AreEqual((48, 32), (image.Width, image.Height));
        Assert.IsNotNull(zip.GetEntry("data/background.png"), "the layer it names is in the package");
    }
}
