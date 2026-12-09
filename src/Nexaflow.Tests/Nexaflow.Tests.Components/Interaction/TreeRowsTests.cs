using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Runtime.CompilerServices;

using Nexaflow.Interaction.Tree;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Interaction;

/// <summary>
/// A tree as the rows it draws (<see cref="TreeRows"/>): every node whose parents are open, top to bottom, at its depth — a
/// node opened or shut, or one that comes or goes under an open node, changes them in one notification at its place; a
/// placeholder child is no row; Right and Left open and step in, shut and step out.
/// </summary>
[TestClass]
[CoversNode("nexa-tree")]
public class TreeRowsTests
{
    private sealed class Node(string name, params Node[] children) : ITreeNode
    {
        private bool _isExpanded;

        public string Name { get; } = name;
        public bool Placeholder { get; init; }
        private bool _shown = true;

        /// <summary>Whether a filter lets it in.</summary>
        public bool Shown
        {
            get => _shown;
            set
            {
                _shown = value;
                Changed(nameof(ITreeNode.IsShown));
            }
        }

        bool ITreeNode.IsShown => _shown;
        public ObservableCollection<Node> Kids { get; } = new(children);

        IReadOnlyList<ITreeNode> ITreeNode.Children => Kids;
        bool ITreeNode.IsPlaceholder => Placeholder;
        public bool HasChildren => Kids.Count > 0;

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (_isExpanded == value) return;
                _isExpanded = value;
                Changed();
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
        public override string ToString() => Name;
    }

    private static Node Open(Node node)
    {
        node.IsExpanded = true;
        return node;
    }

    /// <summary>The rows, each its node's name indented a space per level.</summary>
    private static string[] Drawn(TreeRows rows) => [.. rows.Rows.Select(r => r.ToString())];

    private static List<NotifyCollectionChangedEventArgs> Heard(TreeRows rows)
    {
        var heard = new List<NotifyCollectionChangedEventArgs>();
        ((INotifyCollectionChanged)rows.Rows).CollectionChanged += (_, e) => heard.Add(e);
        return heard;
    }

    // root ─ a
    //      ─ b ─ b1
    //          ─ b2 ─ deep
    //      ─ c
    private static (ObservableCollection<Node> Roots, Node B, Node B2) Sample()
    {
        var b2 = Open(new Node("b2", new Node("deep")));
        var b  = Open(new Node("b", new Node("b1"), b2));
        return ([Open(new Node("root", new Node("a"), b, new Node("c")))], b, b2);
    }

    [TestMethod]
    public void TheRows_AreTheOpenNodes_TopToBottom_EachAtItsDepth()
    {
        var (roots, b, _) = Sample();
        var rows = new TreeRows(roots);

        CollectionAssert.AreEqual(new[] { "root", " a", " b", "  b1", "  b2", "   deep", " c" }, Drawn(rows));
        Assert.AreSame(rows.RowOf(b), rows.RowOf(b.Kids[0])!.Parent);
    }

    [TestMethod]
    public void ShuttingANode_TakesItsOpenSubtreeOut_InOneChange_AndOpeningIt_PutsItBack()
    {
        var (roots, b, _) = Sample();
        var rows  = new TreeRows(roots);
        var heard = Heard(rows);

        b.IsExpanded = false;

        CollectionAssert.AreEqual(new[] { "root", " a", " b", " c" }, Drawn(rows));
        Assert.AreEqual(1, heard.Count, "one change for the whole subtree");
        Assert.AreEqual(NotifyCollectionChangedAction.Remove, heard[0].Action);
        Assert.AreEqual(3, heard[0].OldItems!.Count);
        Assert.IsNull(rows.RowOf(b.Kids[0]), "a node under a shut one has no row");

        heard.Clear();
        b.IsExpanded = true;

        CollectionAssert.AreEqual(new[] { "root", " a", " b", "  b1", "  b2", "   deep", " c" }, Drawn(rows), "b2 is still open");
        Assert.AreEqual(1, heard.Count);
        Assert.AreEqual(NotifyCollectionChangedAction.Add, heard[0].Action);
        Assert.AreEqual(3, heard[0].NewStartingIndex);
    }

