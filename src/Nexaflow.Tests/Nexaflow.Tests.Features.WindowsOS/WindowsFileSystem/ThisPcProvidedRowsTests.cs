using Nexaflow.IO.Common;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// Rows contributed to "This PC" by an <c>IThisPcItemProvider</c>. They are shaped like drive rows on
/// purpose — same entry type, same Loading→Ready settle — so the list, the columns and the context menu
/// need no special case.
/// </summary>
/// <remarks>
/// Serialized: a mount is process-wide (every window browses the same namespace), so two fixtures alive
/// at once would each see the other's location in This PC. That is correct product behaviour and a
/// hopeless basis for parallel assertions.
/// </remarks>
[TestClass]
[DoNotParallelize]
[CoversNode("winfs-thispc-providers")]
public class ThisPcProvidedRowsTests
{
    /// <summary>The settle runs off the UI thread (as every row's probe does), so poll rather than assume.</summary>
    private static async Task WaitForAsync(Func<bool> condition, string because)
    {
        for (int i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.IsTrue(condition(), because);
    }

    /// <summary>This fixture's row, by the path it is browsed at rather than by position.</summary>
    private static FilePaneItem Row(ProvidedRootFixture fx, FileSystemViewModel vm)
        => vm.Model.Listing.Entries.Single(e => e.Path == fx.VirtualRoot);

    [TestMethod]
    public void AProvidedLocationAppearsAfterTheRealDrives() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();

        var driveCount = DriveInfo.GetDrives().Length;
        Assert.AreEqual(driveCount + 1, vm.Model.Listing.Entries.Count);
        Assert.AreEqual(fx.Label, vm.Model.Listing.Entries[^1].Name, "provided rows follow the drives");
    });

    [TestMethod]
    public void AProvidedRowCarriesItsTypeAndCloudIcon() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var row = Row(fx, await fx.ThisPcAsync());

        Assert.AreEqual("Test Cloud", row.Place!.KindLabel);
        Assert.AreEqual("Test Cloud", row.TypeLabel);
        Assert.AreEqual(PlaceIcon.Cloud, row.Place.Icon);
        Assert.IsNotNull(row.Place, "it is a top-level This PC row, like a drive");
        Assert.IsTrue(row.IsFolder);
    });

    [TestMethod]
    public void AProvidedRowPointsAtItsVirtualRootNotTheRealFolder() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm  = await fx.ThisPcAsync();
        var row = vm.Model.Listing.Entries.Single(e => e.Name == fx.Label);

        Assert.AreEqual(fx.VirtualRoot, row.Path);
        Assert.IsFalse(row.Path.Contains(fx.RealRoot, StringComparison.OrdinalIgnoreCase));
    });

    [TestMethod]
    public void AProvidedRowSettlesReadyWhenItsLocationIsThere() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var row = Row(fx, await fx.ThisPcAsync());

        await WaitForAsync(() => row.Place!.Status == PlaceStatus.Ready, "an existing location settles Ready");
    });

    [TestMethod]
    public void AProvidedRowSettlesUnavailableWhenItsLocationHasGone() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        Directory.Delete(fx.RealRoot, recursive: true);

        var row = Row(fx, await fx.ThisPcAsync());

        await WaitForAsync(() => row.Place!.Status == PlaceStatus.Unavailable,
                           "a sync folder that has gone shows the unavailable badge rather than pretending to work");
    });

    [TestMethod]
    public void ARowWhoseDetailChanged_IsProbedAgain_AndAStoppedPlaceStillOpens() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();
        // This PC on screen: the view attaches the tab and shows the pane, which watches what it lists.
        vm.AttachToShell();
        vm.Model.Pane.Attach();
        await WaitForAsync(() => Row(fx, vm).Place!.Status == PlaceStatus.Ready, "the place settles ready first");

        lock (ProvidedRootFixture.Registered) ProvidedRootFixture.FakeCloudProvider.Stopped.Add(fx.MountId);
        ProvidedRootFixture.FakeCloudProvider.RaiseDetail(fx.MountId);

        await WaitForAsync(() => Row(fx, vm).Place!.Status == PlaceStatus.Stopped,
                           "a row its contributor says has changed is probed again, though the rows themselves did not change");
        Assert.IsTrue(Row(fx, vm).Place!.HasChildren, "a stopped place still opens: opening it starts it");
    });

    [TestMethod]
    public void AProvidedRowShowsNoSizeBecauseWeDoNotWalkTheTreeToInventOne() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var row = Row(fx, await fx.ThisPcAsync());

        await WaitForAsync(() => row.Place!.Status == PlaceStatus.Ready, "settled");
        Assert.AreEqual(string.Empty, row.SizeLabel);
    });

    [TestMethod]
    public void ReturningToThisPcRefreshesTheProvidedRowWithoutDuplicatingIt() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();
        var before = vm.Model.Listing.Entries.Count;

        await vm.BrowseToAsync(fx.VirtualRoot);
        await vm.GoToThisPcAsync();
        await vm.EntriesLoaded;

        Assert.AreEqual(before, vm.Model.Listing.Entries.Count);
        Assert.AreEqual(1, vm.Model.Listing.Entries.Count(e => e.Path == fx.VirtualRoot));
    });

    [TestMethod]
    public void WithNoProvidersThisPcIsExactlyTheDriveListItAlwaysWas() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture(withProvider: false);
        var vm = await fx.ThisPcAsync();

        Assert.AreEqual(DriveInfo.GetDrives().Length, vm.Model.Listing.Entries.Count);
        Assert.IsFalse(vm.Model.Listing.Entries.Any(e => e.Path == fx.VirtualRoot));
    });

    [TestMethod]
    public void TheFolderTreeGetsANodeForTheProvidedLocation() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();

        var thisPc = vm.Model.Navigation.TreeRoots.Single(n => n.Kind == FilePaneNodeKind.Home);
        var node   = thisPc.Children.SingleOrDefault(c => c.Path == fx.VirtualRoot);

        Assert.IsNotNull(node, "the provided location sits beside the drives in the tree");
        Assert.AreEqual(fx.Label, node!.Name);
        Assert.AreEqual(PlaceIcon.Cloud, node.Item!.Place!.Icon);
    });

    [TestMethod]
    public void AProvidedRowGetsTheThisPcContextMenuJustLikeADrive() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm  = await fx.ThisPcAsync();
        var row = Row(fx, vm);

        // The guard in BuildContextActions short-circuits This PC mode unless the selection is a
        // top-level row; a provided row must clear it, or right-clicking one gives nothing at all.
        var actions = vm.BuildContextActions([row]);

        Assert.IsNotNull(actions);
    });
}
