using System.Text.Json.Nodes;

using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Services.Initiatives.Product.Model;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the Product page, over a small product of each test's own (<see cref="ProductFixture"/>): what the model is
/// told of the node in view, the page following what a tool wrote, the search, and the buttons that write what a tool writes.
/// The product and graph tools themselves are run over this page by <see cref="GraphViewerAgentTests"/>.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("product-ai-context")]
public class ProductManagerAgentTests
{
    private static void OnUi(Func<OpenedPage, string, Task> body)
    {
        var root = ProductFixture.Create();
        AgentTest.OnUi(PageSamples.ProductPage(root), page => body(page, root));
    }

    private static ProductViewModel Model(OpenedPage page) => (ProductViewModel)page.ViewModel;

    private static void Focus(OpenedPage page, string node)
    {
        Model(page).NavigateTo(node);
        page.Settle();
    }

    [TestMethod]
    [AgentCovers("context:ProductManager")]
    [CoversNode("product-ai-context-sunburst")]
    public void TheModelIsToldTheProduct_AndTheNodeInView() => OnUi(async (page, _) =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A product."));

        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "Demo");

        var whole = page.Context;
        Focus(page, "shapes-drawing");

        Assert.AreNotEqual(whole, page.Context);
        StringAssert.Contains(page.Context, "Drawing");
    });

    [TestMethod]
    [AgentCovers("tool:ProductManager/product_set_node_status")]
    [CoversNode("product-ai-act-product-set-node-status")]
    public void ThePageFollowsWhatAToolWrote() => OnUi(async (page, _) =>
    {
        Focus(page, "shapes-drawing");

        await page.CalledAsync("product_set_node_status", new JsonObject { ["node_id"] = "shapes-drawing", ["status"] = "done" });

        await page.SettleUntilAsync(() => Model(page).DetailStatus == Status.Done, "the page still shows the status the tool replaced");
    });

    [TestMethod]
    [AgentCovers("tool:ProductManager/search_page")]
    [AgentCovers("tool:ProductManager/show_search_results")]
    [CoversNode("product-search")]
    public void ASearch_AnswersTheNamesInTheGraph_AndSaysThisPageCannotShowASubset() => OnUi(async (page, _) =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Circle"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["code:src/Shapes.cs#T:Circle"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Where is Circle?", model);

        StringAssert.Contains(run.AnswerToStep(0), "code:src/Shapes.cs#T:Circle");
        StringAssert.Contains(run.AnswerToStep(1), "cannot display");
    });

    // ── The same things, from the page's buttons ──────────────────────────────

    [TestMethod]
    [AgentCovers("action:ProductManager/Product_StatusCycle")]
    [CoversNode("product-status-rollup")]
    public void TheStatusPill_WritesAStatusTheSetToolWrites() => OnUi(async (page, root) =>
    {
        Status Area() => ProductFixture.Node(root, "shapes-area").Status;
        var before = Area();
        Focus(page, "shapes-area");

        // The pill turns Should, Shouldnt, Done; the tool writes done or faulted.
        page.Press("Product_StatusCycle");
        page.Press("Product_StatusCycle");
        var pressed = Area();
        Assert.AreNotEqual(before, pressed);
        Assert.AreEqual(Status.Done, pressed);

        await page.CalledAsync("product_set_node_status", new JsonObject { ["node_id"] = "shapes-area", ["status"] = "faulted" });
        await page.CalledAsync("product_set_node_status", new JsonObject { ["node_id"] = "shapes-area", ["status"] = pressed.ToString().ToLowerInvariant() });

        Assert.AreEqual(pressed, Area());
    });

    [TestMethod]
    [AgentCovers("action:ProductManager/Product_ConcernCycle")]
    [CoversNode("product-concerns")]
    public void AConcernsPill_WritesAStatusTheSetToolWrites() => OnUi(async (page, root) =>
    {
        Status Concern() => ProductFixture.Node(root, "shapes-area").Concerns!.Single().Status;
        var before = Concern();
        Focus(page, "shapes-area");

        page.PressOnRow("Product_ConcernCycle", _ => true);
        var pressed = Concern();
        Assert.AreNotEqual(before, pressed);

        await page.CalledAsync("product_set_concern_status",
                               new JsonObject { ["node_id"] = "shapes-area", ["concern"] = "tests", ["status"] = pressed.ToString().ToLowerInvariant() });

        Assert.AreEqual(pressed, Concern());
    });

    [TestMethod]
    [AgentCovers("action:ProductManager/Product_ConcernRemove")]
    [CoversNode("product-concerns")]
    public void AConcernsCross_TakesItOffAsTheRemoveToolDoes() => OnUi(async (page, root) =>
    {
        var other = ProductFixture.Create();
        Focus(page, "shapes-area");

        page.PressOnRow("Product_ConcernRemove", _ => true);

        using var second = await OpenedPage.OpenAsync(PageSamples.ProductPage(other));
        await second.CalledAsync("product_remove_concern", new JsonObject { ["node_id"] = "shapes-area", ["concern"] = "tests" });

        Assert.AreEqual(ProductFixture.Node(other, "shapes-area").Concerns?.Count ?? 0, ProductFixture.Node(root, "shapes-area").Concerns?.Count ?? 0);
        Assert.AreEqual(0, ProductFixture.Node(root, "shapes-area").Concerns?.Count ?? 0);
    });

    /// <summary>Two Product pages over products of the same shape: one the person works, one the model.</summary>
    private static async Task<(OpenedPage Hand, string HandRoot, OpenedPage Agent, string AgentRoot)> TwoPagesAsync()
    {
        var (handRoot, agentRoot) = (ProductFixture.Create(), ProductFixture.Create());
        var byHand  = await OpenedPage.OpenAsync(PageSamples.ProductPage(handRoot));
        var byAgent = await OpenedPage.OpenAsync(PageSamples.ProductPage(agentRoot));
        return (byHand, handRoot, byAgent, agentRoot);
    }

    [TestMethod]
    [AgentCovers("tool:ProductManager/product_take_snapshot")]
    [AgentCovers("action:ProductManager/Product_SnapshotTake")]
    [CoversNode("product-ai-act-product-take-snapshot")]
    public void TakeSnapshot_CommitsTheTreeAsTheSnapshotCardDoes_AndAsksFirst() => UiTurns.OnUi(async () =>
    {
        var (byHand, handRoot, byAgent, agentRoot) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;
        var (hand, agent) = (Model(byHand), Model(byAgent));

        hand.ShowTakeSnapshotCommand.Execute(null);
        hand.NewSnapshotVersion = "v1.0.0";
        hand.ConfirmTakeSnapshotCommand.Execute(null);

    var before = agent.Versions.ToArray();
        await byAgent.CalledAsync("product_take_snapshot", new JsonObject { ["version"] = "v1.0.0" }, approver: new RecordingApprover { BatchResult = false });
    CollectionAssert.AreEqual(before, agent.Versions.ToArray(), "a declined snapshot writes nothing");
        Assert.AreEqual("Current", agent.SelectedVersion);

        var run = await byAgent.CalledAsync("product_take_snapshot", new JsonObject { ["version"] = "v1.0.0" });
        run.AssertCalledOnce("product_take_snapshot");
        Assert.AreEqual(1, run.Approver.BatchRequests, "a snapshot is put to the user first");

        Assert.AreEqual("v1.0.0", agent.SelectedVersion);
        Assert.AreEqual(hand.SelectedVersion, agent.SelectedVersion);
        Assert.IsFalse(agent.IsEditable, "a snapshot is read-only");
        Assert.AreEqual(hand.IsEditable, agent.IsEditable);
        CollectionAssert.AreEqual(hand.Versions.ToArray(), agent.Versions.ToArray());
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var again = await byAgent.CalledAsync("product_take_snapshot", new JsonObject { ["version"] = "v1.0.0" });
        Assert.IsFalse(string.IsNullOrWhiteSpace(again.AnswerToStep(0)), "a name already taken is refused with the reason");
    });

    [TestMethod]
    [AgentCovers("tool:ProductManager/product_show_version")]
    [AgentCovers("action:ProductManager/Product_VersionMenu")]
    [CoversNode("product-ai-act-product-show-version")]
    public void ShowVersion_SwitchesTheVersionAsTheVersionMenuDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, _, byAgent, _) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;
        var (hand, agent) = (Model(byHand), Model(byAgent));
        foreach (var m in new[] { hand, agent }) { m.NewSnapshotVersion = "v2.0.0"; m.ConfirmTakeSnapshotCommand.Execute(null); }
        hand.SelectedVersion = "Current";

        var listed = await byAgent.CalledAsync("product_show_version");
        StringAssert.Contains(listed.AnswerToStep(0), "v2.0.0");

        hand.SelectedVersion = "v2.0.0";
        var run = await byAgent.CalledAsync("product_show_version", new JsonObject { ["version"] = "Current" });
        run = await byAgent.CalledAsync("product_show_version", new JsonObject { ["version"] = "v2.0.0" });

        run.AssertCalledOnce("product_show_version");
        Assert.AreEqual(0, run.Approver.BatchRequests, "switching version runs without asking");
        Assert.AreEqual(hand.SelectedVersion, agent.SelectedVersion);
        Assert.AreEqual(hand.IsEditable, agent.IsEditable);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var none = await byAgent.CalledAsync("product_show_version", new JsonObject { ["version"] = "v9" });
        StringAssert.Contains(none.AnswerToStep(0), "No version 'v9'");
        Assert.AreEqual("v2.0.0", agent.SelectedVersion, "an unknown version changes nothing");
    });

    [TestMethod]
    [AgentCovers("tool:ProductManager/product_show_node")]
    [AgentCovers("action:ProductManager/Product_AttentionRow")]
    [CoversNode("product-ai-act-product-show-node")]
    public void ShowNode_MovesThePageAsAnAttentionRowDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, _, byAgent, _) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;

        Model(byHand).NavigateToNodeCommand.Execute("shapes-drawing");
        var run = await byAgent.CalledAsync("product_show_node", new JsonObject { ["node_id"] = "shapes-drawing" });

        run.AssertCalledOnce("product_show_node");
        Assert.AreEqual(0, run.Approver.BatchRequests, "moving the page runs without asking");
        Assert.AreEqual("shapes-drawing", Model(byAgent).FocusedNodeId);
        Assert.AreEqual(Model(byHand).FocusedNodeId, Model(byAgent).FocusedNodeId);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var none = await byAgent.CalledAsync("product_show_node", new JsonObject { ["node_id"] = "nothing" });
        StringAssert.Contains(none.AnswerToStep(0), "No node 'nothing'");
        Assert.AreEqual("shapes-drawing", Model(byAgent).FocusedNodeId);
    });

    [TestMethod]
    [AgentCovers("action:ProductManager/Product_AddConcern")]
    [CoversNode("product-concerns")]
    public void AddingAConcern_WritesWhatTheAddConcernToolWrites() => UiTurns.OnUi(async () =>
    {
        var (byHand, handRoot, byAgent, agentRoot) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;
        Model(byHand).NavigateTo("shapes-drawing");
        Model(byAgent).NavigateTo("shapes-drawing");

        Model(byHand).AddConcernCommand.Execute("tests");
        await byAgent.CalledAsync("product_add_concern", new JsonObject { ["node_id"] = "shapes-drawing", ["concern"] = "tests" });

        var (hand, agent) = (ProductFixture.Node(handRoot, "shapes-drawing"), ProductFixture.Node(agentRoot, "shapes-drawing"));
        Assert.AreEqual(1, agent.Concerns?.Count ?? 0);
        CollectionAssert.AreEqual(hand.Concerns!.Select(c => (c.Tag, c.Status)).ToArray(), agent.Concerns!.Select(c => (c.Tag, c.Status)).ToArray());
    });

    [TestMethod]
    [AgentCovers("action:ProductManager/Product_SnaplinkAddUrl")]
    [CoversNode("product-snaplinks")]
    public void AddingAUrlSnaplink_WritesWhatTheAddSnaplinkToolWrites() => UiTurns.OnUi(async () =>
    {
        var (byHand, handRoot, byAgent, agentRoot) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;
        Model(byHand).NavigateTo("shapes-drawing");

        Model(byHand).EditNodeSnaplinksCommand.Execute(null);
        Model(byHand).NewSnaplinkUrl = "https://example.com/drawing";
        Model(byHand).AddConcernUrlCommand.Execute(null);
        await byAgent.CalledAsync("product_add_node_snaplink",
            new JsonObject { ["node_id"] = "shapes-drawing", ["type"] = "url", ["target"] = "https://example.com/drawing" });

        var (hand, agent) = (ProductFixture.Node(handRoot, "shapes-drawing"), ProductFixture.Node(agentRoot, "shapes-drawing"));
        Assert.AreEqual(1, agent.Snaplinks?.Count ?? 0);
        CollectionAssert.AreEqual(hand.Snaplinks!.Select(l => (l.Type, l.Target, l.Status)).ToArray(), agent.Snaplinks!.Select(l => (l.Type, l.Target, l.Status)).ToArray());
    });

    [TestMethod]
    [AgentCovers("tool:ProductManager/product_add_root")]
    [AgentCovers("action:ProductManager/Product_AddRoot")]
    [CoversNode("product-ai-act-product-add-root")]
    public void AddRoot_MakesTheFirstNodeAsTheEmptyPagesButtonDoes_WithoutAsking() => UiTurns.OnUi(async () =>
    {
        static string Empty()
        {
            var root = TestTemp.CreateSubdirectory("product-empty-").FullName;
            new Nexaflow.Services.Initiatives.Product.Services.ProductStore(root).Initialize("Empty");
            return root;
        }

        var (handRoot, agentRoot) = (Empty(), Empty());
        var shell = new DoubledShell { Types = "Demo root" };
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.ProductPageOver(handRoot, shell));
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.ProductPage(agentRoot));

        byHand.Press("Product_AddRoot");
        var run = await byAgent.CalledAsync("product_add_root", new JsonObject { ["title"] = "Demo root" });

        Assert.AreEqual(0, run.Approver.BatchRequests, "the first node of an empty product is made without asking");
        var (hand, agent) = (new Nexaflow.Services.Initiatives.Product.Services.ProductStore(handRoot).Load().Nodes,
                             new Nexaflow.Services.Initiatives.Product.Services.ProductStore(agentRoot).Load().Nodes);
        Assert.AreEqual(1, agent.Count);
        CollectionAssert.AreEqual(hand.Keys.ToArray(), agent.Keys.ToArray(), "the same id");
        var (h, a) = (hand.Values.Single(), agent.Values.Single());
        Assert.AreEqual(h.Title, a.Title);
        Assert.AreEqual(h.Status, a.Status);
        Assert.IsNull(a.Parent);
        CollectionAssert.AreEqual(h.Concerns?.Select(c => c.Tag).ToArray() ?? [], a.Concerns?.Select(c => c.Tag).ToArray() ?? [], "the same default concerns");

        var refused = await byAgent.CalledAsync("product_add_root", new JsonObject { ["title"] = "Another" });
        StringAssert.Contains(refused.AnswerToStep(0), "already has a tree");
    });

    [TestMethod]
    [AgentCovers("tool:ProductManager/product_open_snaplink")]
    [AgentCovers("action:ProductManager/Product_SnaplinkOpen")]
    [CoversNode("product-ai-act-product-open-snaplink")]
    public void OpenSnaplink_OpensWhatTheLinksArrowOpens_WithoutAsking() => UiTurns.OnUi(async () =>
    {
        var root = ProductFixture.Create();
        var (handShell, agentShell) = (new DoubledShell(), new DoubledShell());
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.ProductPageOver(root, handShell));
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.ProductPageOver(root, agentShell));
        Model(byHand).NavigateTo("shapes-area");
        Model(byAgent).NavigateTo("shapes-area");

        Model(byHand).EditNodeSnaplinksCommand.Execute(null);
        byHand.Settle();
        byHand.PressOnRow("Product_SnaplinkOpen", row => row is SnaplinkRow);
        var run = await byAgent.CalledAsync("product_open_snaplink", new JsonObject { ["node_id"] = "shapes-area", ["index"] = 0 });

        Assert.AreEqual(0, run.Approver.BatchRequests);
        Assert.AreEqual(1, handShell.Opened.Count, "the arrow opened the link's target");
        CollectionAssert.AreEqual(handShell.Opened, agentShell.Opened);
        CollectionAssert.AreEqual(handShell.OpenedWith.Single()!.OrderBy(p => p.Key).ToArray(), agentShell.OpenedWith.Single()!.OrderBy(p => p.Key).ToArray());

        var missing = await byAgent.CalledAsync("product_open_snaplink", new JsonObject { ["node_id"] = "shapes-area", ["index"] = 5 });
        StringAssert.Contains(missing.AnswerToStep(0), "No snaplink #5");
    });

    [TestMethod]
    [AgentCovers("action:ProductManager/Product_SnaplinkRemove")]
    [CoversNode("product-ai-act-product-remove-node-snaplink")]
    public void RemovingASnaplinkFromTheCard_RemovesWhatTheRemoveSnaplinkToolRemoves_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, handRoot, byAgent, agentRoot) = await TwoPagesAsync();
        using var _ = byHand;
        using var __ = byAgent;
        Model(byHand).NavigateTo("shapes-area");
        Model(byAgent).NavigateTo("shapes-area");

        // The card's rows are in a scroll viewer that is not laid out in the headless window, so the row's own command is
        // pressed through the view-model: it is what the button is bound to.
        Model(byHand).EditNodeSnaplinksCommand.Execute(null);
        var row = Model(byHand).ConcernSnaplinkRows.Single();
        row.RemoveCommand.Execute(null);
        await byAgent.AskedFirstAsync("product_remove_node_snaplink", new JsonObject { ["node_id"] = "shapes-area", ["index"] = 0 },
            () => ProductFixture.Node(agentRoot, "shapes-area").Snaplinks?.Count == 1);

        var (hand, agent) = (ProductFixture.Node(handRoot, "shapes-area"), ProductFixture.Node(agentRoot, "shapes-area"));
        Assert.AreEqual(0, hand.Snaplinks?.Count ?? 0);
        Assert.AreEqual(hand.Snaplinks?.Count ?? 0, agent.Snaplinks?.Count ?? 0);
        Assert.AreEqual(hand.Concerns?.Count, agent.Concerns?.Count, "the node's concerns are left as they were");
    });
}
