using System.IO;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Services;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;
using static Nexaflow.Tests.Features.Images.EditingFixtures;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// A card's thumbnail where Windows has none to give — no thumbnail handler for the file's type, or a folder it makes none for:
/// the picture decoded small by the feature's own decoders and stood upright, never the type's icon in its place.
/// </summary>
[TestClass]
[CoversNode("images-thumbnails")]
public class ThumbnailFallbackTests
{
    /// <summary>A file type no Windows thumbnail handler is registered for; the decoders read a picture by its bytes.</summary>
    private const string UnknownToWindows = ".nfxshot";

    private string _dir = null!;
    private ImageEditingServices _services = null!;

    [TestInitialize]
    public void Make()
    {
        _dir = TempDirectory();
        _services = new ImageEditingServices(VirtualFileSystem.Instance);
    }

    [TestCleanup]
    public void Clean() => Directory.Delete(_dir, recursive: true);

    [TestMethod]
    public async Task APhotoWindowsHasNoThumbnailOf_IsDecodedSmall_AndStoodUpright()
    {
        var photo = Path.Combine(_dir, "photo" + UnknownToWindows);
        File.WriteAllBytes(photo, OrientedPhotoBytes());
        var item = new ImageThumbItem { FilePath = photo, FileName = Path.GetFileName(photo) };

        await new ThumbnailLoadTask([item], 32, Shell(), _services).RunAsync(CancellationToken.None);

        Assert.IsNotNull(item.Thumbnail, "the picture itself, where the shell has no thumbnail of it");
        Assert.AreEqual(new Avalonia.PixelSize(16, 32), item.Thumbnail.PixelSize, "at the thumbnail's size, upright — not a square icon");
        AssertNear(Colour(OrientedPhotoSample.TopLeft), ScreenPixel(item.Thumbnail, 13, 3), tolerance: 24,
                   because: "the stored top-left is shown top-right");
    }

    [TestMethod]
    public async Task AFileNoDecoderReads_KeepsItsPlaceholder()
    {
        var notes = Path.Combine(_dir, "notes" + UnknownToWindows);
        File.WriteAllText(notes, "not a picture");
        var item = new ImageThumbItem { FilePath = notes, FileName = Path.GetFileName(notes) };

        await new ThumbnailLoadTask([item], 32, Shell(), _services).RunAsync(CancellationToken.None);

        Assert.IsNull(item.Thumbnail);
    }

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        return shell;
    }
}