    [TestMethod]
    public void ANodeThatComesOrGoes_UnderAnOpenNode_IsPutInOrTakenOutAtItsPlace_WithItsOpenSubtree()
    {
        var (roots, b, b2) = Sample();
        var rows = new TreeRows(roots);

        b.Kids.Insert(1, new Node("b15"));
        CollectionAssert.AreEqual(new[] { "root", " a", " b", "  b1", "  b15", "  b2", "   deep", " c" }, Drawn(rows));

        b.Kids.Add(new Node("b3"));
        CollectionAssert.AreEqual(new[] { "root", " a", " b", "  b1", "  b15", "  b2", "   deep", "  b3", " c" }, Drawn(rows),
                                  "after the open subtree of the node before it");

        b.Kids.Remove(b2);
        CollectionAssert.AreEqual(new[] { "root", " a", " b", "  b1", "  b15", "  b3", " c" }, Drawn(rows));
        Assert.IsNull(rows.RowOf(b2));
    }

    [TestMethod]
    public void ChildrenReadAtLast_ReplaceThePlaceholder_WhichIsNoRow()
    {
        var folder = Open(new Node("folder", new Node("…") { Placeholder = true }));
        var rows   = new TreeRows([folder]);
        CollectionAssert.AreEqual(new[] { "folder" }, Drawn(rows), "the placeholder only says there is something to open");

        folder.Kids.Clear();
        foreach (var name in new[] { "x", "y" }) folder.Kids.Add(new Node(name));

        CollectionAssert.AreEqual(new[] { "folder", " x", " y" }, Drawn(rows));
    }

    [TestMethod]
    public void NewRoots_StartTheRowsOver()
    {
        var (roots, _, _) = Sample();
        var rows = new TreeRows(roots);

        roots.Clear();
        roots.Add(new Node("elsewhere"));

        CollectionAssert.AreEqual(new[] { "elsewhere" }, Drawn(rows));
    }

    [TestMethod]
    public void RightAndLeft_OpenAndStepIn_ThenShutAndStepOut()
    {
        var b    = new Node("b", new Node("b1"));
        var a    = new Node("a");
        var rows = new TreeRows([Open(new Node("root", a, b))]);
        var bRow = rows.RowOf(b)!;

        Assert.IsNull(rows.ExpandOrDescend(bRow), "a shut node opens rather than moving");
        Assert.IsTrue(b.IsExpanded);
        Assert.AreSame(b.Kids[0], rows.ExpandOrDescend(bRow)!.Node, "an open node moves to its first child");

        var b1Row = rows.RowOf(b.Kids[0])!;
        Assert.AreSame(bRow, rows.CollapseOrAscend(b1Row), "a node with nothing open under it moves out to its parent");
        Assert.IsNull(rows.CollapseOrAscend(bRow), "an open node shuts rather than moving");
        Assert.IsFalse(b.IsExpanded);
        Assert.IsNull(rows.ExpandOrDescend(rows.RowOf(a)!), "a node with no children goes nowhere");
    }

    [TestMethod]
    public void ANodeAFilterLeavesOut_HasNoRow_NorAnythingUnderIt_AndComesBackAtItsPlace()
    {
        var (roots, b, _) = Sample();
        var rows  = new TreeRows(roots);
        var heard = Heard(rows);

        b.Shown = false;
        CollectionAssert.AreEqual(new[] { "root", " a", " c" }, Drawn(rows));
        Assert.IsNull(rows.RowOf(b));

        b.Shown = true;
        CollectionAssert.AreEqual(new[] { "root", " a", " b", "  b1", "  b2", "   deep", " c" }, Drawn(rows), "with its open subtree");
        Assert.AreEqual(2, heard.Count, "one change each way");
    }

    [TestMethod]
    public void AChildLeftOutBeforeItsParentOpened_IsLetBackInAtItsPlace_AndARootToo()
    {
        var b1   = new Node("b1") { Shown = false };
        var b    = new Node("b", b1, new Node("b2"));
        var late = new Node("late") { Shown = false };
        var rows = new TreeRows(new ObservableCollection<Node> { late, Open(new Node("root", b)) });

        b.IsExpanded = true;
        CollectionAssert.AreEqual(new[] { "root", " b", "  b2" }, Drawn(rows));

        b1.Shown = true;
        CollectionAssert.AreEqual(new[] { "root", " b", "  b1", "  b2" }, Drawn(rows), "before the sibling it comes before");

        late.Shown = true;
        CollectionAssert.AreEqual(new[] { "late", "root", " b", "  b1", "  b2" }, Drawn(rows), "a root, before the root after it");
    }
}
