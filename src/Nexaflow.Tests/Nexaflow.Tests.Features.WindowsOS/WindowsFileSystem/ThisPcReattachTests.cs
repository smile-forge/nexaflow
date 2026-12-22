using System.Linq;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Tests.Features.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// What happens when a This PC tab is shown again. The view lets go of This PC while it is away, and coming
/// back catches up on what changed meanwhile by reading it again in place: each place keeps the row it
/// had — a settled one is not sent back to Reading nor probed again for an answer it already has — and a
/// place that came or went while the tab was away is listed or dropped.
/// </summary>
/// <remarks>
/// Serialized for the same reason <see cref="ThisPcProvidedRowsTests"/> is: a mount is process-wide, so
/// two fixtures alive at once each see the other's location.
/// </remarks>
[TestClass]
[DoNotParallelize]
[CoversNode("winfs-thispc")]
public class ThisPcReattachTests
{
    [TestMethod]
    public void ReattachingWithNothingChanged_KeepsTheRowsItAlreadyHad() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();
        Show(vm);

        var before = vm.Model.Listing.Entries.ToArray();

        Hide(vm);
        Show(vm);
        await vm.EntriesLoaded;

        // Reference equality, deliberately: a rebuild produces new entry objects even when it produces
        // the same list, and it is the rebuild — not the contents — this is about.
        CollectionAssert.AreEqual(before, vm.Model.Listing.Entries.ToArray(),
            "the rows were rebuilt for a This PC nothing had changed about");
    });

    /// <summary>The view put on screen: it attaches the tab to the shell and shows the pane, which follows This PC.</summary>
    private static void Show(FileSystemViewModel vm)
    {
        vm.AttachToShell();
        vm.Model.Pane.Attach();
    }

    /// <summary>The view put away.</summary>
    private static void Hide(FileSystemViewModel vm)
    {
        vm.DetachFromShell();
        vm.Model.Pane.Detach();
    }

    [TestMethod]
    public void ReattachingAfterALocationAppeared_RebuildsTheRows() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();
        Show(vm);
        var before = vm.Model.Listing.Entries.Count;

        Hide(vm);
        using var arrived = new ProvidedRootFixture();   // contributed while nobody was listening
        Show(vm);
        await vm.EntriesLoaded;

        Assert.AreEqual(before + 1, vm.Model.Listing.Entries.Count);
        Assert.IsTrue(vm.Model.Listing.Entries.Any(e => e.Path == arrived.VirtualRoot),
            "a location that appeared while the tab was away never showed up");
    });

    [TestMethod]
    public void ReattachingAfterALocationWentAway_RebuildsTheRows() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var going = new ProvidedRootFixture();

        var vm = await fx.ThisPcAsync();
        Show(vm);
        Assert.IsTrue(vm.Model.Listing.Entries.Any(e => e.Path == going.VirtualRoot), "fixture never listed");

        Hide(vm);
        going.Dispose();
        Show(vm);
        await vm.EntriesLoaded;

        Assert.IsFalse(vm.Model.Listing.Entries.Any(e => e.Path == going.VirtualRoot),
            "a location that went while the tab was away is still listed");
    });
}
