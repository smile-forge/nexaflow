using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem;
using Nexaflow.Features.WindowsFileSystem.FileActions;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using Nexaflow.FilePane;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// What keeps the browser quick to answer: a folder opened replaces the rows shown rather than emptying the list first, so
/// the list re-binds its rows instead of making new ones; and the action strip answers a selection at once, holds a run of
/// changes until it settles, and keeps the tiles it already shows.
/// <para>
/// Each test runs on one pumped thread, as the page does on its UI thread: the strip is worked out across an await and its tiles
/// laid down where it resumes, so without the pump they are changed on a pool thread while the test reads them.
/// </para>
/// </summary>
[TestClass]
[CoversNode("winfs-filelist")]
public class FileBrowserResponsivenessTests
{
    private static readonly TimeSpan Grace  = TimeSpan.FromMilliseconds(50);
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    private string _scratch = string.Empty;

    [TestInitialize]
    public void CreateScratch()
    {
        _scratch = Path.Combine(TestTemp.Root, "nexafs_quick_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_scratch, "left"));
        Directory.CreateDirectory(Path.Combine(_scratch, "next"));
        Directory.CreateDirectory(Path.Combine(_scratch, "left", "one"));
        Directory.CreateDirectory(Path.Combine(_scratch, "left", "two"));
        File.WriteAllText(Path.Combine(_scratch, "left", "a.txt"), "a");
        File.WriteAllText(Path.Combine(_scratch, "left", "b.txt"), "b");
        File.WriteAllText(Path.Combine(_scratch, "next", "c.txt"), "c");
    }

    [TestCleanup]
    public void RemoveScratch() { try { Directory.Delete(_scratch, recursive: true); } catch { } }

    /// <summary>A delay the test lets elapse when it chooses.</summary>
    private sealed class HeldTimer(TimeSpan interval, Action elapsed) : IUiTimer
    {
        public TimeSpan Interval { get; set; } = interval;
        public bool IsRunning { get; private set; }
        public void Start() => IsRunning = true;
        public void Stop() => IsRunning = false;
        public void Restart() => IsRunning = true;
        public void Dispose() => IsRunning = false;

        /// <summary>Elapses as the shell's delays do: stopped first, then told.</summary>
        public void Elapse()
        {
            IsRunning = false;
            elapsed();
        }
    }

    private readonly List<HeldTimer> _timers = [];

    private HeldTimer Timer(TimeSpan interval) => _timers.Last(t => t.Interval == interval);

    private FileSystemViewModel Browse(string folder, params Type[] folderActions) => Runtime(folderActions).Browse(folder);

    private FileBrowserRuntime Runtime(params Type[] folderActions)
    {
        var shell = Substitute.For<IShellServices>();
        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>().Returns(folderActions);
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderViewlet>().Returns(Array.Empty<Type>());
        shell.CreateUiDelay(Arg.Any<TimeSpan>(), Arg.Any<Action>(), Arg.Any<UiTimerPriority>()).Returns(c =>
        {
            var timer = new HeldTimer(c.ArgAt<TimeSpan>(0), c.ArgAt<Action>(1));
            _timers.Add(timer);
            return timer;
        });
        return new FileBrowserRuntime(shell, Substitute.For<IAIService>(), new Dictionary<Type, IFeatureConfig>(), VirtualFileSystem.Instance);
    }

    private static async Task Until(Func<bool> done, string what)
    {
        for (var i = 0; i < 400 && !done(); i++) await Task.Delay(10);
        Assert.IsTrue(done(), $"timed out waiting for {what}");
    }

    private static async Task LoadedAsync(FileSystemViewModel vm, string folder)
    {
        await vm.Browsing;
        await Until(() => !vm.Model.Listing.IsLoadingEntries && vm.CurrentPath == folder && vm.Model.Listing.Entries.Count > 0, $"{folder} to list");
    }

    // ── The folder left behind ────────────────────────────────────────────────

    [TestMethod]
    public void OpeningAFolder_ReplacesTheRowsShown_WithoutEmptyingTheListFirst() => AsyncPump.Run(async () =>
    {
        var left = Path.Combine(_scratch, "left");
        var next = Path.Combine(_scratch, "next");
        var vm = Browse(left);
        await LoadedAsync(vm, left);

        var emptied = false;
        var held    = false;
        vm.Model.Listing.Entries.CollectionChanged += (_, _) => emptied |= vm.Model.Listing.Entries.Count == 0;
        vm.Model.Listing.PropertyChanged += (_, e) => held |= e.PropertyName == nameof(FilePaneListing.HoldsPreviousFolder) && vm.Model.Listing.HoldsPreviousFolder;

        await vm.BrowseToAsync(next);
        await LoadedAsync(vm, next);

        Assert.IsTrue(held, "the rows of the folder left stood, marked as such, while the next was read");
        Assert.IsFalse(emptied, "the list never went empty between the two folders");
        Assert.IsFalse(vm.Model.Listing.HoldsPreviousFolder, "the next folder's rows replaced them");
        CollectionAssert.AreEqual(new[] { "c.txt" }, vm.Model.Listing.Entries.Select(e => e.Name).ToArray());
    });

    [TestMethod]
    public void AFolderSlowToAnswer_HasTheFolderLeftBehindTakenDown_OnceItsGraceIsUp() => AsyncPump.Run(async () =>
    {
        var left = Path.Combine(_scratch, "left");
        var next = Path.Combine(_scratch, "next");
        var vm = Browse(left);
        await LoadedAsync(vm, left);

        // The grace runs out the moment the rows are marked as left behind, before the next folder can answer.
        int? rowsWhenTakenDown = null;
        vm.Model.Listing.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(FilePaneListing.HoldsPreviousFolder) || !vm.Model.Listing.HoldsPreviousFolder) return;
            Timer(Grace).Elapse();
            rowsWhenTakenDown = vm.Model.Listing.Entries.Count;
        };

        await vm.BrowseToAsync(next);
        await LoadedAsync(vm, next);

        Assert.AreEqual(0, rowsWhenTakenDown, "past its grace the folder left behind comes down, and the list shows it is reading");
        Assert.IsFalse(vm.Model.Listing.HoldsPreviousFolder);
        CollectionAssert.AreEqual(new[] { "c.txt" }, vm.Model.Listing.Entries.Select(e => e.Name).ToArray());
    });

    [TestMethod]
    public void OpeningAFolderFromThisPc_LeavesNoPlaceStanding() => AsyncPump.Run(async () =>
    {
        // This PC's places are shown by the drive list; the file list a folder opens into must not show them.
        var left = Path.Combine(_scratch, "left");
        var vm = Runtime().ThisPcTab();
        await vm.Browsing;
        await vm.EntriesLoaded;
        Assert.IsTrue(vm.Model.Listing.Entries.Count > 0, "This PC lists its places");

        var held = false;
        vm.Model.Listing.PropertyChanged += (_, e) => held |= e.PropertyName == nameof(FilePaneListing.HoldsPreviousFolder) && vm.Model.Listing.HoldsPreviousFolder;
        await vm.BrowseToAsync(left);
        await LoadedAsync(vm, left);

        Assert.IsFalse(held);
        Assert.IsFalse(vm.Model.Listing.Entries.Any(e => e.Place is not null), "only the folder's rows are listed");
    });

    // ── The action strip ──────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("winfs-action-strip")]
    public void ASelection_IsAnsweredAtOnce_AndAChangeInsideTheRun_OnceItSettles() => AsyncPump.Run(async () =>
    {
        var left = Path.Combine(_scratch, "left");
        var vm = Browse(left, typeof(CopyPaths));
        await LoadedAsync(vm, left);
        var settle = Timer(Settle);
        if (settle.IsRunning) settle.Elapse();   // the arrival's own empty selection
        // "New" is offered for the open folder itself (an empty selection), never for a folder selected in it.
        bool OffersNew() => vm.FileActions.Any(t => t.Action is FolderActionAdapter { Inner: NewMenuAction });
        await Until(OffersNew, "the open folder's actions");

        vm.OnSelectionChanged([vm.Model.Listing.Entries.First(e => e.Name == "one")]);
        await Until(() => !OffersNew(), "the folder's actions");
        Assert.IsTrue(settle.IsRunning, "answering opened the settle window");

        // Inside the window the strip waits; it is answered once the run settles.
        vm.OnSelectionChanged([]);
        await Task.Delay(100);
        Assert.IsFalse(OffersNew(), "a change inside the run is not answered yet");

        settle.Elapse();
        await Until(OffersNew, "the strip for where the run ended");
    });

    [TestMethod]
    [CoversNode("winfs-action-strip")]
    public void MovingBetweenItemsOfferedTheSameActions_KeepsTheTilesShown() => AsyncPump.Run(async () =>
    {
        var left = Path.Combine(_scratch, "left");
        var vm = Browse(left, typeof(CopyPaths));
        await LoadedAsync(vm, left);
        var settle = Timer(Settle);
        if (settle.IsRunning) settle.Elapse();

        // One's actions are Copy path alone: the open folder's "New" has gone.
        vm.OnSelectionChanged([vm.Model.Listing.Entries.First(e => e.Name == "one")]);
        await Until(() => vm.FileActions.Count == 1 && vm.FileActions[0].Action is FolderActionAdapter { Inner: CopyPaths }, "one's actions");
        var tiles = vm.FileActions.ToList();
        settle.Elapse();

        var changes = 0;
        vm.FileActions.CollectionChanged += (_, e) => changes++;
        vm.OnSelectionChanged([vm.Model.Listing.Entries.First(e => e.Name == "two")]);
        await Task.Delay(200);

        Assert.AreEqual(0, changes, "the strip did not change: the same actions, the same tiles");
        CollectionAssert.AreEqual(tiles, vm.FileActions.ToList());
    });
}
