using Nexaflow.IO.Common;
using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Viewlets;
using Nexaflow.Features.Images.FileActions;
using Nexaflow.Features.WindowsFileSystem.Services;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// Covers <see cref="FileActionManager.FilterFolderActions"/> with the image folder actions, which
/// exercise the <c>ContainsFileGlobs</c> + <c>MinimumFileGlobMatchPercentage</c> (30%) content check.
/// </summary>
[TestClass]
[CoversNode("winfs-action-strip")]
public class FolderActionMatchingTests
{
    // ── Setup ─────────────────────────────────────────────────────────────

    private static FileActionManager ManagerWithImageActions()
    {
        var shell = Substitute.For<IShellServices>();
        var ai    = Substitute.For<IAIService>();

        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>()
             .Returns([typeof(SlideshowFolderAction), typeof(AlbumFolderAction)]);
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderViewlet>().Returns(Array.Empty<Type>());

        var registry = new FileBrowserRuntime(shell, ai, new Dictionary<Type, IFeatureConfig>(), VirtualFileSystem.Instance).Registry;
        return new FileActionManager(registry);
    }

    private static string MakeFolder(int images, int others)
    {
        var dir = Path.Combine(TestTemp.Root, "nexaflow-imgtest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        for (int i = 0; i < images; i++) File.WriteAllText(Path.Combine(dir, $"img{i}.png"), "x");
        for (int i = 0; i < others; i++) File.WriteAllText(Path.Combine(dir, $"doc{i}.txt"), "x");
        return dir;
    }

    private static IReadOnlyList<string> MatchedActions(string dir)
    {
        var manager = ManagerWithImageActions();
        var selected = new List<FilePaneItem>
        {
            new() { Name = Path.GetFileName(dir), Path = dir, IsFolder = true },
        };
        var canPerform = manager.SnapshotCanPerform().Folder;
        return manager.FilterFolderActions(selected, canPerform)
                      .Select(a => a.DisplayName)
                      .ToList();
    }

    // Empty selection = the currently-open folder; gated by currentFolderPath.
    private static IReadOnlyList<string> MatchedActionsForOpenFolder(string? dir)
    {
        var manager = ManagerWithImageActions();
        var canPerform = manager.SnapshotCanPerform().Folder;
        return manager.FilterFolderActions([], canPerform, dir)
                      .Select(a => a.DisplayName)
                      .ToList();
    }

    // ── Tests ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void AtThreshold_30Percent_ShowsSlideshowAndAlbum()
    {
        var dir = MakeFolder(images: 3, others: 7);   // 3/10 = 30%
        try
        {
            var actions = MatchedActions(dir);
            CollectionAssert.AreEquivalent(new[] { "Slideshow", "Album" }, actions.ToArray());
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void BelowThreshold_20Percent_ShowsNeither()
    {
        var dir = MakeFolder(images: 2, others: 8);   // 2/10 = 20%
        try
        {
            Assert.AreEqual(0, MatchedActions(dir).Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void AllImages_ShowsActions()
    {
        var dir = MakeFolder(images: 4, others: 0);
        try
        {
            Assert.AreEqual(2, MatchedActions(dir).Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void EmptyFolder_ShowsNeither()
    {
        var dir = MakeFolder(images: 0, others: 0);
        try
        {
            Assert.AreEqual(0, MatchedActions(dir).Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    // ── Current open folder (no selection) ────────────────────────────────

    [TestMethod]
    public void OpenFolder_AtThreshold_ShowsActions()
    {
        var dir = MakeFolder(images: 3, others: 7);   // 30%
        try
        {
            CollectionAssert.AreEquivalent(new[] { "Slideshow", "Album" },
                                           MatchedActionsForOpenFolder(dir).ToArray());
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void OpenFolder_BelowThreshold_ShowsNeither()
    {
        var dir = MakeFolder(images: 2, others: 8);   // 20%
        try
        {
            Assert.AreEqual(0, MatchedActionsForOpenFolder(dir).Count);
        }
        finally { Directory.Delete(dir, true); }
    }

    [TestMethod]
    public void OpenFolder_NoPath_ShowsNeither()
    {
        // This-PC / no current folder: a constrained action can't be verified, so it stays hidden.
        Assert.AreEqual(0, MatchedActionsForOpenFolder(null).Count);
    }

    [TestMethod]
    public void OpenFolder_IsPutToTheActionsOwnFolderGate()
    {
        // A WSL distro's "Shell here" gates itself by path; with nothing selected the open folder answers that gate,
        // so the action is not offered on a Windows folder it cannot reach.
        var shell = Substitute.For<IShellServices>();
        shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderAction>().Returns([typeof(OnlyOnGatedFolders)]);
        shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
        shell.DiscoverImplementations<IFolderViewlet>().Returns(Array.Empty<Type>());
        var manager = new FileActionManager(new FileBrowserRuntime(shell, Substitute.For<IAIService>(),
            new Dictionary<Type, IFeatureConfig>(), VirtualFileSystem.Instance).Registry);
        var canPerform = manager.SnapshotCanPerform().Folder;

        Assert.AreEqual(1, manager.FilterFolderActions([], canPerform, @"C:\gated").Count);
        Assert.AreEqual(0, manager.FilterFolderActions([], canPerform, @"C:\Windows").Count);
        Assert.AreEqual(0, manager.FilterFolderActions([], canPerform, null).Count);
    }

    /// <summary>A root action that applies only to a folder named "gated".</summary>
    public sealed class OnlyOnGatedFolders : IFolderAction, ICacheable
    {
        public bool    IsDestructive         => false;
        public bool    SupportsMultipleFiles => false;
        public Nexaflow.Icons.IconRef Icon   => Nexaflow.Icons.IconRef.Emoji("🐧");
        public string  DisplayName           => "Gated";
        public bool    RequiresRefresh       => false;
        public bool    CanPerformAction      => true;
        public bool    AppliesToRoot         => true;
        public bool    AppliesToDrives       => true;
        public bool    AppliesToFolder(string folderPath) => Path.GetFileName(folderPath) == "gated";
        public Task<bool> PerformActionAsync(string folderPath, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> PerformActionAsync(IEnumerable<string> folderPaths, CancellationToken ct = default) => Task.FromResult(true);
    }

    [TestMethod]
    public void ContainsFileGlobs_MatchesInsideAVirtualPath_NotJustRealFolders()
    {
        // A folder action's content check must go through the VFS for a virtual folder (a mounted disk image
        // or archive) — else "As DICOM" (and every ContainsFileGlobs action) never appears inside a .zip/.iso.
        Nexaflow.IO.Common.VirtualFileSystem.Instance.RegisterHandler(new Nexaflow.Features.Compressed.Handlers.ZipArchiveHandler());

        var tmp = Path.Combine(TestTemp.Root, "nexaflow-vfolder-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var zip = Nexaflow.Tests.Features.Dicom.DicomTestFiles.WriteZip(tmp, "study.zip", instanceCount: 2);

            var shell = Substitute.For<IShellServices>();
            var ai = Substitute.For<IAIService>();
            shell.DiscoverImplementations<IFileAction>().Returns(Array.Empty<Type>());
            shell.DiscoverImplementations<IFolderAction>().Returns([typeof(Nexaflow.Features.Dicom.FileActions.DicomFolderAction)]);
            shell.DiscoverImplementations<IFileCreateAction>().Returns(Array.Empty<Type>());
            shell.DiscoverImplementations<IFolderViewlet>().Returns(Array.Empty<Type>());
            var manager = new FileActionManager(new FileBrowserRuntime(shell, ai, new Dictionary<Type, IFeatureConfig>(), VirtualFileSystem.Instance).Registry);

            // Selecting the .zip (browsed as a container) — its entries include .dcm files, so "As DICOM" applies.
            var selected = new List<FilePaneItem> { new() { Name = "study.zip", Path = zip, IsFolder = true } };
            var names = manager.FilterFolderActions(selected, manager.SnapshotCanPerform().Folder)
                               .Select(a => a.DisplayName).ToList();

            CollectionAssert.Contains(names, "As DICOM", "the DICOM folder action must match a virtual folder's contents");
        }
        finally { Directory.Delete(tmp, true); }
    }
}
