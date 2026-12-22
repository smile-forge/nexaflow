using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Localization;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem.Model;

/// <summary>
/// What a tab lists, with no view over it: folders before files, sorted as the reader asks and filtered to one kind, counted
/// as it fills, caught up with when the folder changes, and held back while the shell is changing it.
/// </summary>
[TestClass]
[CoversNode("winfs-filelist")]
public class FilePaneListingTests
{
    private string _scratch = string.Empty;

    [TestInitialize]
    public void CreateScratch()
    {
        _scratch = ModelHarness.Scratch();
        Directory.CreateDirectory(Path.Combine(_scratch, "zeta"));
        File.WriteAllText(Path.Combine(_scratch, "big.txt"), new string('x', 300));
        File.WriteAllText(Path.Combine(_scratch, "alpha.txt"), "a");
    }

    [TestCleanup]
    public void RemoveScratch() { try { Directory.Delete(_scratch, recursive: true); } catch { } }

    [TestMethod]
    public void AFolderIsListed_FoldersFirst_ThenByName_AndCounted() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);

        CollectionAssert.AreEqual(new[] { "zeta", "alpha.txt", "big.txt" }, model.Listing.Entries.Select(e => e.Name).ToArray());
        Assert.AreEqual(1, model.Listing.FolderCount);
        Assert.AreEqual(2, model.Listing.FileCount);
        Assert.IsFalse(model.Listing.IsLoadingEntries);
    });

    [TestMethod]
    public void SortingByAColumnTwice_TurnsItRound_AndFoldersStayFirst() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);

        model.Listing.SortBy(FilePaneSortKeys.Size);
        CollectionAssert.AreEqual(new[] { "zeta", "alpha.txt", "big.txt" }, model.Listing.Entries.Select(e => e.Name).ToArray());

        model.Listing.SortBy(FilePaneSortKeys.Size);
        Assert.IsFalse(model.Listing.SortAscending);
        CollectionAssert.AreEqual(new[] { "zeta", "big.txt", "alpha.txt" }, model.Listing.Entries.Select(e => e.Name).ToArray());
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void AHostListingFilesFirst_HasTheFilesBeforeTheFolders_EachInTheSortsOrder() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);

        model.Listing.Grouping = FilePaneGrouping.FilesFirst;
        model.Listing.SortBy(FilePaneSortKeys.Size);
        CollectionAssert.AreEqual(new[] { "alpha.txt", "big.txt", "zeta" }, model.Listing.Entries.Select(e => e.Name).ToArray());

        model.Listing.SortBy(FilePaneSortKeys.Size);
        CollectionAssert.AreEqual(new[] { "big.txt", "alpha.txt", "zeta" }, model.Listing.Entries.Select(e => e.Name).ToArray(),
                                  "turned round, the files are still first");
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void WhatThePlaceHides_IsLeftOutOfTheListAndTheTree_AndCounted_UntilThePaneShowsIt() => AsyncPump.Run(async () =>
    {
        var secret = Path.Combine(_scratch, "secret.txt");
        File.WriteAllText(secret, "s");
        File.SetAttributes(secret, FileAttributes.Hidden);
        var vault = Directory.CreateDirectory(Path.Combine(_scratch, "vault"));
        vault.Attributes |= FileAttributes.Hidden;

        var model = await ModelHarness.AtAsync(_scratch);

        CollectionAssert.AreEqual(new[] { "zeta", "alpha.txt", "big.txt" }, model.Listing.Entries.Select(e => e.Name).ToArray());
        Assert.AreEqual(1, model.Listing.HiddenFolderCount);
        Assert.AreEqual(1, model.Listing.HiddenFileCount);
        Assert.AreEqual(Str.Format("FilePane.Footer.HiddenFormat", Str.Format("FilePane.Footer.FolderCountOne", 1), 1), model.Pane.FolderCountText,
                        "the tally counts what it leaves out beside what it lists");

        var tree = new FilePaneTreeNode("scratch", _scratch, model.Pane.Source, model.Listing.Showing) { IsExpanded = true };
        for (var i = 0; i < 200 && tree.Children.All(c => c.Name != "zeta"); i++) await Task.Delay(10);
        CollectionAssert.AreEqual(new[] { "zeta" }, tree.Children.Select(c => c.Name).ToArray(), "the tree leaves the hidden folder out too");

        model.Pane.ShowsHidden = true;
        await model.Listing.EntriesLoaded;

        CollectionAssert.AreEqual(new[] { "vault", "zeta", "alpha.txt", "big.txt", "secret.txt" }, model.Listing.Entries.Select(e => e.Name).ToArray());
        Assert.AreEqual(0, model.Listing.HiddenFolderCount + model.Listing.HiddenFileCount);
    });

    [TestMethod]
    public void AFilter_LetsThroughOnlyItsKind_AndNoFilterLetsThroughEverything()
    {
        var folder = new FilePaneItem { Name = "f", IsFolder = true };
        var file   = new FilePaneItem { Name = "g" };

        var folders = FilePaneListing.FilterFor(FilePaneFilter.FoldersOnly)!;
        var files   = FilePaneListing.FilterFor(FilePaneFilter.FilesOnly)!;

        Assert.IsTrue(folders(folder));
        Assert.IsFalse(folders(file));
        Assert.IsTrue(files(file));
        Assert.IsFalse(files(folder));
        Assert.IsNull(FilePaneListing.FilterFor(FilePaneFilter.None));
    }

    [TestMethod]
    public void TogglingAFilterTwice_ShowsEverythingAgain_AndBrowsingStartsTheNextFolderClean() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);

        model.Listing.ToggleFilter(FilePaneFilter.FilesOnly);
        Assert.AreEqual(FilePaneFilter.FilesOnly, model.Listing.ActiveFilter);
        model.Listing.ToggleFilter(FilePaneFilter.FilesOnly);
        Assert.AreEqual(FilePaneFilter.None, model.Listing.ActiveFilter);

        model.Listing.ToggleFilter(FilePaneFilter.FoldersOnly);
        model.Listing.SortBy(FilePaneSortKeys.Modified);
        await model.Navigation.BrowseToAsync(Path.Combine(_scratch, "zeta"));

        Assert.AreEqual(FilePaneFilter.None, model.Listing.ActiveFilter);
        Assert.AreEqual(FilePaneSortKeys.Name, model.Listing.SortColumn);
        Assert.IsTrue(model.Listing.SortAscending);
    });

    [TestMethod]
    [CoversNode("winfs-reload-in-place")]
    public void ReadingTheFolderAgain_KeepsTheRowsItShows_AndTakesOnWhatChanged() => AsyncPump.Run(async () =>
    {
        var model = await ModelHarness.AtAsync(_scratch);
        var alpha = model.Listing.Entries.Single(e => e.Name == "alpha.txt");

        File.WriteAllText(Path.Combine(_scratch, "alpha.txt"), "a longer alpha");
        model.Listing.ReadFolder(FilePaneRead.Refresh);
        await model.Listing.EntriesLoaded;

        Assert.AreSame(alpha, model.Listing.Entries.Single(e => e.Name == "alpha.txt"), "the row the reader is looking at stays");
        Assert.AreEqual(14L, alpha.Size, "and says what the new reading says");
    });

    [TestMethod]
    public void AChangeTheShellReports_IsReadInPlace_WhileTheViewIsShown() => AsyncPump.Run(async () =>
    {
        var shell = ModelHarness.Shell();
        Action<FolderChange>? changed = null;
        shell.WatchFolder(Arg.Any<string>(), Arg.Do<Action<FolderChange>>(callback => changed = callback));

        var model = await ModelHarness.AtAsync(_scratch, shell);
        model.Listing.AttachFolderWatching();
        Assert.IsNotNull(changed, "the open folder is watched while the view is shown");

        File.WriteAllText(Path.Combine(_scratch, "new.txt"), "n");
        changed!(new FolderChange(new HashSet<string>(), Whole: true));
        await model.Listing.EntriesLoaded;

        CollectionAssert.Contains(model.Listing.Entries.Select(e => e.Name).ToArray(), "new.txt");
        Assert.AreEqual(3, model.Listing.FileCount);
    });

    [TestMethod]
    public void AFolderTheShellIsChanging_IsNotRead_AndItsClearingIsAnnounced() => AsyncPump.Run(async () =>
    {
        var shell = ModelHarness.Shell();
        shell.GetFolderBusyMessage(_scratch).Returns("Deleting…");
        var model = await ModelHarness.AtAsync(_scratch, shell);

        model.Listing.AttachBusyTracking();
        Assert.IsTrue(model.Listing.IsFolderBusy);
        Assert.AreEqual("Deleting…", model.Listing.FolderBusyMessage);

        model.Listing.ReadFolder(FilePaneRead.Refresh);
        await model.Listing.EntriesLoaded;
        Assert.AreEqual(0, model.Listing.Entries.Count, "a folder the shell is changing is not enumerated");

        var cleared = false;
        model.Listing.FolderBusyCleared += () => cleared = true;
        shell.GetFolderBusyMessage(_scratch).Returns((string?)null);
        shell.FolderBusyChanged += Raise.Event<Action>();

        Assert.IsTrue(cleared);
        Assert.IsFalse(model.Listing.IsFolderBusy);
    });

    // ── Outline ──────────────────────────────────────────────────────────────────

    /// <summary>The scratch folder as an outline: zeta holds inner (which holds deep.txt) and b.txt.</summary>
    private async Task<FileSystemModel> OutlineAsync()
    {
        Directory.CreateDirectory(Path.Combine(_scratch, "zeta", "inner"));
        File.WriteAllText(Path.Combine(_scratch, "zeta", "b.txt"), "b");
        File.WriteAllText(Path.Combine(_scratch, "zeta", "inner", "deep.txt"), "d");
        var model = await ModelHarness.AtAsync(_scratch);
        model.Pane.Layout = FilePaneLayout.Outline;
        return model;
    }

    private static string[] Shown(FileSystemModel model) =>
        [.. model.Listing.Entries.Select(e => new string(' ', e.Depth * 2) + e.Name)];

    private static FilePaneItem Row(FileSystemModel model, string name) => model.Listing.Entries.Single(e => e.Name == name);

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void AnOutline_OpensAFolderBeneathItself_ALevelDeeper_AndShutsItAgain() => AsyncPump.Run(async () =>
    {
        var model = await OutlineAsync();

        await model.Pane.ToggleOutlineCommand.ExecuteAsync(Row(model, "zeta"));
        CollectionAssert.AreEqual(new[] { "zeta", "  inner", "  b.txt", "alpha.txt", "big.txt" }, Shown(model));
        Assert.IsTrue(Row(model, "zeta").IsExpanded);
        Assert.AreEqual(_scratch, model.Pane.CurrentPath, "the outline stays at its root");

        await model.Pane.ToggleOutlineCommand.ExecuteAsync(Row(model, "zeta"));
        CollectionAssert.AreEqual(new[] { "zeta", "alpha.txt", "big.txt" }, Shown(model));
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void OpeningAFolderOfAnOutline_OpensItInPlace_RatherThanGoingThere() => AsyncPump.Run(async () =>
    {
        var model = await OutlineAsync();

        await model.Navigation.OpenAsync(Row(model, "zeta"));

        Assert.AreEqual(_scratch, model.Pane.CurrentPath);
        CollectionAssert.Contains(Shown(model), "  b.txt");
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void SortingAnOutline_SortsEachFolderAmongItsOwn_KeepingItsRowsBeneathIt() => AsyncPump.Run(async () =>
    {
        var model = await OutlineAsync();
        await model.Pane.ToggleOutlineCommand.ExecuteAsync(Row(model, "zeta"));

        model.Listing.SortBy(FilePaneSortKeys.Name);   // already by name: turned round
        CollectionAssert.AreEqual(new[] { "zeta", "  inner", "  b.txt", "big.txt", "alpha.txt" }, Shown(model),
                                  "folders first at every level, each level turned round, each folder's rows still beneath it");
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void ReadingAnOutlineAgain_OpensAgainTheFoldersThatWereOpen() => AsyncPump.Run(async () =>
    {
        var model = await OutlineAsync();
        await model.Pane.ToggleOutlineCommand.ExecuteAsync(Row(model, "zeta"));
        await model.Pane.ToggleOutlineCommand.ExecuteAsync(Row(model, "inner"));
        File.WriteAllText(Path.Combine(_scratch, "zeta", "c.txt"), "c");

        model.Navigation.Refresh();
        await model.Listing.EntriesLoaded;

        CollectionAssert.AreEqual(new[] { "zeta", "  inner", "    deep.txt", "  b.txt", "  c.txt", "alpha.txt", "big.txt" }, Shown(model));
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void RevealingAPath_OpensEveryFolderOnTheWayToIt() => AsyncPump.Run(async () =>
    {
        var model = await OutlineAsync();

        var deep = await model.Listing.RevealAsync(Path.Combine(_scratch, "zeta", "inner", "deep.txt"));

        Assert.AreEqual("deep.txt", deep?.Name);
        Assert.AreEqual(2, deep!.Depth);
        Assert.IsTrue(Row(model, "zeta").IsExpanded && Row(model, "inner").IsExpanded);
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void AFolderShutAndOpenedAgain_IsPutBackAsItWas_NotReadAgain() => AsyncPump.Run(async () =>
    {
        var model = await OutlineAsync();
        var zeta  = Row(model, "zeta");
        await model.Listing.ExpandAsync(zeta);
        await model.Listing.ExpandAsync(Row(model, "inner"));
        model.Listing.Collapse(zeta);
        File.Delete(Path.Combine(_scratch, "zeta", "b.txt"));

        await model.Listing.ExpandAsync(zeta);

        CollectionAssert.AreEqual(new[] { "zeta", "  inner", "    deep.txt", "  b.txt", "alpha.txt", "big.txt" }, Shown(model),
                                  "what it held is put back, the folder opened inside it still open; reading the place again is what reads it");
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void RightAndLeft_OpenAndGoIntoAFolder_ThenShutItAndGoOutToIt() => AsyncPump.Run(async () =>
    {
        var model = await OutlineAsync();
        var zeta  = Row(model, "zeta");

        Assert.IsNull(await model.Listing.StepInAsync(zeta), "Right on a shut folder opens it");
        Assert.IsTrue(zeta.IsExpanded);
        Assert.AreEqual("inner", (await model.Listing.StepInAsync(zeta))?.Name, "Right on an open one goes to its first row");

        Assert.AreSame(zeta, model.Listing.StepOut(Row(model, "b.txt")), "Left on a row inside goes out to its folder");
        Assert.IsNull(model.Listing.StepOut(zeta), "Left on an open folder shuts it");
        Assert.IsFalse(zeta.IsExpanded);
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void ShuttingAFolder_SaysWhichRowsAreGoingFromBeneathIt_BeforeTheyGo() => AsyncPump.Run(async () =>
    {
        var model = await OutlineAsync();
        var zeta  = Row(model, "zeta");
        await model.Listing.ExpandAsync(zeta);
        string[]? going = null;
        model.Listing.Shutting += (folder, gone) => going = [.. gone.Select(r => r.Name).Where(_ => model.Listing.Entries.Contains(gone[0]))];

        model.Listing.Collapse(zeta);

        CollectionAssert.AreEqual(new[] { "inner", "b.txt" }, going, "told while the rows are still listed, so a view can see its selection among them");
    });

    [TestMethod]
    [CoversNode("file-pane-engine")]
    public void AHostsNarrowing_HidesFoldersAsWellAsFiles()
    {
        var pane   = new FilePaneModel(Substitute.For<IFilePaneSource>(), Substitute.For<IFilePaneHost>());
        var folder = new FilePaneItem { Name = "f", IsFolder = true };
        var file   = new FilePaneItem { Name = "g" };

        pane.Narrowing = row => row == file;

        Assert.IsTrue(pane.RowFilter!(file));
        Assert.IsFalse(pane.RowFilter!(folder), "unlike the files a picker offers, a narrowing narrows folders too");
    }
}
