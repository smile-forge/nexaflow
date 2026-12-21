using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.WindowsFileSystem;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Features.Infrastructure;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// The viewlets a folder offers, once the folder is read again where it stands: one it has come to match is offered without leaving and
/// coming back, and one in use is kept while it still matches.
/// </summary>
[TestClass]
[CoversNode("winfs-viewlet-host")]
public class ViewletRematchTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void CreateFolder()
    {
        _folder = Path.Combine(TestTemp.Root, "nexafs_rematch_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "notes.txt"), "notes");
    }

    [TestCleanup]
    public void RemoveFolder() { try { Directory.Delete(_folder, recursive: true); } catch { } }

    /// <summary>A viewlet for a folder holding a <c>.marked</c> folder, as the product's is for one holding <c>.product</c>.</summary>
    private sealed class MarkedViewlet : IFolderViewlet
    {
        public string DisplayName => "Marked";
        public bool AppliesToDrives => false;
        public string[]? ContainsFolderGlobs => [".marked"];
        public object CreateViewModel(string folderPath, IViewletController controller) => new object();
    }

    private static FileSystemViewModel Browse(string folder)
    {
        var shell = Substitute.For<IShellServices>();
        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderViewlet>().Returns([typeof(MarkedViewlet)]);
        return new FileBrowserRuntime(shell, Substitute.For<IAIService>(), new Dictionary<Type, IFeatureConfig>(), VirtualFileSystem.Instance).Browse(folder);
    }

    private static async Task Until(Func<bool> done, string what)
    {
        for (var i = 0; i < 400 && !done(); i++) await Task.Delay(10);
        Assert.IsTrue(done(), $"timed out waiting for {what}");
    }

    private static async Task ReadAgainAsync(FileSystemViewModel vm, Func<bool> listed, string what)
    {
        vm.Model.Navigation.Refresh();
        await Until(() => !vm.Model.Listing.IsLoadingEntries && listed(), what);
    }

    private static bool Lists(FileSystemViewModel vm, string name) => vm.Model.Listing.Entries.Any(entry => entry.Name == name);

    [TestMethod]
    public void AFolderThatComesToHoldWhatAViewletLooksFor_OffersIt_WhenReadAgain() => AsyncPump.Run(async () =>
    {
        var vm = Browse(_folder);
        await vm.Browsing;
        await Until(() => !vm.Model.Listing.IsLoadingEntries && Lists(vm, "notes.txt"), "the folder to list");
        Assert.AreEqual(0, vm.Viewlets.Active.Count, "nothing marks the folder yet");

        Directory.CreateDirectory(Path.Combine(_folder, ".marked"));
        await ReadAgainAsync(vm, () => Lists(vm, ".marked"), "the folder read again");

        Assert.AreEqual("Marked", vm.Viewlets.Active.Single().DisplayName);
    });

    [TestMethod]
    public void AViewletInUse_IsKept_WhenTheFolderReadAgainStillMatches() => AsyncPump.Run(async () =>
    {
        Directory.CreateDirectory(Path.Combine(_folder, ".marked"));
        var vm = Browse(_folder);
        await vm.Browsing;
        await Until(() => !vm.Model.Listing.IsLoadingEntries && vm.Viewlets.Active.Count == 1, "the viewlet to be offered");
        var inUse = vm.Viewlets.Active[0];

        File.WriteAllText(Path.Combine(_folder, "more.txt"), "more");
        await ReadAgainAsync(vm, () => Lists(vm, "more.txt"), "the folder read again");

        Assert.AreSame(inUse, vm.Viewlets.Active.Single(), "a file coming took nothing down");
    });
}
