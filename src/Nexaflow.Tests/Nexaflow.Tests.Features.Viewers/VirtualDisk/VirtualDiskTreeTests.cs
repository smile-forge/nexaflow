using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.VirtualDisk.Models;
using Nexaflow.Features.VirtualDisk.ViewModels;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.VirtualDisk;

/// <summary>
/// The contents tree as the keyboard and the column headers work it: Right opens a folder and then steps into it, Left closes it
/// and then steps out; a folder opened or closed changes only its own rows, so the list keeps its place; and a column orders each
/// folder's entries within it.
/// <para>
/// The image is a real VHD — its metadata has to be genuine for the tab to read its contents at all — while the contents come from
/// a stubbed file system, so sizes and names are what each test says rather than what FAT decides to store.
/// </para>
/// </summary>
[TestClass]
[CoversNode("vdisk-tree-keys")]
public class VirtualDiskTreeTests
{
    private string _dir = string.Empty;
    private string _vhd = string.Empty;

    //  <image root>
    //    ├─ docs/
    //    │    ├─ b.txt (20)
    //    │    ├─ a.txt (5)
    //    │    └─ img/
    //    │         └─ logo.png (7)
    //    ├─ mid.log (100)
    //    ├─ big.bin (300)
    //    └─ small.txt (10)
    [TestInitialize]
    public void Setup()
    {
        _dir = Path.Combine(TestTemp.Root, "nexa-dtree-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _vhd = DiskSampleFactory.CreateFatVhd(_dir);
    }

    [TestCleanup]
    public void Teardown()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static VirtualEntry Dir(string name)              => new(name, true, 0, 0, new DateTime(2026, 1, 1));
    private static VirtualEntry File(string name, long size)  => new(name, false, size, size, new DateTime(2026, 1, 1));

    private IVirtualFileSystem SeededVfs()
    {
        var folders = new Dictionary<string, VirtualEntry[]>
        {
            [_vhd]                                   = [Dir("docs"), File("mid.log", 100), File("big.bin", 300), File("small.txt", 10)],
            [Path.Combine(_vhd, "docs")]             = [File("b.txt", 20), File("a.txt", 5), Dir("img")],
            [Path.Combine(_vhd, "docs", "img")]      = [File("logo.png", 7)],
        };

        var vfs = Substitute.For<IVirtualFileSystem>();
        var image = LocationEntry.FromFileSystemInfo(new FileInfo(_vhd));
        vfs.GetEntryAsync(_vhd, Arg.Any<CancellationToken>()).Returns(_ => new ValueTask<LocationEntry?>(image));
        vfs.OpenReadAsync(_vhd, Arg.Any<ReadIntent>(), Arg.Any<CancellationToken>())
           .Returns(_ => new ValueTask<Stream>(System.IO.File.OpenRead(_vhd)));
        vfs.EnumerateAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ => Listing([]));
        foreach (var (folder, entries) in folders)
            vfs.EnumerateAsync(folder, Arg.Any<CancellationToken>()).Returns(_ => Listing(entries));
            // Each is a folder the page's pane opens, the image's own root among them.
            PaneShells.AnswersAsFolders(vfs, folders.Keys);
        return vfs;
    }

    private static IAsyncEnumerable<LocationEntry> Listing(VirtualEntry[] entries)
        => entries.Select(LocationEntry.FromArchive).ToAsyncEnumerable();

    private async Task<VirtualDiskViewModel> LoadedAsync(IVirtualFileSystem? vfs = null)
    {
        vfs ??= SeededVfs();
        var vm = new VirtualDiskViewModel(_vhd, PaneShells.Over(vfs), vfs);
        await vm.WhenLoaded;
        return vm;
    }

    private string[] Rows(VirtualDiskViewModel vm) => PaneShells.InnerPaths(vm.Pane, _vhd);

    private FilePaneItem Row(VirtualDiskViewModel vm, string path) => PaneShells.Row(vm.Pane, _vhd, path);

    // ── Right and Left ───────────────────────────────────────────────────────

    [TestMethod]
    public async Task Right_OpensTheSelectedFolder_ThenStepsIntoIt()
    {
        var vm = await LoadedAsync();
        var docs = Row(vm, "docs");

        Assert.IsNull(await vm.Pane.Listing.StepInAsync(docs), "the first Right opens the folder, and leaves the selection on it");
        Assert.IsTrue(docs.IsExpanded);
        CollectionAssert.AreEqual(new[] { "docs", "docs/img", "docs/a.txt", "docs/b.txt", "big.bin", "mid.log", "small.txt" }, Rows(vm));

        Assert.AreSame(Row(vm, "docs/img"), await vm.Pane.Listing.StepInAsync(docs), "the second steps into it, onto its first entry");
    }

