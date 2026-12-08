using Nexaflow.IO.Common;
using System.ComponentModel;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Features.WindowsFileSystem.Model;
using Nexaflow.FilePane;

namespace Nexaflow.Tests.Features.WindowsFileSystem;

[TestClass]
[CoversNode("winfs-tree")]
public class FileSystemTreeNodeTests
{
    // A path that does not exist — guarantees no filesystem side-effects.
    private const string FakePath = @"Z:\DoesNotExist\";

    // ── Construction ─────────────────────────────────────────────────────────

    [TestMethod]
    public void FolderNode_NonExistentPath_NoChildren()
    {
        var node = new FilePaneTreeNode("docs", FakePath, VirtualFileSystem.Instance);

        // Non-existent path → no subdir check succeeds → no Dummy child
        Assert.AreEqual(0, node.Children.Count);
    }

    [TestMethod]
    public void FolderNode_Kind_IsFolder()
    {
        var node = new FilePaneTreeNode("docs", FakePath, VirtualFileSystem.Instance);

        Assert.AreEqual(TreeNodeKind.Folder, node.Kind);
    }

    [TestMethod]
    public void DriveNode_Kind_IsDrive()
    {
        var node = new FilePaneTreeNode("C:", @"C:\", TreeNodeKind.Drive, VirtualFileSystem.Instance);

        Assert.AreEqual(TreeNodeKind.Drive, node.Kind);
    }

    [TestMethod]
    public void DriveNode_InitialStatus_IsLoading()
    {
        var node = new FilePaneTreeNode("C:", @"C:\", TreeNodeKind.Drive, VirtualFileSystem.Instance);

        Assert.AreEqual(DriveStatus.Loading, node.DriveStatus);
    }

    [TestMethod]
    public void ThisPcNode_Kind_IsThisPc()
    {
        var node = new FilePaneTreeNode("This PC", string.Empty, TreeNodeKind.ThisPc, VirtualFileSystem.Instance);

        Assert.AreEqual(TreeNodeKind.ThisPc, node.Kind);
    }

    [TestMethod]
    public void FolderNode_NameAndFullPath_Stored()
    {
        var node = new FilePaneTreeNode("docs", FakePath, VirtualFileSystem.Instance);

        Assert.AreEqual("docs", node.Name);
        Assert.AreEqual(FakePath, node.FullPath);
    }

    // ── IsExpanded guard on drive nodes ──────────────────────────────────────

    [TestMethod]
    public void IsExpanded_DriveLoading_BlocksExpansion()
    {
        var node = new FilePaneTreeNode("C:", @"C:\", TreeNodeKind.Drive, VirtualFileSystem.Instance);
        // DriveStatus starts as Loading

        node.IsExpanded = true;

        Assert.IsFalse(node.IsExpanded);
    }

    [TestMethod]
    public void IsExpanded_DriveUnavailable_BlocksExpansion()
    {
        var node = new FilePaneTreeNode("D:", @"D:\", TreeNodeKind.Drive, VirtualFileSystem.Instance);
        node.DriveStatus = DriveStatus.Unavailable;

        node.IsExpanded = true;

        Assert.IsFalse(node.IsExpanded);
    }

    [TestMethod]
    public void IsExpanded_DriveReady_AllowsExpansion()
    {
        var node = new FilePaneTreeNode("C:", @"C:\", TreeNodeKind.Drive, VirtualFileSystem.Instance);
        node.DriveStatus = DriveStatus.Ready;

        node.IsExpanded = true;

        Assert.IsTrue(node.IsExpanded);
    }

    [TestMethod]
    public void IsExpanded_FolderNode_AllowsExpansion()
    {
        var node = new FilePaneTreeNode("docs", FakePath, VirtualFileSystem.Instance);

        node.IsExpanded = true;

        Assert.IsTrue(node.IsExpanded);
    }

    [TestMethod]
    public void IsExpanded_SetSameValue_NoChangeEvent()
    {
        var node  = new FilePaneTreeNode("docs", FakePath, VirtualFileSystem.Instance);
        var fired = new List<string?>();
        ((INotifyPropertyChanged)node).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        node.IsExpanded = false; // already false

        Assert.IsFalse(fired.Contains(nameof(FilePaneTreeNode.IsExpanded)));
    }

    // ── PropertyChanged ───────────────────────────────────────────────────────

    [TestMethod]
    public void Name_Set_FiresPropertyChanged()
    {
        var node  = new FilePaneTreeNode("old", FakePath, VirtualFileSystem.Instance);
        var fired = new List<string?>();
        ((INotifyPropertyChanged)node).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        node.Name = "new";

        CollectionAssert.Contains(fired, nameof(FilePaneTreeNode.Name));
    }

    [TestMethod]
    public void DriveStatus_Set_FiresPropertyChanged()
    {
        var node  = new FilePaneTreeNode("C:", @"C:\", TreeNodeKind.Drive, VirtualFileSystem.Instance);
        var fired = new List<string?>();
        ((INotifyPropertyChanged)node).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        node.DriveStatus = DriveStatus.Ready;

        CollectionAssert.Contains(fired, nameof(FilePaneTreeNode.DriveStatus));
    }

    [TestMethod]
    public void IsSelected_Set_FiresPropertyChanged()
    {
        var node  = new FilePaneTreeNode("docs", FakePath, VirtualFileSystem.Instance);
        var fired = new List<string?>();
        ((INotifyPropertyChanged)node).PropertyChanged += (_, e) => fired.Add(e.PropertyName);

        node.IsSelected = true;

        CollectionAssert.Contains(fired, nameof(FilePaneTreeNode.IsSelected));
    }
}
