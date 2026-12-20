using System.Text.Json.Nodes;

using Nexaflow.Features.ProductManager.Graph.ViewModels;
using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Features.WindowsFileSystem.ViewModels;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the Graph page, over the graph of a small product of each test's own (<see cref="ProductFixture"/>): what the model
/// is told of the graph, the two tools about the view, and the whole product surface the page carries — each read answering from
/// that product, each write leaving it as asked, and those that change its shape or its source only once the user allows. The
/// product and graph tools run over the Product page, the integrity page and the Product viewlet too, which carry the same ones.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("product-ai-act")]
public class GraphViewerAgentTests
{
    private const string Circle     = "code:src/Shapes.cs#T:Circle";
    private const string CircleArea = "code:src/Shapes.cs#T:Circle/M:Area";
    private const string Draw       = "code:src/Shapes.cs#T:Painter/M:Draw";

    private static GraphViewModel ModelOf(OpenedPage page) => (GraphViewModel)page.ViewModel;

    private static string RootOf(OpenedPage page) => page.ViewModel switch
    {
        ProductViewModel product            => product.ProductRoot,
        ProductIntegrityViewModel integrity => integrity.ProductRoot,
        FileSystemViewModel files           => files.CurrentPath,
        _                                   => ModelOf(page).ProductRoot,
    };

    private static string TreeFile(OpenedPage page) => Path.Combine(RootOf(page), ".product", "tree.json");

    private static string SourceFileOf(OpenedPage page) => Path.Combine(RootOf(page), "src", "Shapes.cs");

    private static ProductNode Node(OpenedPage page, string id) => ProductFixture.Node(RootOf(page), id);

    private static void OnTheGraph(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.GraphViewer(), body);

    /// <summary>A surface carrying the product tools, over a product of its own: the Graph page, the Product page, the integrity
    /// page, and the file pane over a product folder, where the Product viewlet adds them.</summary>
    private static void On(string kind, Func<OpenedPage, Task> body) => AgentTest.OnUi(kind switch
    {
        "ProductManager"   => PageSamples.ProductPage(),
        "ProductIntegrity" => PageSamples.ProductIntegrity(),
        "ProductViewlet"   => PageSamples.ProductFolder(),
        _                  => PageSamples.GraphViewer(),
    }, body);

    /// <summary>Calls a tool that runs without asking, and gives what the model was answered.</summary>
    private static async Task<string> AnswerAsync(OpenedPage page, string tool, JsonObject? arguments = null)
    {
        var run = await page.CalledAsync(tool, arguments);
        run.AssertCalledOnce(tool);
        Assert.AreEqual(0, run.Approver.BatchRequests, $"{tool} runs without asking");
        return run.AnswerToStep(0);
    }

