using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Layout;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Layout;

/// <summary>A row deep in a tree, under a folder just opened, is made and brought into view from the trail that names it.</summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class VirtualTreeScrollTests
{
    private sealed record Node(string Name, params Node[] Children)
    {
        public override string ToString() => Name;
    }

    private static TreeView Tree(Node[] roots) => new()
    {
        Width = 200, Height = 100, ItemsSource = roots,
        ItemTemplate = new FuncTreeDataTemplate<Node>(
            (node, _) => new TextBlock { Text = node.Name, Height = 20 }, node => node.Children),
    };

    [TestMethod]
    public void TheRowAtTheEndOfTheTrail_IsMadeAndReturned() => AvaloniaSession.Run(() =>
    {
        var deep = new Node("deep");
        var folder = new Node("folder", [.. Enumerable.Range(0, 30).Select(i => new Node($"file {i}")), deep]);
        Node[] roots = [new("first"), folder];
        var tree = Tree(roots);

        Themed.Showing(tree, _ =>
        {
            ((TreeViewItem)tree.ContainerFromIndex(1)!).IsExpanded = true;

            var row = VirtualTreeScroll.BringIntoView(tree, [folder, deep]);

            Assert.IsNotNull(row);
            Assert.AreSame(deep, row.DataContext);
        });
    });

    [TestMethod]
    public void ATrailThatIsWrong_FindsNothing() => AvaloniaSession.Run(() =>
    {
        Node[] roots = [new("first"), new("second")];
        var tree = Tree(roots);

        Themed.Showing(tree, _ => Assert.IsNull(VirtualTreeScroll.BringIntoView(tree, [new Node("elsewhere")])));
    });
}
