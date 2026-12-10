using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.VirtualDisk.Handlers;
using Nexaflow.Features.VirtualDisk.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.VirtualDisk;

/// <summary>
/// The inspector tab's own surfaces: the metadata pane, the contents tree's lazy expansion, and the two
/// actions in the bar beside it.
/// <para>
/// The tab is read-only by design and that is the rule most easily broken by a well-meaning change:
/// activating a row expands a folder and does <i>nothing at all</i> for a file. Launching content out of a
/// disk image is the file explorer's job, reached by browsing into the image — a viewer that also launched
/// would give the same file two different open paths with different security scopes.
/// </para>
/// </summary>
[TestClass]
public class VirtualDiskSurfaceTests
{
    private static VirtualFileSystem DiskVfs()
    {
        var vfs = new VirtualFileSystem();
        vfs.RegisterHandler(new DiskImageArchiveHandler());
        return vfs;
    }

    private static async Task<VirtualDiskViewModel> LoadedAsync(string path, IShellServices? shell = null)
    {
        var vfs = DiskVfs();
        var vm  = new VirtualDiskViewModel(path, PaneShells.Over(vfs, shell), vfs);
        await vm.WhenLoaded;
        return vm;
    }

    // ── Metadata pane ─────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("vdisk-format-summary")]
    public async Task TheSummaryNamesTheFormatAndItsCapacity()
    {
        using var fix = new DiskSampleFactory.Fixtures();

        var vm = await LoadedAsync(fix.VhdPath);

        Assert.AreEqual("VHD", vm.Format);
        Assert.IsFalse(string.IsNullOrWhiteSpace(vm.CapacityText));
        Assert.IsTrue(vm.IsRecognised);
    }

    [TestMethod]
    [CoversNode("vdisk-format-summary")]
    public async Task AnImageTheReaderCannotOpenSaysSo_RatherThanShowingBlanks()
    {
        var path = Path.Combine(TestTemp.Root, $"notadisk_{Guid.NewGuid():N}.vhd");
        File.WriteAllBytes(path, [0x00, 0x01, 0x02, 0x03]);
        try
        {
            var vm = await LoadedAsync(path);

            Assert.IsFalse(vm.IsRecognised);
            Assert.IsTrue(vm.IsLoaded, "and the load is over, so this is a verdict rather than a mid-read state");
            Assert.IsFalse(vm.ExtractCommand.CanExecute(null),
                           "there is nothing to extract from an image that could not be read");
        }
        finally { try { File.Delete(path); } catch { } }
    }

    [TestMethod]
    [CoversNode("vdisk-volume-table")]
    public async Task EachVolumeGetsARowWithItsFilesystemAndSize()
    {
        using var fix = new DiskSampleFactory.Fixtures();

        var vm = await LoadedAsync(fix.VhdPath);

        Assert.AreEqual(1, vm.Volumes.Count);
        var volume = vm.Volumes[0];
        StringAssert.Contains(volume.Title, "Volume", "rows are numbered, since a partitioned image has several");
        Assert.IsFalse(string.IsNullOrWhiteSpace(volume.Detail),
                       "the filesystem (and label, where there is one) - which volume holds the data is the " +
                       "first thing anyone wants to know");
        StringAssert.Contains(volume.Usage, "used of", "how full it is, not just how big");
    }

