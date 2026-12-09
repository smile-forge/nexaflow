using System.IO;
using System.Linq;
using Nexaflow.Features.ProductManager.Graph.Model;
using Nexaflow.Features.ProductManager.Model;
using Nexaflow.Services.Initiatives.Graph.Model;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.ProductManager;

/// <summary>
/// The Product Manager's model, with no page over it: the product as the Product page edits it (new nodes carry the default
/// concerns and a unique id, a parent is inserted in place, a subtree goes whole, a snapshot is read-only and a version name
/// is checked before anything is written, the page knows its own save from somebody else's), the sunburst's arcs, and the
/// graph indexed for walking it.
/// </summary>
[TestClass]
public class ProductModelTests
{
    private string _root = string.Empty;

    [TestInitialize]
    public void Setup()
    {
        _root = Path.Combine(TestTemp.Root, $"pmmodel_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_root);
        var store = new ProductStore(_root);
        store.Initialize("Model");
        store.SaveProduct(new ProductDocument
        {
            Product = "Model",
            Concerns = [new ConcernDef { Name = "tests", IsDefault = true }, new ConcernDef { Name = "docs" }],
        });
        store.SaveTree(new Dictionary<string, ProductNode>
        {
            ["a"] = new() { Title = "Alpha", Status = Status.Should, Children = ["a1"] },
            ["a1"] = new() { Title = "Alpha one", Status = Status.Done, Parent = "a" },
        });
    }

    [TestCleanup]
    public void Teardown() { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); }

    private ProductEditing Open()
    {
        var product = new ProductEditing(new ProductStore(_root), new ProductGit(_root), _root);
        product.Load(ProductStore.CurrentVersion);
        return product;
    }

    [TestMethod]
    [CoversNode("product-node-menu")]
    public void ANewNode_CarriesTheDefaultConcerns_AndAnIdOfItsOwn()
    {
        var product = Open();

        var top = product.AddNode(ProductEditing.RootSentinel, "Beta!");
        var first = product.AddNode("a", "Beta");

        Assert.AreEqual("beta", top);
        Assert.AreEqual("beta-2", first, "a title already taken gets the next free id");
        Assert.IsNull(product.Node("beta")!.Parent, "the product sentinel means top level");
        CollectionAssert.AreEqual(new[] { "tests" }, product.Node(first)!.Concerns!.Select(c => c.Tag).ToArray());
        CollectionAssert.Contains(new ProductStore(_root).Load().Nodes["a"].Children, first, "saved as it was made");
    }

    [TestMethod]
    [CoversNode("product-node-menu")]
    public void InsertingAParent_PutsItWhereTheNodeWas_AndDeletingTakesTheWholeSubtree()
    {
        var product = Open();

        var wrapper = product.InsertParentAbove("a1", "Group")!;
        Assert.AreEqual(wrapper, product.Node("a")!.Children.Single(), "the parent stands where its child stood");
        Assert.AreEqual(wrapper, product.Node("a1")!.Parent);

        Assert.IsTrue(product.DeleteSubtree("a"));
        Assert.AreEqual(0, new ProductStore(_root).Load().Nodes.Count, "everything under it went with it");
    }

    [TestMethod]
    [CoversNode("product-detail-pane")]
    public void ThePagesOwnSave_IsKnownFromSomebodyElses()
    {
        var product = Open();
        product.Rename("a", "Alpha renamed");
        Assert.IsTrue(product.IsOwnWrite());

        var elsewhere = new ProductStore(_root);
        var tree = elsewhere.Load().Nodes;
        tree["a"].Title = "Renamed elsewhere";
        elsewhere.SaveTree(tree);
        Assert.IsFalse(product.IsOwnWrite());
    }

