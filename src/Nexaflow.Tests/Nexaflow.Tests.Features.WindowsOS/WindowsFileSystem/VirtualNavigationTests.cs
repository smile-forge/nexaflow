using Nexaflow.IO.Common;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Localization;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// Browsing a provided location. The promise is that it behaves like a place of its own: you go into it
/// from This PC, Up walks back out to This PC, and the folder it actually maps to is never shown. Reaching
/// the same folder by its real path is a separate journey that keeps the real trail — the two coexist and
/// neither is canonicalised.
/// </summary>
/// <remarks>Serialized for the same reason as <see cref="ThisPcProvidedRowsTests"/>: mounts are process-wide.</remarks>
[TestClass]
[DoNotParallelize]
[CoversNode("winfs-thispc-providers")]
public class VirtualNavigationTests
{
    private static async Task<List<FilePaneCrumb>> Crumbs(FileSystemViewModel vm)
    {
        List<FilePaneCrumb> captured = [];
        vm.NavigationChanged += segs => { captured = [.. segs]; };
        await vm.BrowseToAsync(vm.CurrentPath);   // re-fire for the current location
        return captured;
    }

    private static async Task WaitForEntries(FileSystemViewModel vm, int expected)
    {
        for (int i = 0; i < 200 && vm.Model.Listing.Entries.Count != expected; i++) await Task.Delay(10);
    }

    // ── The mounted journey ──────────────────────────────────────────────────

    [TestMethod]
    public void EnteringAProvidedLocationListsItsContents() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();

        await vm.BrowseToAsync(fx.VirtualRoot);
        await WaitForEntries(vm, 2);