    // ── Contents tree ─────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public async Task TheRootListsFoldersBeforeFiles()
    {
        using var fix = new DiskSampleFactory.Fixtures();

        var vm = await LoadedAsync(fix.VhdPath);

        var kinds = vm.Pane.Listing.Entries.Select(r => r.IsFolder).ToList();
        CollectionAssert.AreEqual(kinds.OrderByDescending(k => k).ToList(), kinds,
                                  "folders group at the top, as they do everywhere else in the app");
    }

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public async Task AFolderLoadsItsChildrenOnlyWhenItIsFirstOpened()
    {
        using var fix = new DiskSampleFactory.Fixtures();
        var vm = await LoadedAsync(fix.VhdPath);
        var folder = vm.Pane.Listing.Entries.First(r => r.IsFolder);
        Assert.IsTrue(vm.Pane.Listing.Entries.All(r => r.Depth == 0), "a whole filesystem is not walked up front");

        await vm.Pane.Navigation.OpenAsync(folder);

        Assert.IsTrue(folder.IsExpanded);
        Assert.IsTrue(vm.Pane.Listing.Entries.Any(r => r.Depth == 1), "and its entries join the rows, beneath it");
        Assert.AreEqual(fix.VhdPath, vm.Pane.CurrentPath, "the pane stays at the image's root");
    }

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public async Task CollapsingAFolderTakesItsChildrenOffTheList_ButKeepsThemLoaded()
    {
        using var fix = new DiskSampleFactory.Fixtures();
        var vm = await LoadedAsync(fix.VhdPath);
        var folder = vm.Pane.Listing.Entries.First(r => r.IsFolder);
        await vm.Pane.Navigation.OpenAsync(folder);
        var expandedRows = vm.Pane.Listing.Entries.Count;
        var firstInside  = vm.Pane.Listing.Entries[vm.Pane.Listing.Entries.IndexOf(folder) + 1];

        await vm.Pane.Navigation.OpenAsync(folder);

        Assert.IsFalse(folder.IsExpanded);
        Assert.IsTrue(vm.Pane.Listing.Entries.Count < expandedRows);

        await vm.Pane.Navigation.OpenAsync(folder);
        Assert.AreSame(firstInside, vm.Pane.Listing.Entries[vm.Pane.Listing.Entries.IndexOf(folder) + 1],
                       "re-opening it puts back what it held rather than reading the directory again");
    }

    // ── Actions ───────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("vdisk-extract")]
    public async Task CancellingTheFolderPickerExtractsNothing()
    {
        using var fix = new DiskSampleFactory.Fixtures();
        var shell = Substitute.For<IShellServices>();
        shell.PickFolderAsync(Arg.Any<string>()).Returns(Task.FromResult<string?>(null));
        var vm = await LoadedAsync(fix.VhdPath, shell);

        await vm.ExtractCommand.ExecuteAsync(null);

        Assert.IsFalse(vm.StatusText.Contains("Extracted"), "backing out of the picker is not a silent extract");
    }

    [TestMethod]
    [CoversNode("vdisk-extract")]
    public async Task ExtractingWritesTheImageOutAndSaysWhereItWent()
    {
        using var fix = new DiskSampleFactory.Fixtures();
        var dest = Path.Combine(TestTemp.Root, $"vdiskout_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dest);
        var shell = Substitute.For<IShellServices>();
        shell.PickFolderAsync(Arg.Any<string>()).Returns(Task.FromResult<string?>(dest));
        try
        {
            var vm = await LoadedAsync(fix.VhdPath, shell);

            await vm.ExtractCommand.ExecuteAsync(null);

            Assert.IsTrue(Directory.EnumerateFileSystemEntries(dest).Any(), "the contents reached the folder");
            StringAssert.Contains(vm.StatusText, dest, "and the tab says where, since nothing else will");
        }
        finally { try { Directory.Delete(dest, recursive: true); } catch { } }
    }

    [TestMethod]
    [CoversNode("vdisk-status")]
    public async Task TheStatusLineIsQuietUntilSomethingHappens()
    {
        using var fix = new DiskSampleFactory.Fixtures();

        var vm = await LoadedAsync(fix.VhdPath);

        Assert.IsFalse(vm.IsBusy, "the load is done, so the tab is not still claiming to be working");
    }

    [TestMethod]
    [CoversNode("vdisk-status")]
    public async Task OpeningAFolder_LeavesTheStatusLineAsItWas()
    {
        using var fix = new DiskSampleFactory.Fixtures();
        var vm = await LoadedAsync(fix.VhdPath);
        var summary = vm.StatusText;

        await vm.Pane.Navigation.OpenAsync(vm.Pane.Listing.Entries.First(r => r.IsFolder));

        Assert.AreEqual(summary, vm.StatusText, "the read is over, so the line no longer says it is reading");
        Assert.IsFalse(vm.IsBusy);
    }
}