    [TestMethod]
    [CoversNode("product-version-bar")]
    public void ASnapshot_NeedsAName_IsReadOnly_AndAGoneOneFallsBackToCurrent()
    {
        var product = Open();

        Assert.IsFalse(product.TakeSnapshot("  ", DateTime.Now).Taken);
        Assert.IsFalse(product.TakeSnapshot("current", DateTime.Now).Taken, "Current names the live tree, not a snapshot");

        var taken = product.TakeSnapshot("1.0", new DateTime(2026, 12, 1));
        Assert.IsTrue(taken.Taken, taken.Error);
        CollectionAssert.Contains(product.Versions().ToArray(), "1.0");

        product.Load("1.0");
        Assert.IsFalse(product.IsEditable);
        Assert.IsNull(product.AddNode(null, "Nope"), "a snapshot is frozen");

        product.DeleteSnapshot("1.0");
        product.Load("1.0");
        Assert.AreEqual(ProductStore.CurrentVersion, product.Version, "a snapshot that went shows Current instead");
    }

    [TestMethod]
    [CoversNode("sunburst-view")]
    public void TheSunburst_ShadesBranchesAndLeaves_AndWeighsByLeaves()
    {
        var product = Open();
        product.AddNode(null, "Beta");

        var centre = ProductSunburst.Build(product.State, product.ProductName, null)!;

        Assert.IsTrue(centre.Shade.IsCentre);
        Assert.AreEqual(2, centre.Children.Count);
        var alpha = centre.Children.Single(c => c.Id == "a");
        Assert.IsFalse(alpha.Shade.IsLeaf, "a node with children is a branch");
        Assert.IsTrue(alpha.Children.Single().Shade.IsLeaf);
        Assert.AreEqual(alpha.Shade.Ramp, alpha.Children.Single().Shade.Ramp, "a branch's children keep its place on the ramp");
        Assert.AreNotEqual(alpha.Shade.Ramp, centre.Children.Single(c => c.Id == "beta").Shade.Ramp, "siblings spread across it");
        Assert.AreEqual(Status.Done, alpha.Children.Single().Status);

        Assert.IsNull(ProductSunburst.Build(product.State, "Model", "gone"), "a focus no longer there has no sunburst");
    }

    [TestMethod]
    [CoversNode("graph-realise")]
    public void TheGraphIndex_OpensOnTheBiggestTree_WalksByHops_AndCapsKeepingTheFocus()
    {
        var graph = new KnowledgeGraph();
        graph.Nodes.Add(new GraphNode { Id = "product:small", Type = NodeType.Product, Label = "Small" });
        graph.Nodes.Add(new GraphNode { Id = "product:big", Type = NodeType.Product, Label = "Big", Community = 1 });
        graph.Nodes.Add(new GraphNode { Id = "product:big/a", Type = NodeType.Product, Label = "A", Community = 1 });
        graph.Nodes.Add(new GraphNode { Id = "product:big/b", Type = NodeType.Product, Label = "B", Community = 2 });
        graph.Nodes.Add(new GraphNode { Id = "file:x.cs", Type = NodeType.File, Label = "x.cs", Community = 2 });
        graph.Edges.Add(new GraphEdge { Source = "product:big", Target = "product:big/a", Relationship = EdgeRelationship.Contains });
        graph.Edges.Add(new GraphEdge { Source = "product:big", Target = "product:big/b", Relationship = EdgeRelationship.Contains });
        graph.Edges.Add(new GraphEdge { Source = "product:big/b", Target = "file:x.cs", Relationship = EdgeRelationship.References });

        var index = GraphIndex.Of(graph);

        Assert.AreEqual("product:big", index.PickRoot()!.Id, "the root with the most beneath it");
        var near = index.Within("product:big", 1);
        CollectionAssert.AreEquivalent(new[] { "product:big", "product:big/a", "product:big/b" }, near.Keys.ToArray());
        Assert.AreEqual(2, index.Within("product:big", 2)["file:x.cs"]);

        var groups = index.Communities(index.Within("product:big", 2));
        Assert.AreEqual("Big", groups.Single(g => g.Id == 1).Label, "a community is named by its node nearest the focus");
        Assert.AreEqual(2, groups.Single(g => g.Id == 2).Count);

        var shown = index.Shown(index.Within("product:big", 2), "product:big", new HashSet<int> { 1 }, cap: 2, out var overflow);
        Assert.IsTrue(shown.Contains("product:big"), "the focus is kept, its community hidden or not");
        Assert.IsFalse(shown.Contains("product:big/a"), "a hidden community's node is left out");
        Assert.AreEqual(1, overflow, "and what the cap left out is counted");
    }
}
