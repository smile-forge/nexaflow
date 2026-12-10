using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.FileSystems;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Session.FileSystems;
using Nexaflow.Tests.Features.WindowsFileSystem.Model;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// A crumb standing for a place on this computer reads as a person names it: a whole path as its parts, so the shell can
/// shorten it from the middle, or the place's own name — and a place another provider owns is left to that provider.
/// </summary>
[TestClass]
[CoversNode("winfs-place-crumbs")]
public sealed class FileSystemPlaceDisplayTests
{
    /// <summary>The browser's file systems over <paramref name="files"/>, with any providers a test adds besides.</summary>
    private static RuntimeFileSystems FileSystems(IVirtualFileSystem files, params IFileSystemProvider[] others)
    {
        var shell   = ModelHarness.Shell();
        var runtime = new FileBrowserRuntime(shell, Substitute.For<IAIService>(), new Dictionary<Type, IFeatureConfig>(), files);
        return new RuntimeFileSystems(() => [runtime.ThisPc, runtime.Disks, .. others], new ShellFilePaneHost(shell), new VfsPlaces(files, shell));
    }

    private static BreadcrumbDisplay Shown(IFileSystems fileSystems, string path, PlaceNaming naming)
    {
        var crumb   = new BreadcrumbSegment { Label = path, Path = path, Content = new PlaceContent(path, naming) };
        var display = BreadcrumbDisplay.Of(crumb);
        new FileSystemPlaceDisplay(fileSystems).Apply(crumb, display);
        return display;
    }

    [TestMethod]
    public void AWholePath_IsItsParts_JoinedAsWindowsJoinsThem()
    {
        var display = Shown(FileSystems(VirtualFileSystem.Instance), @"D:\work\src\temp", PlaceNaming.WholePath);

        CollectionAssert.AreEqual(new[] { "D:", "work", "src", "temp" }, (System.Collections.ICollection)display.Parts);
        Assert.AreEqual(@"D:\work\src\temp", display.Text);
        Assert.AreEqual(@"D:\work\src\temp", display.CopyText);
        Assert.AreEqual(@"D:\work\src\temp", display.ToolTip);
    }

    [TestMethod]
    public void ARoot_IsOnePart_Whole()
    {
        var display = Shown(FileSystems(VirtualFileSystem.Instance), @"D:\", PlaceNaming.WholePath);

        CollectionAssert.AreEqual(new[] { @"D:\" }, (System.Collections.ICollection)display.Parts);
    }

    [TestMethod]
    public void AnOwnName_IsTheName_AndCopiesTheWholePath()
    {
        var display = Shown(FileSystems(VirtualFileSystem.Instance), @"D:\work\notes.txt", PlaceNaming.OwnName);

        Assert.AreEqual("notes.txt", display.Text);
        Assert.AreEqual(@"D:\work\notes.txt", display.CopyText);
    }

    [TestMethod]
    public void APageLabel_IsKept()
    {
        var display = Shown(FileSystems(VirtualFileSystem.Instance), @"D:\work\notes.txt", PlaceNaming.PageLabel);

        Assert.AreEqual(@"D:\work\notes.txt", display.Text, "the page chose the label; only what is copied and shown on hover is the filter's");
    }

    [TestMethod]
    public void ALocationsPlace_IsLeftToTheProviderThatOwnsIt()
    {
        var files = new LocationFileSystem(VirtualFileSystem.Instance);
        files.RegisterLocation(new LocationMount(new ConnectionProfile("wsl-crumbprobe", "wsl", "Crumbprobe", "Crumbprobe"),
                                                 LocationCapabilities.SameMachine, null!));
        var distros = Substitute.For<IFileSystemProvider>();
        distros.Order.Returns(100);
        distros.Owns(Arg.Is<string>(path => path.StartsWith("::wsl-", StringComparison.OrdinalIgnoreCase))).Returns(true);

        var display = Shown(FileSystems(files, distros), @"::wsl-crumbprobe\etc", PlaceNaming.WholePath);

        Assert.AreEqual(@"::wsl-crumbprobe\etc", display.Text, "a distro's folder is the WSL feature's to restate");
        distros.Received(1).DescribePlace(Arg.Is<PlaceContent>(place => place.Path == @"::wsl-crumbprobe\etc"), display);
    }
}
