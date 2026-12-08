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
        return vfs;
    }

    private static IAsyncEnumerable<LocationEntry> Listing(VirtualEntry[] entries)
        => entries.Select(LocationEntry.FromArchive).ToAsyncEnumerable();

    private async Task<VirtualDiskViewModel> LoadedAsync(IVirtualFileSystem? vfs = null)
    {
        var vm = new VirtualDiskViewModel(_vhd, Substitute.For<IShellServices>(), vfs ?? SeededVfs());
        await vm.WhenLoaded;
        return vm;
    }

    private static string[] Rows(VirtualDiskViewModel vm) => vm.VisibleRows.Select(r => r.InnerPath).ToArray();

    private static DiskNode Row(VirtualDiskViewModel vm, string path) => vm.VisibleRows.Single(r => r.InnerPath == path);

    // ── Right and Left ───────────────────────────────────────────────────────

    [TestMethod]
    public async Task Right_OpensTheSelectedFolder_ThenStepsIntoIt()
    {
        var vm = await LoadedAsync();
        vm.SelectedRow = Row(vm, "docs");

        await vm.ExpandSelectedCommand.ExecuteAsync(null);

        Assert.IsTrue(vm.SelectedRow!.IsExpanded, "the first Right opens the folder");
        CollectionAssert.AreEqual(new[] { "docs", "docs/img", "docs/a.txt", "docs/b.txt", "big.bin", "mid.log", "small.txt" }, Rows(vm));
        Assert.AreEqual("docs", vm.SelectedRow.InnerPath, "and leaves the selection on it");

        await vm.ExpandSelectedCommand.ExecuteAsync(null);

        Assert.AreEqual("docs/img", vm.SelectedRow!.InnerPath, "the second steps into it, onto its first entry");
    }

    [TestMethod]
    public async Task Left_StepsOutToTheFolder_ThenClosesIt()
    {
        var vm = await LoadedAsync();
        await vm.ActivateRowCommand.ExecuteAsync(Row(vm, "docs"));
        vm.SelectedRow = Row(vm, "docs/a.txt");

        vm.CollapseSelectedCommand.Execute(null);

        Assert.AreEqual("docs", vm.SelectedRow!.InnerPath, "a file has nothing to close, so Left goes up to its folder");
        Assert.IsTrue(vm.SelectedRow.IsExpanded);

        vm.CollapseSelectedCommand.Execute(null);

        Assert.IsFalse(Row(vm, "docs").IsExpanded, "and on an open folder it closes it");
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "small.txt" }, Rows(vm));
    }

    [TestMethod]
    public async Task NothingSelected_TheKeysHaveNothingToDo()
    {
        var vm = await LoadedAsync();

        Assert.IsFalse(vm.ExpandSelectedCommand.CanExecute(null));
        Assert.IsFalse(vm.CollapseSelectedCommand.CanExecute(null));
    }

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public async Task ClosingAFolderTheSelectionIsInside_HandsTheSelectionToIt()
    {
        var vm = await LoadedAsync();
        var docs = Row(vm, "docs");
        await vm.ActivateRowCommand.ExecuteAsync(docs);
        await vm.ActivateRowCommand.ExecuteAsync(Row(vm, "docs/img"));
        vm.SelectedRow = Row(vm, "docs/img/logo.png");

        await vm.ActivateRowCommand.ExecuteAsync(docs);

        Assert.AreSame(docs, vm.SelectedRow, "the row the selection was on has gone, so it goes to the folder that held it");
        CollectionAssert.AreEqual(new[] { "docs", "big.bin", "mid.log", "small.txt" }, Rows(vm),
                                  "and everything under docs leaves the list, img's rows too");
    }

    [TestMethod]
    [CoversNode("vdisk-contents-tree")]
    public async Task OpeningAndClosingAFolder_ChangesOnlyItsOwnRows()
    {
        var vm = await LoadedAsync();
        var changes = new List<NotifyCollectionChangedAction>();
        vm.VisibleRows.CollectionChanged += (_, e) => changes.Add(e.Action);

        await vm.ActivateRowCommand.ExecuteAsync(Row(vm, "docs"));
        await vm.ActivateRowCommand.ExecuteAsync(Row(vm, "docs"));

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
        await vm.ActivateRowCommand.ExecuteAsync(Row(vm, "docs"));
        var selected = vm.SelectedRow = Row(vm, "mid.log");
        var changes = new List<NotifyCollectionChangedAction>();
        vm.VisibleRows.CollectionChanged += (_, e) => changes.Add(e.Action);

        vm.SortContents("Size", ascending: false);

        CollectionAssert.AreEqual(new[] { "docs", "docs/img", "docs/b.txt", "docs/a.txt", "big.bin", "mid.log", "small.txt" }, Rows(vm),
            "largest first in each folder, folders above files, and every entry still under its own folder");
        Assert.AreSame(selected, vm.SelectedRow, "the rows move rather than being replaced, so the selection stays");
        CollectionAssert.DoesNotContain(changes, NotifyCollectionChangedAction.Reset);
    }

    [TestMethod]
    [CoversNode("vdisk-contents-order")]
    public async Task AFolderOpenedAfterwards_IsListedTheSameWay_AndNoKeyGoesBackToByName()
    {
        var vm = await LoadedAsync();
        vm.SortContents("Size", ascending: true);

        await vm.ActivateRowCommand.ExecuteAsync(Row(vm, "docs"));

        CollectionAssert.AreEqual(new[] { "docs", "docs/img", "docs/a.txt", "docs/b.txt", "small.txt", "mid.log", "big.bin" }, Rows(vm),
            "docs is read after the order was chosen, and lists in it");

        vm.SortContents(null, ascending: true);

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
