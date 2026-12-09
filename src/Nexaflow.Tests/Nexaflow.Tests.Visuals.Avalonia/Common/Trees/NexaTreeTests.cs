using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;

using Nexaflow.Interaction.Tree;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Trees;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Trees;

/// <summary>
/// NexaTree: a node with thousands of children costs a screenful of rows, and of UI Automation nodes; a node selected from
/// outside is scrolled to and shown selected, and stays selected while it is under a shut node; a node the reader picks
/// becomes the selection and is told as chosen, which a selection from outside never is; and UI Automation reads a tree of
/// tree items that expand and collapse.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("nexa-tree")]
public class NexaTreeTests
{
    private sealed class Node(string name, IEnumerable<Node>? children = null) : ITreeNode
    {
        private bool _isExpanded;

        public string Name { get; } = name;
        public ObservableCollection<Node> Kids { get; } = new(children ?? []);

        IReadOnlyList<ITreeNode> ITreeNode.Children => Kids;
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

    /// <summary>A root over <paramref name="count"/> children, the root open.</summary>
    private static Node Wide(int count)
        => new("root", Enumerable.Range(0, count).Select(i => new Node($"n{i:D4}", i % 100 == 0 ? new[] { new Node($"under {i}") } : null)))
        {
            IsExpanded = true,
        };

    private static NexaTree Tree(Node root) => new()
    {
        Roots = new ObservableCollection<Node> { root },
        ItemTemplate = new FuncDataTemplate<Node>((node, _) => new TextBlock { Text = node.Name }),
    };

    private static List<NexaTreeItem> RowsMade(NexaTree tree) => [.. tree.GetVisualDescendants().OfType<NexaTreeItem>()];

    private static bool OnScreen(NexaTree tree, Node node)
    {
        var view = tree.GetVisualDescendants().OfType<ScrollViewer>().First();
        return tree.ItemOf(node) is { IsEffectivelyVisible: true, Header: { } header }
            && header.TranslatePoint(default, view) is { } top && top.Y >= -0.5 && top.Y + header.Bounds.Height <= view.Viewport.Height + 0.5;
    }

    [TestMethod]
    public void AThousandsWideNode_CostsAScreenfulOfRows_AndANodeSelectedFarDown_IsScrolledTo() => AvaloniaSession.Run(() =>
    {
        var root = Wide(5000);
        var tree = Tree(root);

        Themed.Showing(tree, window =>
        {
            Assert.IsTrue(RowsMade(tree).Count < 40, $"{RowsMade(tree).Count} rows made for 5,000 nodes");

            var far = root.Kids[4321];
            tree.SelectedNode = far;
            for (var i = 0; i < 5 && !OnScreen(tree, far); i++) Themed.Settle(window);

            Assert.IsTrue(OnScreen(tree, far), "the node selected from outside is scrolled to");
            Assert.IsTrue(tree.ItemOf(far)!.IsSelected, "and shown selected");
            Assert.IsTrue(RowsMade(tree).Count < 40, "still a screenful of rows");
        }, height: 400);
    });

    [TestMethod]
    public void APick_BecomesTheSelection_AndIsToldAsChosen_WhileASelectionFromOutsideIsNot() => AvaloniaSession.Run(() =>
    {
        var root = Wide(50);
        var tree = Tree(root);
        var chosen = new List<ITreeNode>();
        tree.NodeChosen += (_, e) => chosen.Add(e.Node);

        Themed.Showing(tree, window =>
        {
            tree.SelectedNode = root.Kids[3];
            Themed.Settle(window);
            Assert.AreEqual(0, chosen.Count, "a selection from outside is no pick");

            tree.SelectedItem = tree.Rows!.RowOf(root.Kids[5]);   // as a click or an arrow key selects a row
            Themed.Settle(window);
            Assert.AreSame(root.Kids[5], tree.SelectedNode);
            CollectionAssert.AreEqual(new[] { root.Kids[5] }, chosen);
        });
    });