    /// <summary>
    /// Calls a tool the user is asked about: declined first, which must leave <paramref name="written"/> as it was, then allowed.
    /// </summary>
    private static async Task<string> AllowedAsync(OpenedPage page, string tool, JsonObject arguments, string written)
    {
        var before = File.ReadAllText(written);
        await page.CalledAsync(tool, (JsonObject)arguments.DeepClone(), approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(before, File.ReadAllText(written), $"a declined {tool} writes nothing");

        var run = await page.CalledAsync(tool, arguments);
        run.AssertCalledOnce(tool);
        Assert.AreEqual(1, run.Approver.BatchRequests, $"{tool} is put to the user first");
        return run.AnswerToStep(0);
    }

    // ── The page and its view ─────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:GraphViewer")]
    [CoversNode("product-ai-context-graph")]
    public void TheModelIsToldWhatTheGraphHolds_AndWhereItIsFocused() => OnTheGraph(async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A graph."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, $"Knowledge graph \"{Path.GetFileName(ModelOf(page).FilePath)}\"");
        StringAssert.Contains(told, ModelOf(page).Summary);
        StringAssert.Contains(told, "neighbourhood of \"Demo\"");
    });

    [TestMethod]
    [CoversNode("product-ai-context-graph")]
    public void ThePageBecomesReady_OverAGraphThatCannotBeRead() => UiTurns.OnUi(async () =>
    {
        var folder = Path.Combine(TestTemp.CreateSubdirectory("graph-broken-").FullName, ".product");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "graph.bin");
        File.WriteAllText(path, "not a graph");

        using var page = await OpenedPage.OpenAsync(new PageSample("GraphViewer", new Dictionary<string, string> { ["path"] = path }));

        StringAssert.Contains(page.Context, "failed to load", "and never reads as an empty graph");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/read_graph")]
    [CoversNode("product-ai-act-read-graph")]
    public void ReadGraph_GivesTheModelTheNeighbourhoodDrawn() => OnTheGraph(async page =>
    {
        var answer = await AnswerAsync(page, "read_graph");

        StringAssert.Contains(answer, "\"Demo\" (product:demo)");
        StringAssert.Contains(answer, $"{ModelOf(page).Nodes.Count} node(s)");
        StringAssert.Contains(answer, "Shapes (product:shapes)");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/focus_node")]
    [CoversNode("product-ai-act-focus-node")]
    public void FocusNode_ReCentresTheViewOnTheNodeNamed_AndSaysWhenNoneMatches() => OnTheGraph(async page =>
    {
        var answer = await AnswerAsync(page, "focus_node", new JsonObject { ["node"] = Circle });

        StringAssert.Contains(answer, "Circle");
        Assert.AreEqual(Circle, ModelOf(page).FocusNodeId);
        StringAssert.Contains(page.Context, "neighbourhood of \"Circle\"");

        var none = await AnswerAsync(page, "focus_node", new JsonObject { ["node"] = "no such thing" });

        StringAssert.Contains(none, "No node matches");
        Assert.AreEqual(Circle, ModelOf(page).FocusNodeId, "the view stays where it was");
    });

    // ── Reading the product ───────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_survey")]
    [AgentCovers("tool:ProductManager/product_survey")]
    [AgentCovers("tool:ProductIntegrity/product_survey")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_survey")]
    [CoversNode("product-ai-act-product-survey")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void Survey_CountsTheProduct(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "product_survey");

        StringAssert.Contains(answer, "Product 'Demo': 4 node(s), 2 leaf component(s).");
        StringAssert.Contains(answer, "faulted 1");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_zoom")]
    [AgentCovers("tool:ProductManager/product_zoom")]
    [AgentCovers("tool:ProductIntegrity/product_zoom")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_zoom")]
    [CoversNode("product-ai-act-product-zoom")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void Zoom_GivesANodeWithItsLinks(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "product_zoom", new JsonObject { ["node_id"] = "shapes-area" });

        StringAssert.Contains(answer, "How much a shape covers.");
        StringAssert.Contains(answer, "#0 [code]");
        StringAssert.Contains(answer, "Circle");
        StringAssert.Contains(answer, "tests[should]");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_needs_attention")]
    [AgentCovers("tool:ProductManager/product_needs_attention")]
    [AgentCovers("tool:ProductIntegrity/product_needs_attention")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_needs_attention")]
    [CoversNode("product-ai-act-product-needs-attention")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void NeedsAttention_NamesTheFaultedNodeAndWhy(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "product_needs_attention");

        StringAssert.Contains(answer, "shapes-drawing \"Drawing\" — Draws nothing.");
        Assert.IsFalse(answer.Contains("shapes-area"), "and no other");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_find")]
    [AgentCovers("tool:ProductManager/product_find")]
    [AgentCovers("tool:ProductIntegrity/product_find")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_find")]
    [CoversNode("product-ai-act-product-find")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void Find_GivesTheIdsOfTheNodesThatMatch(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "product_find", new JsonObject { ["term"] = "covers" });

        StringAssert.Contains(answer, "shapes-area");
        Assert.IsFalse(answer.Contains("shapes-drawing"));
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_query")]
    [AgentCovers("tool:ProductManager/product_query")]
    [AgentCovers("tool:ProductIntegrity/product_query")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_query")]
    [CoversNode("product-ai-act-product-query")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void Query_FiltersByStatusAndByAConcernNothingBacks(string kind) => On(kind, async page =>
    {
        var faulted = await AnswerAsync(page, "product_query", new JsonObject { ["status"] = "faulted" });

        StringAssert.Contains(faulted, "shapes-drawing");
        Assert.IsFalse(faulted.Contains("shapes-area"));

        var unbacked = await AnswerAsync(page, "product_query", new JsonObject { ["concern"] = "tests", ["unbacked"] = true });

        StringAssert.Contains(unbacked, "shapes-area");
        Assert.IsFalse(unbacked.Contains("shapes-drawing"));
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_tree")]
    [AgentCovers("tool:ProductManager/product_tree")]
    [AgentCovers("tool:ProductIntegrity/product_tree")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_tree")]
    [CoversNode("product-ai-act-product-tree")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void Tree_OutlinesAFeatureToTheDepthAsked(string kind) => On(kind, async page =>
    {
        var whole = await AnswerAsync(page, "product_tree", new JsonObject { ["node_id"] = "demo" });

        StringAssert.Contains(whole, "shapes-area");
        StringAssert.Contains(whole, "shapes-drawing");

        var near = await AnswerAsync(page, "product_tree", new JsonObject { ["node_id"] = "demo", ["depth"] = 1 });

        StringAssert.Contains(near, "shapes");
        Assert.IsFalse(near.Contains("shapes-area"));
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_validate")]
    [AgentCovers("tool:ProductManager/product_validate")]
    [AgentCovers("tool:ProductIntegrity/product_validate")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_validate")]
    [CoversNode("product-ai-act-product-validate")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void Validate_SaysWhichLinksStillPointAtSomething(string kind) => On(kind, async page =>
    {
        var clean = await AnswerAsync(page, "product_validate");

        File.Move(SourceFileOf(page), Path.Combine(RootOf(page), "src", "Figures.cs"));
        var broken = await AnswerAsync(page, "product_validate");

        Assert.IsFalse(clean.Contains("src/Shapes.cs"), "nothing is named while the link holds");
        StringAssert.Contains(broken, "shapes-area");
        StringAssert.Contains(broken, "src/Shapes.cs");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_lint")]
    [AgentCovers("tool:ProductManager/product_lint")]
    [AgentCovers("tool:ProductIntegrity/product_lint")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_lint")]
    [CoversNode("product-ai-act-product-lint")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void Lint_NamesTheNodeThatBreaksAModellingRule(string kind) => On(kind, async page =>
    {
        var clean = await AnswerAsync(page, "product_lint", new JsonObject { ["under"] = "shapes" });

        var store = new ProductStore(RootOf(page));
        var nodes = store.Load().Nodes;
        nodes["shapes-drawing"].Description = new string('x', 700);
        store.SaveTree(nodes);
        var broken = await AnswerAsync(page, "product_lint", new JsonObject { ["under"] = "shapes" });

        StringAssert.Contains(clean, "follows the modelling rules");
        StringAssert.Contains(broken, "shapes-drawing");
        StringAssert.Contains(broken, "700 characters of description");
    });

    // ── Writing the product ───────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_set_node_status")]
    [AgentCovers("tool:ProductManager/product_set_node_status")]
    [AgentCovers("tool:ProductIntegrity/product_set_node_status")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_set_node_status")]
    [CoversNode("product-ai-act-product-set-node-status")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void SetNodeStatus_MarksTheNodeAndTheConcernsItOwed(string kind) => On(kind, async page =>
    {
        await AnswerAsync(page, "product_set_node_status", new JsonObject { ["node_id"] = "shapes-area", ["status"] = "done" });

        Assert.AreEqual(Status.Done, Node(page, "shapes-area").Status);
        Assert.AreEqual(Status.Done, Node(page, "shapes-area").Concerns!.Single().Status);
        Assert.AreEqual(Status.Faulted, Node(page, "shapes-drawing").Status, "a sibling is left alone");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_edit_node")]
    [AgentCovers("tool:ProductManager/product_edit_node")]
    [AgentCovers("tool:ProductIntegrity/product_edit_node")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_edit_node")]
    [CoversNode("product-ai-act-product-edit-node")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void EditNode_WritesTheFieldsGiven_AndClearsAnEmptyOne(string kind) => On(kind, async page =>
    {
        await AnswerAsync(page, "product_edit_node",
                          new JsonObject { ["node_id"] = "shapes-drawing", ["description"] = "Draws a shape.", ["note"] = "" });

        Assert.AreEqual("Draws a shape.", Node(page, "shapes-drawing").Description);
        Assert.IsNull(Node(page, "shapes-drawing").Note);
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_add_node_snaplink")]
    [AgentCovers("tool:ProductManager/product_add_node_snaplink")]
    [AgentCovers("tool:ProductIntegrity/product_add_node_snaplink")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_add_node_snaplink")]
    [CoversNode("product-ai-act-product-add-node-snaplink")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void AddNodeSnaplink_LinksTheNodeToTheCode(string kind) => On(kind, async page =>
    {
        await AnswerAsync(page, "product_add_node_snaplink", new JsonObject
        {
            ["node_id"] = "shapes-drawing", ["type"] = "code", ["target"] = "src/Shapes.cs", ["detail"] = "Painter.Draw",
        });

        var link = Node(page, "shapes-drawing").Snaplinks!.Single();
        Assert.AreEqual(("code", "src/Shapes.cs", "Painter", "Draw"), (link.Type, link.Doc, link.Class, link.Method));
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_set_concern_status")]
    [AgentCovers("tool:ProductManager/product_set_concern_status")]
    [AgentCovers("tool:ProductIntegrity/product_set_concern_status")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_set_concern_status")]
    [CoversNode("product-ai-act-product-set-concern-status")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void SetConcernStatus_MarksTheConcernAlone(string kind) => On(kind, async page =>
    {
        var before = Node(page, "shapes-area").Status;

        await AnswerAsync(page, "product_set_concern_status",
                          new JsonObject { ["node_id"] = "shapes-area", ["concern"] = "tests", ["status"] = "faulted" });

        Assert.AreEqual(Status.Faulted, Node(page, "shapes-area").Concerns!.Single().Status);
        Assert.AreEqual(before, Node(page, "shapes-area").Status);
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_add_concern_snaplink")]
    [AgentCovers("tool:ProductManager/product_add_concern_snaplink")]
    [AgentCovers("tool:ProductIntegrity/product_add_concern_snaplink")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_add_concern_snaplink")]
    [AgentCovers("tool:GraphViewer/product_remove_concern_snaplink")]
    [AgentCovers("tool:ProductManager/product_remove_concern_snaplink")]
    [AgentCovers("tool:ProductIntegrity/product_remove_concern_snaplink")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_remove_concern_snaplink")]
    [CoversNode("product-ai-act-product-add-concern-snaplink")]
    [CoversNode("product-ai-act-product-remove-concern-snaplink")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void AConcernsSnaplink_IsAddedOutright_AndRemovedOnlyOnceAllowed(string kind) => On(kind, async page =>
    {
        await AnswerAsync(page, "product_add_concern_snaplink", new JsonObject
        {
            ["node_id"] = "shapes-area", ["concern"] = "tests", ["type"] = "markdown",
            ["target"] = "docs/guide.md", ["detail"] = "Guide > Shapes",
        });

        var link = Node(page, "shapes-area").Concerns!.Single().Snaplinks!.Single();
        Assert.AreEqual("docs/guide.md", link.Doc);
        CollectionAssert.AreEqual(new[] { "Guide", "Shapes" }, link.TitlePath!.ToArray());

        await AllowedAsync(page, "product_remove_concern_snaplink",
                           new JsonObject { ["node_id"] = "shapes-area", ["concern"] = "tests", ["index"] = "0" }, TreeFile(page));

        Assert.IsTrue(Node(page, "shapes-area").Concerns!.Single().Snaplinks is null or { Count: 0 });
        Assert.AreEqual(1, Node(page, "shapes-area").Snaplinks!.Count, "the node's own link stays");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_set_snaplink")]
    [AgentCovers("tool:ProductManager/product_set_snaplink")]
    [AgentCovers("tool:ProductIntegrity/product_set_snaplink")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_set_snaplink")]
    [CoversNode("product-ai-act-product-set-snaplink")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void SetSnaplink_RepointsTheLinkInPlace(string kind) => On(kind, async page =>
    {
        await AnswerAsync(page, "product_set_snaplink",
                          new JsonObject { ["node_id"] = "shapes-area", ["index"] = "0", ["method"] = "Area" });

        var link = Node(page, "shapes-area").Snaplinks!.Single();
        Assert.AreEqual(("src/Shapes.cs", "Circle", "Area"), (link.Doc, link.Class, link.Method));
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_remove_node_snaplink")]
    [AgentCovers("tool:ProductManager/product_remove_node_snaplink")]
    [AgentCovers("tool:ProductIntegrity/product_remove_node_snaplink")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_remove_node_snaplink")]
    [CoversNode("product-ai-act-product-remove-node-snaplink")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void RemoveNodeSnaplink_RemovesTheLinkNamed(string kind) => On(kind, async page =>
    {
        var answer = await AllowedAsync(page, "product_remove_node_snaplink",
                                        new JsonObject { ["node_id"] = "shapes-area", ["match"] = "Circle" }, TreeFile(page));

        StringAssert.Contains(answer, "Removed #0");
        Assert.IsTrue(Node(page, "shapes-area").Snaplinks is null or { Count: 0 });
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_add_concern")]
    [AgentCovers("tool:ProductManager/product_add_concern")]
    [AgentCovers("tool:ProductIntegrity/product_add_concern")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_add_concern")]
    [CoversNode("product-ai-act-product-add-concern")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void AddConcern_AttachesItAsOwed(string kind) => On(kind, async page =>
    {
        await AllowedAsync(page, "product_add_concern",
                           new JsonObject { ["node_id"] = "shapes-drawing", ["concern"] = "tests" }, TreeFile(page));

        var concern = Node(page, "shapes-drawing").Concerns!.Single();
        Assert.AreEqual(("tests", Status.Should), (concern.Tag, concern.Status));
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_remove_concern")]
    [AgentCovers("tool:ProductManager/product_remove_concern")]
    [AgentCovers("tool:ProductIntegrity/product_remove_concern")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_remove_concern")]
    [CoversNode("product-ai-act-product-remove-concern")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void RemoveConcern_TakesItOffTheNode(string kind) => On(kind, async page =>
    {
        await AllowedAsync(page, "product_remove_concern",
                           new JsonObject { ["node_id"] = "shapes-area", ["concern"] = "tests" }, TreeFile(page));

        Assert.IsTrue(Node(page, "shapes-area").Concerns is null or { Count: 0 });
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_add_node")]
    [AgentCovers("tool:ProductManager/product_add_node")]
    [AgentCovers("tool:ProductIntegrity/product_add_node")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_add_node")]
    [CoversNode("product-ai-act-product-add-node")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void AddNode_AddsAChild(string kind) => On(kind, async page =>
    {
        await AllowedAsync(page, "product_add_node", new JsonObject { ["parent_id"] = "shapes", ["title"] = "Volume" }, TreeFile(page));

        Assert.AreEqual("shapes", Node(page, "volume").Parent);
        CollectionAssert.Contains(Node(page, "shapes").Children, "volume");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_add_root")]
    [AgentCovers("tool:ProductIntegrity/product_add_root")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_add_root")]
    [CoversNode("product-ai-act-product-add-root")]
    [DataRow("GraphViewer")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void AddRoot_LeavesAProductThatHasATreeAlone_WithoutAsking(string kind) => On(kind, async page =>
    {
        // The first node of an empty product is made on the Product page (ProductManagerAgentTests); here the product has its tree.
        var before = File.ReadAllText(TreeFile(page));

        var answer = await AnswerAsync(page, "product_add_root", new JsonObject { ["title"] = "Another" });

        StringAssert.Contains(answer, "already has a tree");
        Assert.AreEqual(before, File.ReadAllText(TreeFile(page)));
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_move_node")]
    [AgentCovers("tool:ProductManager/product_move_node")]
    [AgentCovers("tool:ProductIntegrity/product_move_node")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_move_node")]
    [CoversNode("product-ai-act-product-move-node")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void MoveNode_GivesItAnotherParent(string kind) => On(kind, async page =>
    {
        await AllowedAsync(page, "product_move_node",
                           new JsonObject { ["node_id"] = "shapes-drawing", ["new_parent_id"] = "demo" }, TreeFile(page));

        Assert.AreEqual("demo", Node(page, "shapes-drawing").Parent);
        CollectionAssert.DoesNotContain(Node(page, "shapes").Children, "shapes-drawing");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_rename_node")]
    [AgentCovers("tool:ProductManager/product_rename_node")]
    [AgentCovers("tool:ProductIntegrity/product_rename_node")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_rename_node")]
    [CoversNode("product-ai-act-product-rename-node")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void RenameNode_ChangesTheIdWhereverItIsListed(string kind) => On(kind, async page =>
    {
        await AllowedAsync(page, "product_rename_node",
                           new JsonObject { ["node_id"] = "shapes-area", ["new_id"] = "shapes-coverage" }, TreeFile(page));

        Assert.IsFalse(ProductFixture.Has(RootOf(page), "shapes-area"));
        CollectionAssert.Contains(Node(page, "shapes").Children, "shapes-coverage");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_remove_node")]
    [AgentCovers("tool:ProductManager/product_remove_node")]
    [AgentCovers("tool:ProductIntegrity/product_remove_node")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_remove_node")]
    [CoversNode("product-ai-act-product-remove-node")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void RemoveNode_DeletesIt(string kind) => On(kind, async page =>
    {
        await AllowedAsync(page, "product_remove_node", new JsonObject { ["node_id"] = "shapes-drawing" }, TreeFile(page));

        Assert.IsFalse(ProductFixture.Has(RootOf(page), "shapes-drawing"));
        CollectionAssert.DoesNotContain(Node(page, "shapes").Children, "shapes-drawing");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_remap_snaplinks")]
    [AgentCovers("tool:ProductManager/product_remap_snaplinks")]
    [AgentCovers("tool:ProductIntegrity/product_remap_snaplinks")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_remap_snaplinks")]
    [CoversNode("product-ai-act-product-remap")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void RemapSnaplinks_FollowsAMovedFile(string kind) => On(kind, async page =>
    {
        var answer = await AllowedAsync(page, "product_remap_snaplinks",
                                        new JsonObject { ["old_path"] = "src/Shapes.cs", ["new_path"] = "src/Figures.cs" }, TreeFile(page));

        StringAssert.Contains(answer, "Rewrote 1 snaplink(s)");
        Assert.AreEqual("src/Figures.cs", Node(page, "shapes-area").Snaplinks!.Single().Doc);
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/product_doctor")]
    [AgentCovers("tool:ProductManager/product_doctor")]
    [AgentCovers("tool:ProductIntegrity/product_doctor")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/product_doctor")]
    [CoversNode("product-ai-act-product-doctor")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void Doctor_RepairsAChildThatDoesNotExist(string kind) => On(kind, async page =>
    {
        var store = new ProductStore(RootOf(page));
        var nodes = store.Load().Nodes;
        nodes["shapes"].Children.Add("ghost");
        store.SaveTree(nodes);

        var answer = await AllowedAsync(page, "product_doctor", new JsonObject { ["fix"] = true }, TreeFile(page));

        StringAssert.Contains(answer, "ghost");
        CollectionAssert.DoesNotContain(Node(page, "shapes").Children, "ghost");
    });

    // ── The knowledge graph ───────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_search")]
    [AgentCovers("tool:ProductManager/graph_search")]
    [AgentCovers("tool:ProductIntegrity/graph_search")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_search")]
    [CoversNode("product-ai-act-graph-search")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphSearch_GivesTheIdsTheOtherCallsTake(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_search", new JsonObject { ["term"] = "Circle" });

        StringAssert.Contains(answer, Circle);
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_context")]
    [AgentCovers("tool:ProductManager/graph_context")]
    [AgentCovers("tool:ProductIntegrity/graph_context")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_context")]
    [CoversNode("product-ai-act-graph-context")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphContext_GivesANodeItsSourceAndItsFeature(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_context", new JsonObject { ["node_id"] = Circle });

        StringAssert.Contains(answer, "class Circle : Shape");
        StringAssert.Contains(answer, "shapes-area");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_node")]
    [AgentCovers("tool:ProductManager/graph_node")]
    [AgentCovers("tool:ProductIntegrity/graph_node")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_node")]
    [CoversNode("product-ai-act-graph-node")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphNode_GivesEveryEdgeOfANode(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_node", new JsonObject { ["node_id"] = Circle });

        StringAssert.Contains(answer, "code:src/Shapes.cs#T:Shape");
        StringAssert.Contains(answer, CircleArea);
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_walk")]
    [AgentCovers("tool:ProductManager/graph_walk")]
    [AgentCovers("tool:ProductIntegrity/graph_walk")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_walk")]
    [CoversNode("product-ai-act-graph-walk")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphWalk_GivesWhatIsWithinThoseHops(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_walk", new JsonObject { ["node_id"] = Circle, ["hops"] = 1 });

        StringAssert.Contains(answer, CircleArea);
        Assert.IsFalse(answer.Contains("T:Forgotten"));
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_grep")]
    [AgentCovers("tool:ProductManager/graph_grep")]
    [AgentCovers("tool:ProductIntegrity/graph_grep")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_grep")]
    [CoversNode("product-ai-act-graph-grep")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphGrep_FindsTheLineAndTheMemberHoldingIt(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_grep", new JsonObject { ["pattern"] = "3\\.14159" });

        StringAssert.Contains(answer, "1 match(es)");
        StringAssert.Contains(answer, "[member] Area  (src/Shapes.cs)");
        StringAssert.Contains(answer, "public override double Area() => 3.14159 * Radius * Radius;");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_code")]
    [AgentCovers("tool:ProductManager/graph_code")]
    [AgentCovers("tool:ProductIntegrity/graph_code")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_code")]
    [CoversNode("product-ai-act-graph-code")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphCode_GivesTheDeclarationAlone(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_code", new JsonObject { ["node_id"] = CircleArea });

        StringAssert.Contains(answer, "3.14159 * Radius * Radius");
        Assert.IsFalse(answer.Contains("class Painter"));
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_stats")]
    [AgentCovers("tool:ProductManager/graph_stats")]
    [AgentCovers("tool:ProductIntegrity/graph_stats")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_stats")]
    [CoversNode("product-ai-act-graph-stats")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphStats_CountsTheGraph(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_stats");

        var graph = new ProductStore(RootOf(page)).LoadGraph()!;
        StringAssert.Contains(answer, graph.Nodes.Count.ToString());
        StringAssert.Contains(answer, "member");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_orphans")]
    [AgentCovers("tool:ProductManager/graph_orphans")]
    [AgentCovers("tool:ProductIntegrity/graph_orphans")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_orphans")]
    [CoversNode("product-ai-act-graph")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphOrphans_NamesTheTypeNothingReaches(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_orphans");

        StringAssert.Contains(answer, "Forgotten");
        Assert.IsFalse(answer.Contains("T:Circle"), "Painter constructs it");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_paths")]
    [AgentCovers("tool:ProductManager/graph_paths")]
    [AgentCovers("tool:ProductIntegrity/graph_paths")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_paths")]
    [CoversNode("product-ai-act-graph")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphPaths_GivesTheRouteBetweenTwoNodes(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_paths", new JsonObject { ["from"] = Draw, ["to"] = Circle });

        StringAssert.Contains(answer, "[member] Draw");
        StringAssert.Contains(answer, "--instantiates-->  [type] Circle");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_rank")]
    [AgentCovers("tool:ProductManager/graph_rank")]
    [AgentCovers("tool:ProductIntegrity/graph_rank")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_rank")]
    [CoversNode("product-ai-act-graph")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphRank_ListsWhatIsMostDependedOn(string kind) => On(kind, async page =>
    {
        var answer = await AnswerAsync(page, "graph_rank", new JsonObject { ["under"] = "src/", ["type"] = "type" });

        StringAssert.Contains(answer, "Circle");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_edit")]
    [AgentCovers("tool:ProductManager/graph_edit")]
    [AgentCovers("tool:ProductIntegrity/graph_edit")]
    [AgentCovers("tool:viewlet:ProductViewletViewModel/graph_edit")]
    [CoversNode("product-ai-act-graph")]
    [DataRow("GraphViewer")]
    [DataRow("ProductManager")]
    [DataRow("ProductIntegrity")]
    [DataRow("ProductViewlet")]
    public void GraphEdit_ChangesTheSourceOnlyOnceTheUserAllows(string kind) => On(kind, async page =>
    {
        await AllowedAsync(page, "graph_edit", new JsonObject
        {
            ["node_id"] = "code:src/Shapes.cs#T:Forgotten", ["op"] = "rename", ["to"] = "Remembered",
        }, SourceFileOf(page));

        StringAssert.Contains(File.ReadAllText(SourceFileOf(page)), "public class Remembered");
        Assert.IsFalse(File.ReadAllText(SourceFileOf(page)).Contains("Forgotten"));
    });

    /// <summary>Two graph pages over the product of one folder, each focused where the product starts: one the person works, one the model.</summary>
    private static async Task<(OpenedPage Hand, OpenedPage Agent)> TwoGraphsAsync(
        Nexaflow.Session.Models.WorkspaceRuntime? handRuntime = null, Nexaflow.Session.Models.WorkspaceRuntime? agentRuntime = null)
    {
        var sample = PageSamples.GraphViewer();
        var byHand  = await OpenedPage.OpenAsync(sample, handRuntime);
        var byAgent = await OpenedPage.OpenAsync(sample, agentRuntime);
        return (byHand, byAgent);
    }

    [TestMethod]
    [AgentCovers("tool:GraphViewer/set_graph_view")]
    [AgentCovers("action:ProductManager/Graph_Depth")]
    [AgentCovers("action:ProductManager/Graph_MinConfidence")]
    [CoversNode("product-ai-act-set-graph-view")]
    public void SetGraphView_LeavesTheGraphAsTheDepthAndConfidenceSlidersDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoGraphsAsync();
        using var _ = byHand;
        using var __ = byAgent;

        byHand.Slide("Graph_Depth", 1);
        byHand.Slide("Graph_MinConfidence", 0.9);
        var run = await byAgent.CalledAsync("set_graph_view", new JsonObject { ["hops"] = 1, ["min_confidence"] = 0.9 });

        run.AssertCalledOnce("set_graph_view");
        Assert.AreEqual(0, run.Approver.BatchRequests, "changing what is drawn runs without asking");
        Assert.AreEqual(1, ModelOf(byAgent).HopRadius);
        Assert.AreEqual(ModelOf(byHand).HopRadius, ModelOf(byAgent).HopRadius);
        Assert.AreEqual(ModelOf(byHand).MinConfidence, ModelOf(byAgent).MinConfidence, 1e-9);
        Assert.AreEqual(ModelOf(byHand).Nodes.Count, ModelOf(byAgent).Nodes.Count);
        Assert.AreEqual(ModelOf(byHand).Edges.Count, ModelOf(byAgent).Edges.Count);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var tooFar = await byAgent.CalledAsync("set_graph_view", new JsonObject { ["hops"] = 11 });
        StringAssert.Contains(tooFar.AnswerToStep(0), "hops is from 1 to 10");
        Assert.AreEqual(1, ModelOf(byAgent).HopRadius, "an out-of-range value changes nothing");
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/set_graph_view")]
    [AgentCovers("action:ProductManager/Graph_SegmentsToggle")]
    [AgentCovers("action:ProductManager/Graph_ShowAllSegments")]
    [AgentCovers("action:ProductManager/Graph_ToggleHyperEdges")]
    [CoversNode("product-ai-act-set-graph-view")]
    public void SetGraphView_LeavesTheSegmentsRailAsItsControlsDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoGraphsAsync();
        using var _ = byHand;
        using var __ = byAgent;
        var (hand, agent) = (ModelOf(byHand), ModelOf(byAgent));
        await byHand.SettleUntilAsync(() => hand.Communities.Count > 0, "the focus's neighbourhood is split into segments");
        Assert.AreEqual(hand.Communities.Select(c => c.Label).Order().ToArray().Length, agent.Communities.Count);

        byHand.Toggle("Graph_SegmentsToggle");
        await byAgent.CalledAsync("set_graph_view", new JsonObject { ["segments_expanded"] = false });
        Assert.IsFalse(agent.IsSegmentsRailExpanded);
        Assert.AreEqual(hand.IsSegmentsRailExpanded, agent.IsSegmentsRailExpanded);

        hand.Communities[0].IsVisible = false;
        await byAgent.CalledAsync("set_graph_view", new JsonObject { ["segment"] = agent.Communities[0].Label, ["segment_visible"] = false });
        Assert.IsFalse(agent.Communities[0].IsVisible);
        Assert.AreEqual(hand.Nodes.Count, agent.Nodes.Count, "the segment's nodes leave the drawing");

        byHand.Press("Graph_ShowAllSegments");
        await byAgent.CalledAsync("set_graph_view", new JsonObject { ["show_all_segments"] = true });
        Assert.IsTrue(agent.Communities.All(c => c.IsVisible));
        Assert.AreEqual(hand.Nodes.Count, agent.Nodes.Count);

        var unknown = await byAgent.CalledAsync("set_graph_view", new JsonObject { ["segment"] = "no such segment", ["segment_visible"] = true });
        StringAssert.Contains(unknown.AnswerToStep(0), "No segment 'no such segment'");

    // The hyperedge checkbox shows only over a graph with hyperedges, which the fixture's has none of: what it binds is set.
        hand.ShowHyperEdges = false;
        await byAgent.CalledAsync("set_graph_view", new JsonObject { ["show_hyperedges"] = false });
        Assert.IsFalse(agent.ShowHyperEdges);
        Assert.AreEqual(hand.ShowHyperEdges, agent.ShowHyperEdges);
        Assert.AreEqual(hand.HyperEdges.Count, agent.HyperEdges.Count);
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/graph_back")]
    [AgentCovers("tool:GraphViewer/reset_graph_focus")]
    [AgentCovers("action:ProductManager/Graph_Back")]
    [AgentCovers("action:ProductManager/Graph_ResetFocus")]
    [CoversNode("product-ai-act-graph-back")]
    [CoversNode("product-ai-act-reset-graph-focus")]
    public void GraphBackAndResetFocus_LeaveTheGraphAsTheBackAndRootButtonsDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoGraphsAsync();
        using var _ = byHand;
        using var __ = byAgent;
        var (hand, agent) = (ModelOf(byHand), ModelOf(byAgent));
        var root = hand.FocusNodeId;
        Assert.IsTrue(hand.SelectById(Circle));
        await byAgent.CalledAsync("focus_node", new JsonObject { ["node"] = Circle });
        var none = await byAgent.CalledAsync("graph_back");
        Assert.IsTrue(agent.FocusNodeId == Circle || none.AnswerToStep(0).Length > 0);

        byHand.Press("Graph_Back");
        var back = await byAgent.CalledAsync("graph_back");
        back.AssertCalledOnce("graph_back");
        Assert.AreEqual(root, agent.FocusNodeId);
        Assert.AreEqual(hand.FocusNodeId, agent.FocusNodeId);
        var nowhere = await byAgent.CalledAsync("graph_back");
        StringAssert.Contains(nowhere.AnswerToStep(0), "no earlier focus");

        hand.SelectById(CircleArea);
        await byAgent.CalledAsync("focus_node", new JsonObject { ["node"] = CircleArea });
        byHand.Press("Graph_ResetFocus");
        var reset = await byAgent.CalledAsync("reset_graph_focus");
        reset.AssertCalledOnce("reset_graph_focus");
        Assert.AreEqual(root, agent.FocusNodeId);
        Assert.AreEqual(hand.FocusNodeId, agent.FocusNodeId);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:GraphViewer/open_node_in_code")]
    [AgentCovers("action:ProductManager/Graph_OpenInCode")]
    [CoversNode("product-ai-act-open-node-in-code")]
    public void OpenNodeInCode_OpensTheSourceAsTheDrawersButtonDoes() => UiTurns.OnUi(async () =>
    {
        var (handRuntime, handWindow) = AgentTest.Windowed();
        var (agentRuntime, agentWindow) = AgentTest.Windowed();
        var (byHand, byAgent) = await TwoGraphsAsync(handRuntime, agentRuntime);
        using var _ = byHand;
        using var __ = byAgent;

        Assert.IsTrue(ModelOf(byHand).SelectById(Circle));
        await byAgent.CalledAsync("focus_node", new JsonObject { ["node"] = Circle });
        byHand.Press("Graph_OpenInCode");
        var run = await byAgent.CalledAsync("open_node_in_code");

        run.AssertCalledOnce("open_node_in_code");
        var (opened, byTool) = (handWindow.Tabs.Single(), agentWindow.Tabs.Single());
        Assert.AreEqual(opened.PageKind, byTool.PageKind);
        Assert.AreEqual(Path.GetFileName(opened.PageParams!["path"]), Path.GetFileName(byTool.PageParams!["path"]));
        Assert.AreEqual(opened.PageParams.GetValueOrDefault("ast"), byTool.PageParams.GetValueOrDefault("ast"));
        Assert.AreEqual("Code", byTool.PageKind);

        await byAgent.CalledAsync("focus_node", new JsonObject { ["node"] = "product:demo" });
        var none = await byAgent.CalledAsync("open_node_in_code");
        StringAssert.Contains(none.AnswerToStep(0), "no source file");
        Assert.AreEqual(1, agentWindow.Tabs.Count, "a node with no source opens nothing");
    });
}