    [TestMethod]
    public async Task Left_StepsOutToTheFolder_ThenClosesIt()
    {
        var vm = await LoadedAsync();
        var docs = Row(vm, "docs");
        await vm.Pane.Navigation.OpenAsync(docs);

        Assert.AreSame(docs, vm.Pane.Listing.StepOut(Row(vm, "docs/a.txt")), "a file has nothing to close, so Left goes up to its folder");
        Assert.IsTrue(docs.IsExpanded);

        Assert.IsNull(vm.Pane.Listing.StepOut(docs), "and on an open folder it closes it");
        Assert.IsFalse(docs.IsExpanded);
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "small.txt" }, Rows(vm));
    }

    [TestMethod]
    public async Task Left_OnARowAtTheTop_HasNowhereToGo()
    {
        var vm = await LoadedAsync();

        Assert.IsNull(vm.Pane.Listing.StepOut(Row(vm, "big.bin")), "the image's own root is no folder to step out to");
        Assert.IsNull(await vm.Pane.Listing.StepInAsync(Row(vm, "big.bin")), "and a file has nothing to open");
    }

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public async Task ClosingAFolder_TakesEverythingUnderIt_AndSaysSoFirst()
    {
        var vm = await LoadedAsync();
        var docs = Row(vm, "docs");
        await vm.Pane.Navigation.OpenAsync(docs);
        await vm.Pane.Navigation.OpenAsync(Row(vm, "docs/img"));
        var logo = Row(vm, "docs/img/logo.png");
        IReadOnlyList<FilePaneItem> going = [];
        vm.Pane.Listing.Shutting += (_, gone) => going = gone;

        await vm.Pane.Navigation.OpenAsync(docs);

        CollectionAssert.Contains(going.ToList(), logo, "told before the rows go, so a view whose selection is on one hands it to docs");
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "small.txt" }, Rows(vm),
                                  "and everything under docs leaves the list, img's rows too");
    }

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public async Task OpeningAndClosingAFolder_ChangesOnlyItsOwnRows()
    {
        var vm = await LoadedAsync();
        var changes = new List<NotifyCollectionChangedAction>();
        vm.Pane.Listing.Entries.CollectionChanged += (_, e) => changes.Add(e.Action);

        await vm.Pane.Navigation.OpenAsync(Row(vm, "docs"));
        await vm.Pane.Navigation.OpenAsync(Row(vm, "docs"));

        Assert.IsTrue(changes.Count > 0);
        CollectionAssert.DoesNotContain(changes, NotifyCollectionChangedAction.Reset,
            "rows are inserted under the folder and removed again, never the list replaced — so it keeps its place and selection");
    }

    // ── Ordering by a column ─────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("vdisk-contents-order")]
    public async Task AColumn_OrdersEveryFoldersEntries_WithinTheirFolder()
    {
        var vm = await LoadedAsync();
        await vm.Pane.Navigation.OpenAsync(Row(vm, "docs"));
        var selected = Row(vm, "mid.log");
        var changes = new List<NotifyCollectionChangedAction>();
        vm.Pane.Listing.Entries.CollectionChanged += (_, e) => changes.Add(e.Action);

        vm.Pane.Listing.SortBy(FilePaneSortKeys.Size);
        vm.Pane.Listing.SortBy(FilePaneSortKeys.Size);   // the second click turns it round: largest first

        CollectionAssert.AreEqual(new[] { "docs", "docs/img", "docs/b.txt", "docs/a.txt", "big.bin", "mid.log", "small.txt" }, Rows(vm),
            "largest first in each folder, folders above files, and every entry still under its own folder");
        Assert.AreSame(selected, Row(vm, "mid.log"), "the rows move rather than being replaced, so a selection on one stays");
        CollectionAssert.DoesNotContain(changes, NotifyCollectionChangedAction.Reset);
    }

    [TestMethod]
    [CoversNode("vdisk-contents-order")]
    public async Task AFolderOpenedAfterwards_IsListedTheSameWay_AndByNameAgainPutsItBack()
    {
        var vm = await LoadedAsync();
        vm.Pane.Listing.SortBy(FilePaneSortKeys.Size);

        await vm.Pane.Navigation.OpenAsync(Row(vm, "docs"));

        CollectionAssert.AreEqual(new[] { "docs", "docs/img", "docs/a.txt", "docs/b.txt", "small.txt", "mid.log", "big.bin" }, Rows(vm),
            "docs is read after the order was chosen, and lists in it");

        vm.Pane.Listing.SortBy(FilePaneSortKeys.Name);

        CollectionAssert.AreEqual(new[] { "docs", "docs/img", "docs/a.txt", "docs/b.txt", "big.bin", "mid.log", "small.txt" }, Rows(vm));
    }

    // ── What the AI tools refuse ─────────────────────────────────────────────

    [TestMethod]
    [CoversNode("virtual-disk-viewer-ai-act-read-file")]
    public async Task ReadFile_RefusesAFileTooLargeToReadInline_WithItsSize()
    {
        var vfs = SeededVfs();
        var huge = Path.Combine(_vhd, "huge.log");
        vfs.ExistsAsync(huge, Arg.Any<CancellationToken>()).Returns(new ValueTask<bool>(true));
        vfs.IsDirectoryAsync(huge, Arg.Any<CancellationToken>()).Returns(new ValueTask<bool>(false));
        vfs.GetEntryAsync(huge, Arg.Any<CancellationToken>())
           .Returns(new ValueTask<LocationEntry?>(LocationEntry.FromArchive(File("huge.log", DiskToolAnswers.MaxFileReadBytes + 1))));
        var vm = await LoadedAsync(vfs);

        var read = await vm.GetClientTools().Single(t => t.Name == "read_file")
                           .InvokeAsync(new JsonObject { ["path"] = "huge.log" }, default);

        Assert.IsTrue(read.IsError);
        StringAssert.Contains(read.ModelText, "too large");
        _ = vfs.DidNotReceive().ReadAllBytesAsync(huge, Arg.Any<CancellationToken>());
    }
}
