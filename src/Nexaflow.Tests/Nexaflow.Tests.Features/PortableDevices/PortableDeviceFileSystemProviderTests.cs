using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.PortableDevices;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.PortableDevices;

/// <summary>
/// What a phone's places mean to the app: the provider owns a portable device's location and nothing else, says none of it is on
/// this computer, names a place as the device does, checks every copy to or from it, never recycles, hands a file over as a copy
/// fetched here and a folder not at all, and opens a file the way the app opens any.
/// </summary>
[TestClass]
[CoversNode("portable-devices")]
public sealed class PortableDeviceFileSystemProviderTests
{
    private const string Dcim = @"::wpd-usb-vid-04e8-pid-6860\Internal storage\DCIM";

    private IShellServices _shell = null!;
    private IVirtualFileSystem _vfs = null!;
    private IFilePlaces _places = null!;
    private PortableDeviceFileSystemProvider _provider = null!;

    [TestInitialize]
    public void Setup()
    {
        _places = Substitute.For<IFilePlaces>();
        _places.CrumbsOf(Dcim).Returns([new FilePaneCrumb("Galaxy S21", "::wpd-usb-vid-04e8-pid-6860"),
                                        new FilePaneCrumb("Internal storage", @"::wpd-usb-vid-04e8-pid-6860\Internal storage"),
                                        new FilePaneCrumb("DCIM", Dcim)]);
        _places.DisplayNameOf(Dcim).Returns("DCIM");
        var fileSystems = Substitute.For<IFileSystems>();
        fileSystems.Places.Returns(_places);
        _shell = Substitute.For<IShellServices>();
        _shell.FileSystems.Returns(fileSystems);
        _vfs = Substitute.For<IVirtualFileSystem>();
        _provider = new PortableDeviceFileSystemProvider(_shell, _vfs);
    }

    [TestMethod]
    public void ItOwnsAPortableDevicesLocation_AndNothingElse()
    {
        Assert.IsTrue(_provider.Owns(Dcim));
        Assert.IsTrue(_provider.Owns("::WPD-usb-x"), "whatever the case it is written in");
        Assert.IsFalse(_provider.Owns(@"::wsl-ubuntu\home"));
        Assert.IsFalse(_provider.Owns(@"C:\Users"));
        Assert.IsFalse(_provider.IsOnThisComputer(Dcim), "no Windows call reaches a file on a device");
    }

    [TestMethod]
    public void APlace_ReadsAsTheDeviceNamesIt()
    {
        Assert.AreEqual(@"Galaxy S21\Internal storage\DCIM", _provider.AddressOf(Dcim, FileAddress.Shown));
        Assert.AreEqual(@"Galaxy S21\Internal storage\DCIM", _provider.AddressOf(Dcim, FileAddress.Copied));

        var whole = new BreadcrumbDisplay();
        _provider.DescribePlace(new PlaceContent(Dcim, PlaceNaming.WholePath), whole);
        CollectionAssert.AreEqual(new[] { "Galaxy S21", "Internal storage", "DCIM" }, whole.Parts.ToArray());
        Assert.AreEqual(@"Galaxy S21\Internal storage\DCIM", whole.CopyText);

        var own = new BreadcrumbDisplay();
        _provider.DescribePlace(new PlaceContent(Dcim, PlaceNaming.OwnName), own);
        CollectionAssert.AreEqual(new[] { "DCIM" }, own.Parts.ToArray());
    }

    [TestMethod]
    public void EveryCopy_IsCheckedOnTheWayInAndOut_AndADeleteIsForGood()
    {
        var disk = Substitute.For<IFileSystemProvider>();
        Assert.IsTrue(_provider.TransferTerms(Dcim, FileTransferEnd.To, disk).Verify);
        Assert.IsTrue(_provider.TransferTerms(Dcim, FileTransferEnd.From, disk).Verify);
        Assert.IsNull(_provider.TransferTerms(Dcim, FileTransferEnd.To, disk).Refusal);
        Assert.IsFalse(_provider.CanRecycle(Dcim));
    }

    [TestMethod]
    public async Task AFile_IsHandedOverAsACopyFetchedHere_AndAFolderNotAtAll()
    {
        var photo = Dcim + @"\a.jpg";
        _vfs.GetEntryAsync(photo, Arg.Any<CancellationToken>()).Returns(new LocationEntry("a.jpg", false, 3, DateTime.Now));
        _vfs.MaterializeFileAsync(photo, Arg.Any<CancellationToken>()).Returns(@"C:\temp\a.jpg");
        _vfs.GetEntryAsync(Dcim, Arg.Any<CancellationToken>()).Returns(new LocationEntry("DCIM", true, 0, DateTime.Now));

        Assert.AreEqual(@"C:\temp\a.jpg", await _provider.HandOverAsync(photo, CancellationToken.None));
        Assert.IsNull(await _provider.HandOverAsync(Dcim, CancellationToken.None));
    }

    [TestMethod]
    public async Task AFile_OpensAsTheAppOpensAny_OrSaysNothingOpensIt()
    {
        var photo  = new FilePaneItem { Path = Dcim + @"\a.jpg", Name = "a.jpg" };
        var opener = Substitute.For<IFileOpener>();
        opener.OpenAsync(photo.Path, Arg.Any<CancellationToken>()).Returns(ValueTask.FromResult<FilePaneOpening>(new FilePaneOpening.Opened(false)));

        var opening = new PortableDeviceFileSystemProvider(_shell, _vfs, opener);
        Assert.IsInstanceOfType<FilePaneOpening.Opened>(await opening.OpenAsync(photo, CancellationToken.None));

        var failed = await _provider.OpenAsync(photo, CancellationToken.None) as FilePaneOpening.Failed;
        StringAssert.Contains(failed?.Message, "a.jpg", "with nothing to open files, it says so");
    }

    [TestMethod]
    public void ANameTheDeviceCannotHold_IsRefusedInWords()
    {
        _vfs.CanName(Dcim, "ok.jpg").Returns(true);
        _vfs.CanName(Dcim, "a:b").Returns(false);
        Assert.IsNull(_provider.NameRefusal(Dcim, "ok.jpg"));
        StringAssert.Contains(_provider.NameRefusal(Dcim, "a:b"), "a:b");
    }
}