    [TestMethod]
    public void TheSelection_StaysWhileUnderAShutNode_AndShowsAgainWhenItOpens() => AvaloniaSession.Run(() =>
    {
        var root  = Wide(50);
        var outer = root.Kids[0];
        outer.IsExpanded = true;
        var tree  = Tree(root);
        var chosen = 0;
        tree.NodeChosen += (_, _) => chosen++;

        Themed.Showing(tree, window =>
        {
            tree.SelectedNode = outer.Kids[0];
            Themed.Settle(window);

            outer.IsExpanded = false;
            Themed.Settle(window);
            Assert.AreSame(outer.Kids[0], tree.SelectedNode, "the node stays selected with no row to show it");
            Assert.IsNull(tree.SelectedItem);

            outer.IsExpanded = true;
            Themed.Settle(window);
            Assert.AreSame(tree.Rows!.RowOf(outer.Kids[0]), tree.SelectedItem, "shown selected again");
            Assert.AreEqual(0, chosen, "none of that was a pick");
        });
    });

    [TestMethod]
    public void UiAutomation_ReadsATreeOfItemsThatExpandAndCollapse() => AvaloniaSession.Run(() =>
    {
        var root = Wide(10);
        var tree = Tree(root);

        Themed.Showing(tree, window =>
        {
            var treePeer = ControlAutomationPeer.CreatePeerForElement(tree);
            Assert.AreEqual(AutomationControlType.Tree, treePeer.GetAutomationControlType());
            static ITreeNode?[] Rows(AutomationPeer peer)
                => [.. peer.GetChildren().OfType<ControlAutomationPeer>().Select(c => c.Owner).OfType<NexaTreeItem>().Select(i => i.Node)];

            CollectionAssert.AreEqual(new ITreeNode[] { root }, Rows(treePeer), "the tree holds its root");
            var rootPeer = ControlAutomationPeer.CreatePeerForElement(tree.ItemOf(root)!);
            CollectionAssert.AreEqual(root.Kids.ToArray(), Rows(rootPeer), "and the root its children, top first, nested as the nodes are");

            var row  = tree.ItemOf(root.Kids[0])!;
            var peer = ControlAutomationPeer.CreatePeerForElement(row);
            Assert.AreEqual(AutomationControlType.TreeItem, peer.GetAutomationControlType());
            Assert.AreSame(rootPeer, peer.GetParent(), "a row is its parent row's child, not its panel's");

            var expander = peer.GetProvider<IExpandCollapseProvider>()!;
            Assert.AreEqual(ExpandCollapseState.Collapsed, expander.ExpandCollapseState);
            expander.Expand();
            Themed.Settle(window);
            Assert.IsTrue(root.Kids[0].IsExpanded, "expanding the item opens the node");
            Assert.IsNotNull(tree.ItemOf(root.Kids[0].Kids[0]), "and its child has a row");
            CollectionAssert.AreEqual(new ITreeNode[] { root.Kids[0].Kids[0] }, Rows(peer), "under it, as UI Automation reads it");

            var leaf = ControlAutomationPeer.CreatePeerForElement(tree.ItemOf(root.Kids[1])!);
            Assert.AreEqual(ExpandCollapseState.LeafNode, leaf.GetProvider<IExpandCollapseProvider>()!.ExpandCollapseState);
        });
    });

    [TestMethod]
    public void ARightPress_PicksTheRowUnderIt_SoAMenuOpenedThereActsOnIt() => AvaloniaSession.Run(() =>
    {
        var root = Wide(10);
        var tree = Tree(root);
        var chosen = new List<ITreeNode>();
        tree.NodeChosen += (_, e) => chosen.Add(e.Node);

        Themed.Showing(tree, window =>
        {
            var row = tree.ItemOf(root.Kids[4])!;
            var at  = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;

            window.MouseDown(at, MouseButton.Right);
            window.MouseUp(at, MouseButton.Right);
            Themed.Settle(window);

            Assert.AreSame(root.Kids[4], tree.SelectedNode);
            CollectionAssert.AreEqual(new[] { root.Kids[4] }, chosen);
        });
    });
}
