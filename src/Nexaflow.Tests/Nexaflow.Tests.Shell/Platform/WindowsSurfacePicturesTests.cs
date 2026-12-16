using Nexaflow.IO.Native.Windows;
using Nexaflow.Shell.Platform.Windows;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Shell.Platform;

/// <summary>
/// The pictures Windows reads for the text surface, installed as the app installs them: a metafile no decoder reads is played by GDI at the
/// size its header says.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("the app's platform services have no node in the product tree")]
public class WindowsSurfacePicturesTests
{
    [TestMethod]
    public void APlaceableWindowsMetafile_IsPlayed_AtTheSizeItsHeaderSays() => HeadlessShell.Run(() =>
    {
        SystemPictures.Use(new WindowsSurfacePictures(new PictureDecoder()));

        using var picture = EmbeddedPictures.Metafile(PlaceableMetafile.InchByHalfAnInch());

        Assert.IsNotNull(picture, "a metafile no decoder reads is played");
        Assert.AreEqual(96, picture.PixelSize.Width, 1, "an inch across, at the reader's 96 to the inch");
        Assert.AreEqual(48, picture.PixelSize.Height, 1, "half an inch down");
    });
}
