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
}
