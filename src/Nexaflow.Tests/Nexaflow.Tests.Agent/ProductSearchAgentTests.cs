using System.Text.Json.Nodes;

using Nexaflow.Features.ProductManager.ViewModels;
using Nexaflow.Localization;

namespace Nexaflow.Tests.Agent;

/// <summary>The agent on the graph search results, over a small product of each test's own (<see cref="ProductFixture"/>).</summary>
[TestClass]
[DoNotParallelize]
[CoversNode("product-search-passes")]
public class ProductSearchAgentTests
{
    private const string Circle = "code:src/Shapes.cs#T:Circle";

    private static void OnUi(Func<OpenedPage, Task> body, string query = "Circle") =>
        AgentTest.OnUi(PageSamples.ProductResults(query: query), body);

    private static ProductSearchViewModel Model(OpenedPage page) => (ProductSearchViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:ProductSearch")]
    public void TheModelIsToldWhatWasSearchedAndWhatItFound() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What matched?", ModelPlays.Answering("Circle."));

        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "\"Circle\"");
        Assert.IsTrue(Model(page).Results.Count > 0, "the query the page opened with had run before the page was ready");
    });

    [TestMethod]
    [AgentCovers("context:ProductSearch")]
    public void OpenedWithNoQuery_ThePageIsReady_AndSaysNothingWasSearched() => OnUi(page =>
    {
        StringAssert.Contains(page.Context, "nothing has been searched");
        return Task.CompletedTask;
    }, query: "");

    [TestMethod]
    [AgentCovers("tool:ProductSearch/search_page")]
    [CoversNode("product-search-passes")]
    public void ASearchOverAProductWithNoGraph_SaysThereIsNone()
    {
        var root = TestTemp.CreateSubdirectory("agent-product-").FullName;
        AgentTest.OnUi(PageSamples.ProductResults(root), async page =>
        {
            var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Circle" });

            StringAssert.Contains(run.AnswerToStep(0), Str.Get("ProductManager.Search.Outcome.NoGraph"));
        });
    }

    [TestMethod]
    [AgentCovers("tool:ProductSearch/search_page")]
    [AgentCovers("tool:ProductSearch/show_search_results")]
    [CoversNode("product-search-passes")]
    public void ASearch_KeepsOnlyTheRowsChosen() => OnUi(async page =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Circle"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", new JsonObject { ["ids"] = new JsonArray(Circle) }.ToJsonString()),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Keep the class.", model);

        StringAssert.Contains(run.AnswerToStep(0), Circle);
        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        Assert.IsTrue(Model(page).Results.Count > 0);
        Assert.IsTrue(Model(page).Results.All(row => row.NodeId == Circle));
    });

    [TestMethod]
    [AgentCovers("action:ProductManager/ProductSearch_Run")]
    [CoversNode("product-search-passes")]
    public void TheSearchButton_ListsWhatTheSearchToolAnswers() => OnUi(async page =>
    {
        Model(page).Query = "Painter";
        page.Settle();
        page.Press("ProductSearch_Run");
        await page.SettleUntilAsync(() => !Model(page).IsSearching && Model(page).Results.Any(row => row.NodeId.Contains("Painter")),
                                    "the button never searched");
        var listed = Model(page).Results.Select(row => row.NodeId).Distinct().ToList();

        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Painter", ["max"] = 500 });

        foreach (var id in listed) StringAssert.Contains(run.AnswerToStep(0), id);
    });

    [TestMethod]
    [AgentCovers("tool:ProductSearch/open_search_result")]
    [AgentCovers("action:ProductManager/ProductSearch_OpenRow")]
    [CoversNode("product-ai-act-open-search-result")]
    public void OpenSearchResult_OpensWhatTheRowsOpenButtonOpens_WithoutAsking() => UiTurns.OnUi(async () =>
    {
        var root = ProductFixture.Create();
        var (handShell, agentShell) = (new DoubledShell(), new DoubledShell());
        // A product node opens as a tab of the Product page; a result that is a file goes through the shell's open-anything, which has no tab to record.
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.ProductResultsOver(root, handShell, "Area"));
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.ProductResultsOver(root, agentShell, "Area"));
        var row = Model(byHand).Results.First(r => r.IsProductNode && !r.IsSourceHit);

        byHand.PressOnRow("ProductSearch_OpenRow", r => ReferenceEquals(r, row));
        var run = await byAgent.CalledAsync("open_search_result", new JsonObject { ["result"] = row.NodeId });

        Assert.AreEqual(0, run.Approver.BatchRequests);
        Assert.AreEqual(1, handShell.Opened.Count, "the button opened the result");
        CollectionAssert.AreEqual(handShell.Opened, agentShell.Opened);
        CollectionAssert.AreEqual(handShell.OpenedWith.Single()?.OrderBy(p => p.Key).ToArray(), agentShell.OpenedWith.Single()?.OrderBy(p => p.Key).ToArray());

        var unknown = await byAgent.CalledAsync("open_search_result", new JsonObject { ["result"] = "nothing-like-it" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No result");
    });

    [TestMethod]
    [AgentCovers("tool:ProductSearch/show_search_result_in_graph")]
    [AgentCovers("action:ProductManager/ProductSearch_ShowInGraph")]
    [CoversNode("product-ai-act-show-search-result-in-graph")]
    public void ShowSearchResultInGraph_OpensWhatTheRowsGraphButtonOpens_WithoutAsking() => UiTurns.OnUi(async () =>
    {
        var root = ProductFixture.Create();
        var (handShell, agentShell) = (new DoubledShell(), new DoubledShell());
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.ProductResultsOver(root, handShell));
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.ProductResultsOver(root, agentShell));
        var row = Model(byHand).Results.First(r => r.NodeId == Circle && !r.IsSourceHit);

        byHand.PressOnRow("ProductSearch_ShowInGraph", r => ReferenceEquals(r, row));
        var run = await byAgent.CalledAsync("show_search_result_in_graph", new JsonObject { ["result"] = Circle });

        Assert.AreEqual(0, run.Approver.BatchRequests);
        Assert.AreEqual(1, handShell.Opened.Count, "the button opened the graph");
        CollectionAssert.AreEqual(handShell.Opened, agentShell.Opened);
        CollectionAssert.AreEqual(handShell.OpenedWith.Single()?.OrderBy(p => p.Key).ToArray(), agentShell.OpenedWith.Single()?.OrderBy(p => p.Key).ToArray());
    });
}