        CollectionAssert.AreEquivalent(
            new[] { "Documents", "top.txt" },
            vm.Model.Listing.Entries.Select(e => e.Name).ToArray());
    });

    [TestMethod]
    public void NothingInsideAProvidedLocationEverRevealsTheRealFolder() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();

        await vm.BrowseToAsync(fx.VirtualRoot);
        await WaitForEntries(vm, 2);

        Assert.IsFalse(vm.CurrentPath.Contains(fx.RealRoot, StringComparison.OrdinalIgnoreCase));
        foreach (var entry in vm.Model.Listing.Entries)
            Assert.IsFalse(entry.Path.Contains(fx.RealRoot, StringComparison.OrdinalIgnoreCase),
                $"'{entry.Name}' leaked the real location: {entry.Path}");
    });

    [TestMethod]
    public void TheRealFolderStaysHiddenTwoLevelsDownToo() => AsyncPump.Run(async () =>
    {
        // The regression this guards: the streaming loader reports FileSystemInfo.FullName, which IS the
        // real path. Child paths must be composed from the virtual parent instead.
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();

        await vm.BrowseToAsync(Path.Combine(fx.VirtualRoot, "Documents"));
        await WaitForEntries(vm, 2);

        Assert.AreEqual($@"{fx.VirtualRoot}\Documents", vm.CurrentPath);
        var notes = vm.Model.Listing.Entries.Single(e => e.Name == "notes.txt");
        Assert.AreEqual($@"{fx.VirtualRoot}\Documents\notes.txt", notes.Path);
    });

    [TestMethod]
    public void GoingUpWalksBackToTheProvidedRootAndThenToThisPc() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();

        await vm.BrowseToAsync(Path.Combine(fx.VirtualRoot, "Documents", "Nested"));
        Assert.AreEqual($@"{fx.VirtualRoot}\Documents\Nested", vm.CurrentPath);

        vm.NavigateUp();
        await vm.Browsing;
        Assert.AreEqual($@"{fx.VirtualRoot}\Documents", vm.CurrentPath);

        vm.NavigateUp();
        await vm.Browsing;
        Assert.AreEqual(fx.VirtualRoot, vm.CurrentPath);

        vm.NavigateUp();
        await vm.Browsing;
        Assert.IsTrue(vm.IsThisPcMode, "above a provided root is This PC, not the folder it maps to");
    });

    [TestMethod]
    public void TheBreadcrumbNamesTheLocationNotItsId() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();

        await vm.BrowseToAsync(Path.Combine(fx.VirtualRoot, "Documents"));

        var crumbs = await Crumbs(vm);
        CollectionAssert.AreEqual(
            new[] { Str.Get("WindowsFileSystem.ThisPc.Title"), fx.Label, "Documents" },
            crumbs.Select(c => c.Label).ToArray());
        Assert.IsFalse(crumbs.Any(c => c.Path.Contains(fx.RealRoot, StringComparison.OrdinalIgnoreCase)));
    });

    [TestMethod]
    public void AVirtualPathSurvivesTheRoundTripThroughSavedTabState() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();
        await vm.BrowseToAsync(Path.Combine(fx.VirtualRoot, "Documents"));

        // What the page registration persists is the last breadcrumb's path.
        var persisted = (await Crumbs(vm))[^1].Path;

        var restored = await fx.ThisPcAsync();
        await restored.BrowseToAsync(persisted);

        Assert.AreEqual($@"{fx.VirtualRoot}\Documents", restored.CurrentPath);
    });

    [TestMethod]
    public void TheTreeExpandsAProvidedLocationIntoItsRealSubfolders() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();

        var node = vm.Model.Navigation.TreeRoots.Single(n => n.Kind == FilePaneNodeKind.Home)
                     .Children.Single(c => c.Path == fx.VirtualRoot);

        // The place offers its expander once its probe says it is there and holds folders.
        for (int i = 0; i < 200 && node.Children.Count == 0; i++) await Task.Delay(10);
        node.IsExpanded = true;
        for (int i = 0; i < 200 && !node.Children.Any(c => c.Name == "Documents"); i++) await Task.Delay(10);

        var child = node.Children.SingleOrDefault(c => c.Name == "Documents");
        Assert.IsNotNull(child, "a mounted node expands like any other folder");
        Assert.AreEqual($@"{fx.VirtualRoot}\Documents", child!.Path,
                        "and its children stay in the virtual path space");
    });

    // ── The real journey, unchanged ──────────────────────────────────────────

    [TestMethod]
    public void ReachingTheSameFolderByItsRealPathKeepsTheRealTrail() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var real = Path.Combine(fx.RealRoot, "Documents");
        var vm   = await fx.AtAsync(real);

        Assert.AreEqual(real, vm.CurrentPath, "the real route is not rewritten to the mount");

        vm.NavigateUp();
        await vm.Browsing;
        Assert.AreEqual(fx.RealRoot, vm.CurrentPath,
                        "Up from a real path walks the real chain, not out to This PC");
    });

    [TestMethod]
    public void AnOrdinaryFolderIsUnaffectedByAnyOfThis() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture(withProvider: false);
        var dir = Path.Combine(TestTemp.Root, "nexa-plain-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "sub"));
        File.WriteAllText(Path.Combine(dir, "a.txt"), "a");
        try
        {
            var vm = await fx.AtAsync(dir);
            await WaitForEntries(vm, 2);

            Assert.AreEqual(dir, vm.CurrentPath);
            Assert.AreEqual(Path.Combine(dir, "a.txt"), vm.Model.Listing.Entries.Single(e => e.Name == "a.txt").Path);
        }
        finally { try { Directory.Delete(dir, recursive: true); } catch { } }
    });

    // ── Withdrawal ───────────────────────────────────────────────────────────

    [TestMethod]
    public void ATabInsideAProvidedLocationCannotFollowItAfterItIsWithdrawn() => AsyncPump.Run(async () =>
    {
        using var fx = new ProvidedRootFixture();
        var vm = await fx.ThisPcAsync();
        await vm.BrowseToAsync(fx.VirtualRoot);
        Assert.AreEqual(fx.VirtualRoot, vm.CurrentPath);

        Nexaflow.IO.Common.VirtualFileSystem.Instance.UnregisterMount(fx.MountId);

        // Navigation is gated on the VFS, so a withdrawn location simply stops resolving rather than
        // showing the user a folder that is no longer theirs to browse.
        await vm.BrowseToAsync(Path.Combine(fx.VirtualRoot, "Documents"));
        Assert.AreEqual(fx.VirtualRoot, vm.CurrentPath);
    });
}
