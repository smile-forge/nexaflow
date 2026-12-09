using Nexaflow.IO.Common;
using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Features.WindowsFileSystem.FileSystems;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// The open folder kept up to date while its view is on screen: watched through the shell, listed again in place when the
/// shell says it changed, re-aimed when the reader moves to another folder, let go when the view goes, and caught up on
/// what changed meanwhile when it comes back. Each runs on one thread, as the page does on its UI thread: the pane applies what the
/// shell tells it from there, never beside a reader of its rows.
/// </summary>
[TestClass]
[CoversNode("winfs-folder-watch")]
public class FolderWatchTests
{
    private string _scratch = string.Empty;
    private IShellServices _shell = null!;
    private readonly List<(string Path, Action<FolderChange> OnChanged, IDisposable Handle)> _watches = [];

    [TestInitialize]
    public void Setup()
    {
        _scratch = TestTemp.CreateSubdirectory("folderwatch-").FullName;
        Directory.CreateDirectory(Path.Combine(_scratch, "sub"));
        File.WriteAllText(Path.Combine(_scratch, "first.txt"), "x");

        _shell = Substitute.For<IShellServices>();
        _shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        _shell.DiscoverImplementations<IFolderAction>().Returns(Array.Empty<Type>());
        _shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        _shell.DiscoverImplementations<IFolderViewlet>().Returns(Array.Empty<Type>());
        _shell.WatchFolder(Arg.Any<string>(), Arg.Any<Action<FolderChange>>()).Returns(call =>
        {
            var handle = Substitute.For<IDisposable>();
            _watches.Add((call.ArgAt<string>(0), call.ArgAt<Action<FolderChange>>(1), handle));
            return handle;
        });
    }

    [TestCleanup]
    public void Cleanup()
    {
        try { Directory.Delete(_scratch, recursive: true); } catch (IOException) { }
    }

    [TestMethod]
    public void TheOpenFolderIsWatched_OnlyWhileItsViewIsLoaded() => AsyncPump.Run(async () =>
    {
        var vm = await OpenAsync();
        Assert.AreEqual(0, _watches.Count, "nothing is watched before the view is on screen");

        Show(vm);
        Assert.AreEqual(_scratch, _watches.Single().Path);

        Hide(vm);
        _watches.Single().Handle.Received(1).Dispose();
    });

    [TestMethod]
    public void AFileTheShellTellsOf_IsListed_WithoutARefresh() => AsyncPump.Run(async () =>
    {
        var vm = await OpenAsync();
        Show(vm);

        var made = Path.Combine(_scratch, "made.txt");
        File.WriteAllText(made, "x");
        _watches.Single().OnChanged(new FolderChange(new HashSet<string> { made }, Whole: false));

        await UntilAsync(() => vm.Model.Listing.Entries.Any(entry => entry.Name == "made.txt"));
        Assert.IsTrue(vm.Model.Listing.Entries.Any(entry => entry.Name == "first.txt"), "what was there stays");
    });

    [TestMethod]
    public void MovingToAnotherFolder_WatchesThatOne_AndLetsTheLastGo() => AsyncPump.Run(async () =>
    {
        var vm = await OpenAsync();
        Show(vm);

        var sub = Path.Combine(_scratch, "sub");
        await vm.BrowseToAsync(sub);

        Assert.AreEqual(2, _watches.Count);
        _watches[0].Handle.Received(1).Dispose();
        Assert.AreEqual(sub, _watches[1].Path);
    });

    [TestMethod]
    public void ComingBack_CatchesUpOnWhatChangedWhileAway() => AsyncPump.Run(async () =>
    {
        var vm = await OpenAsync();
        Show(vm);
        Hide(vm);

        File.WriteAllText(Path.Combine(_scratch, "meanwhile.txt"), "x");
        Show(vm);

        await UntilAsync(() => vm.Model.Listing.Entries.Any(entry => entry.Name == "meanwhile.txt"));
    });

    [TestMethod]
    public void OutsideASyncedFolder_ThereIsNoStatusColumn() => AsyncPump.Run(async () =>
    {
        var vm = await OpenAsync();

        Assert.AreEqual(0, vm.Model.Location.Folder!.Fields.Count);
        Assert.IsTrue(vm.Model.Listing.Entries.All(entry => !entry.Facets.ContainsKey(WindowsFileSystemProvider.CloudField)));
    });

    private async Task<FileSystemViewModel> OpenAsync()
    {
        var vm = new FileBrowserRuntime(_shell, Substitute.For<IAIService>(), new Dictionary<Type, IFeatureConfig>(), VirtualFileSystem.Instance).Browse(_scratch);
        await UntilAsync(() => !vm.Model.Listing.IsLoadingEntries && vm.Model.Listing.Entries.Count > 0);
        return vm;
    }

    /// <summary>The view put on screen: it attaches the tab to the shell and shows the pane, which watches its place.</summary>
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

    private static async Task UntilAsync(Func<bool> done)
    {
        for (int i = 0; i < 400 && !done(); i++) await Task.Delay(25);
        Assert.IsTrue(done(), "the folder did not settle");
    }
}
