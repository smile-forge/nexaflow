using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Wsl.FileSystems;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Wsl;

/// <summary>
/// What a distro's places mean to the app: the provider owns a mounted distro's places and nothing else; they are on this computer; a
/// place reads as Linux names it — the distro's address, then each folder by its Linux name, joined by <c>/</c> — and copies as its
/// <c>wsl://</c> address, while a shell in the distro is given its Linux path; a delete is for good; a file opens as the app opens any.
/// </summary>
[TestClass]
[CoversNode("wslshell-place-crumbs")]
public sealed class WslFileSystemProviderTests
{
    private const string Root = "::wsl-placeprobe";

    private static LocationFileSystem Files(string kind = "wsl")
    {
        var files = new LocationFileSystem(VirtualFileSystem.Instance);
        files.RegisterLocation(new LocationMount(new ConnectionProfile(Root[2..], kind, "Placeprobe", "Placeprobe"),
                                                 LocationCapabilities.SameMachine | LocationCapabilities.Shell, null!));
        return files;
    }

    private static WslFileSystemProvider Provider(LocationFileSystem files, IFileOpener? opener = null)
        => new(Substitute.For<IShellServices>(), files, files, opener);

    private static BreadcrumbDisplay Shown(LocationFileSystem files, string path, PlaceNaming naming)
    {
        var crumb   = new BreadcrumbSegment { Label = path, Path = path, Content = new PlaceContent(path, naming) };
        var display = BreadcrumbDisplay.Of(crumb);
        Provider(files).DescribePlace(new PlaceContent(path, naming), display);
        return display;
    }

    [TestMethod]
    public void ItOwnsAMountedDistrosPlaces_AndNothingElse()
    {
        Assert.IsTrue(Provider(Files()).Owns($@"{Root}\etc"));
        Assert.IsTrue(Provider(Files()).Owns(Root));
        Assert.IsFalse(Provider(Files()).Owns(@"C:\work"), "this computer's place");
        Assert.IsFalse(Provider(Files(kind: "sftp")).Owns($@"{Root}\etc"), "a server's place is another feature's");
        Assert.IsTrue(Provider(Files()).IsOnThisComputer($@"{Root}\etc"), "Windows reaches a distro by its share");
        Assert.IsFalse(Provider(Files()).CanRecycle($@"{Root}\etc"), "a distro keeps no Recycle Bin");
    }

    [TestMethod]
    public void AWholePath_IsTheDistrosAddress_ThenEachFolderByItsLinuxName()
    {
        var display = Shown(Files(), $@"{Root}\etc\at 12%3A30", PlaceNaming.WholePath);

        CollectionAssert.AreEqual(new[] { "wsl://Placeprobe", "etc", "at 12:30" }, (System.Collections.ICollection)display.Parts);
        Assert.AreEqual("wsl://Placeprobe/etc/at 12:30", display.Text);
        Assert.AreEqual("wsl://Placeprobe/etc/at 12:30", display.CopyText, "copied as the address Nexaflow reopens");
        Assert.AreEqual("wsl://Placeprobe/etc/at 12:30", display.ToolTip);
    }

    [TestMethod]
    public void TheDistrosRoot_IsItsAddress()
        => Assert.AreEqual("wsl://Placeprobe/", Shown(Files(), Root, PlaceNaming.WholePath).Text);

    [TestMethod]
    public void AnOwnName_IsTheLinuxName_NotTheEncodedSegment()
    {
        var display = Shown(Files(), $@"{Root}\etc\at 12%3A30", PlaceNaming.OwnName);

        Assert.AreEqual("at 12:30", display.Text);
        Assert.AreEqual("wsl://Placeprobe/etc/at 12:30", display.CopyText);
    }

    [TestMethod]
    public void APlace_IsItsAddressForPeople_AndItsLinuxPathForAShell()
    {
        var files = Files();
        Assert.AreEqual("wsl://Placeprobe/etc/at 12:30", Provider(files).AddressOf($@"{Root}\etc\at 12%3A30", FileAddress.Shown));
        Assert.AreEqual("wsl://Placeprobe/etc/at 12:30", Provider(files).AddressOf($@"{Root}\etc\at 12%3A30", FileAddress.Copied));
        Assert.AreEqual("/etc/at 12:30", Provider(files).AddressOf($@"{Root}\etc\at 12%3A30", FileAddress.ForShell));
    }

    [TestMethod]
    public async Task AFile_OpensAsTheAppOpensAny_OrSaysNothingOpensIt()
    {
        var notes  = new FilePaneItem { Name = "notes.txt", Path = $@"{Root}\home\notes.txt" };
        var opener = Substitute.For<IFileOpener>();
        opener.OpenAsync(notes.Path, Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<FilePaneOpening>(new FilePaneOpening.Opened(false)));

        Assert.IsInstanceOfType<FilePaneOpening.Opened>(await Provider(Files(), opener).OpenAsync(notes, CancellationToken.None));
        var failed = await Provider(Files()).OpenAsync(notes, CancellationToken.None) as FilePaneOpening.Failed;
        StringAssert.Contains(failed?.Message, "notes.txt");
    }
}
