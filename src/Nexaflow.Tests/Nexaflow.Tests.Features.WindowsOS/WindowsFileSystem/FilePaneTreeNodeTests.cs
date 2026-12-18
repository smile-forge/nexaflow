using System.ComponentModel;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.FilePane;
using Nexaflow.IO.Common;
using Nexaflow.Tests.Features.WindowsFileSystem.Model;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

/// <summary>
/// A node of the browser's folder tree: home, a place home lists, or a folder — what it stands for, and a place opening only
/// once it is there.
/// </summary>
[TestClass]
[CoversNode("winfs-tree")]
public class FilePaneTreeNodeTests
{
    // A path that does not exist — guarantees no filesystem side-effects.
    private const string FakePath = @"Z:\DoesNotExist\";

    /// <summary>What the browser's panes read through, on this computer.</summary>
    private static IFilePaneSource Source()
        => new FileBrowserRuntime(ModelHarness.Shell(), Substitute.For<IAIService>(), new Dictionary<Type, IFeatureConfig>(), VirtualFileSystem.Instance).FileSystems;

    private static FilePaneTreeNode Place(string name, string path, PlaceStatus status = PlaceStatus.Reading)
        => FilePaneTreeNode.ForPlace(new FilePaneItem { Name = name, Path = path, IsFolder = true, Place = new PlaceFacts { Status = status } }, Source());

    // ── Construction ─────────────────────────────────────────────────────────

    [TestMethod]
    public void FolderNode_NonExistentPath_NoChildren()
    {
        var node = new FilePaneTreeNode("docs", FakePath, Source());

        // Non-existent path → no subdir check succeeds → no Dummy child
        Assert.AreEqual(0, node.Children.Count);
    }

    [TestMethod]
    public void FolderNode_Kind_IsFolder()
    {
        var node = new FilePaneTreeNode("docs", FakePath, Source());

        Assert.AreEqual(FilePaneNodeKind.Folder, node.Kind);
    }

    [TestMethod]
    public void PlaceNode_Kind_IsPlace_SharingTheRowHomeLists()
    {
        var row  = new FilePaneItem { Name = "C:", Path = @"C:\", IsFolder = true, Place = new PlaceFacts() };
        var node = FilePaneTreeNode.ForPlace(row, Source());

        Assert.AreEqual(FilePaneNodeKind.Place, node.Kind);
        Assert.AreSame(row, node.Item);
    }

    [TestMethod]
    public void PlaceNode_InitialStatus_IsReading()
    {
        var node = Place("C:", @"C:\");

        Assert.AreEqual(PlaceStatus.Reading, node.Item!.Place!.Status);
    }

    [TestMethod]
    public void HomeNode_Kind_IsHome()
    {
        var node = FilePaneTreeNode.ForHome(new FilePaneHome("This PC", string.Empty), Source());

        Assert.AreEqual(FilePaneNodeKind.Home, node.Kind);
    }

    [TestMethod]
    public void FolderNode_NameAndPath_Stored()
    {
        var node = new FilePaneTreeNode("docs", FakePath, Source());

        Assert.AreEqual("docs", node.Name);
        Assert.AreEqual(FakePath, node.Path);
    }

    // ── IsExpanded guard on place nodes ──────────────────────────────────────

    [TestMethod]
    public void IsExpanded_PlaceReading_BlocksExpansion()
    {
        var node = Place("C:", @"C:\");

        node.IsExpanded = true;

        Assert.IsFalse(node.IsExpanded);
    }

    [TestMethod]
    public void IsExpanded_PlaceUnavailable_BlocksExpansion()
    {
        var node = Place("D:", @"D:\", PlaceStatus.Unavailable);

        node.IsExpanded = true;

        Assert.IsFalse(node.IsExpanded);
    }

    [TestMethod]
    public void IsExpanded_PlaceReady_AllowsExpansion()
    {
        var node = Place("C:", @"C:\");
        node.Item!.Place!.Status = PlaceStatus.Ready;

        node.IsExpanded = true;

        Assert.IsTrue(node.IsExpanded);
    }

    [TestMethod]
    public void IsExpanded_FolderNode_AllowsExpansion()
    {
        var node = new FilePaneTreeNode("docs", FakePath, Source());

        node.IsExpanded = true;

        Assert.IsTrue(node.IsExpanded);
    }

    [TestMethod]
    public void IsExpanded_SetSameValue_NoChangeEvent()
    {
        var node  = new FilePaneTreeNode("docs", FakePath, Source());
        var fired = new List<string?>();
        ((INotifyPropertyChanged)node).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        node.IsExpanded = false; // already false

        Assert.IsFalse(fired.Contains(nameof(FilePaneTreeNode.IsExpanded)));
    }

    [TestMethod]
    public void APlaceGetsItsExpander_OnlyOnceItIsReadyAndHoldsFolders()
    {
        var node  = Place("C:", @"C:\");
        var facts = node.Item!.Place!;

        facts.HasChildren = true;
        Assert.AreEqual(0, node.Children.Count, "a place still answering offers nothing to open");

        facts.Status = PlaceStatus.Ready;
        Assert.AreEqual(1, node.Children.Count, "ready and holding folders, it can be opened");
    }

    [TestMethod]
    public void AStoppedPlace_OffersItsExpander_AndOpens_SinceOpeningItStartsIt()
    {
        var node  = Place("Ubuntu", "::wsl-ubuntu");
        var facts = node.Item!.Place!;

        facts.HasChildren = true;
        facts.Status      = PlaceStatus.Stopped;
        Assert.AreEqual(1, node.Children.Count, "a distro WSL has not started can still be opened");

        node.IsExpanded = true;
        Assert.IsTrue(node.IsExpanded);
    }

    // ── PropertyChanged ───────────────────────────────────────────────────────

    [TestMethod]
    public void Name_Set_FiresPropertyChanged()
    {
        var node  = new FilePaneTreeNode("old", FakePath, Source());
        var fired = new List<string?>();
        ((INotifyPropertyChanged)node).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        node.Name = "new";

        CollectionAssert.Contains(fired, nameof(FilePaneTreeNode.Name));
    }

    [TestMethod]
    public void APlacesStatusSettled_IsSaid_OnTheFactsTheNodeShows()
    {
        var node  = Place("C:", @"C:\");
        var fired = new List<string?>();
        node.Item!.Place!.PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        node.Item.Place.Status = PlaceStatus.Ready;

        CollectionAssert.Contains(fired, nameof(PlaceFacts.Status));
    }

    [TestMethod]
    public void APlaceRenamedByItsOwner_RenamesItsNode()
    {
        var node = Place("C:", @"C:\");

        node.Item!.Name = "Windows (C:)";

        Assert.AreEqual("Windows (C:)", node.Name);
    }
}
