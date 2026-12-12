using System.Text.Json.Nodes;

using Nexaflow.Features.WindowsSearch.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Tests.Features.WindowsSearch;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on a Search tab, over a folder of the test's own and an index that holds what the test says
/// (<see cref="FakeSearchIndex"/>). The Windows Search index is never asked.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("win-search-ai-act")]
public class SearchAgentTests
{
    private sealed record Tab(FakeSearchIndex Index, string Root, string Plan, string Notes);

    private static Tab NewTab()
    {
        var root = TestTemp.CreateSubdirectory("agent-search-").FullName;
        var tab = new Tab(new FakeSearchIndex(), root, Path.Combine(root, "budget-plan.txt"), Path.Combine(root, "budget-notes.md"));
        tab.Index.Holds.AddRange([tab.Plan, tab.Notes]);
        return tab;
    }

    private static void OnUi(Func<OpenedPage, Tab, Task> body, string query = "budget", bool down = false)
    {
        var tab = NewTab();
        tab.Index.Down = down;
        AgentTest.OnUi(PageSamples.SearchTab(tab.Index, tab.Root, query), page => body(page, tab));
    }

    private static SearchViewModel Model(OpenedPage page) => (SearchViewModel)page.ViewModel;

    private static async Task<string> AnswerAsync(OpenedPage page, string tool, JsonObject? arguments = null)
    {
        var run = await page.CalledAsync(tool, arguments);
        run.AssertCalledOnce(tool);
        Assert.AreEqual(0, run.Approver.BatchRequests, $"{tool} runs without asking");
        return run.AnswerToStep(0);
    }

    [TestMethod]
    [AgentCovers("context:Search")]
    [CoversNode("win-search-ai-context")]
    public void TheModelIsToldWhatWasSearchedAndHowManyWereFound() => OnUi(async (page, _) =>
    {
        var asked = await page.AskAsync("What did I find?", ModelPlays.Answering("Two files."));

        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "'budget'");
        StringAssert.Contains(page.Context, "2 result(s)", "the query the tab opened with had run before the page was ready");
    });

    [TestMethod]
    [AgentCovers("tool:Search/search")]
    [CoversNode("win-search-ai-act-search")]
    public void Search_ListsOnThePage_AndAnswersTheFiles() => OnUi(async (page, tab) =>
    {
        var answer = await AnswerAsync(page, "search", new JsonObject { ["query"] = "budget" });

        StringAssert.Contains(answer, "2 result(s)");
        StringAssert.Contains(answer, tab.Plan);
        StringAssert.Contains(answer, tab.Notes);
        Assert.AreEqual(2, Model(page).Results.Count);
        CollectionAssert.AreEqual(new[] { tab.Root }, tab.Index.Asked);
    }, query: "");

    [TestMethod]
    [AgentCovers("tool:Search/search")]
    [CoversNode("win-search-ai-act-search")]
    public void Search_ThatCouldNotBeAsked_IsNotAnsweredAsFindingNothing() => OnUi(async (page, _) =>
    {
        var answer = await AnswerAsync(page, "search", new JsonObject { ["query"] = "budget" });

        StringAssert.Contains(answer, Str.Get("WindowsSearch.Status.ServiceUnavailable"));
        Assert.IsFalse(answer.Contains("No files matched"));
    }, query: "", down: true);

    [TestMethod]
    [AgentCovers("tool:Search/search")]
    [CoversNode("win-search-ai-act-search")]
    public void Search_OfAPatternThatIsNone_SaysSo_AndAsksTheIndexNothing() => OnUi(async (page, tab) =>
    {
        var answer = await AnswerAsync(page, "search", new JsonObject { ["query"] = "/(/" });

        StringAssert.Contains(answer, Model(page).VerificationBanner);
        Assert.AreEqual(0, tab.Index.Asked.Count);
    }, query: "");

    [TestMethod]
    [AgentCovers("tool:Search/index_coverage")]
    [CoversNode("win-search-coverage")]
    public void IndexCoverage_ExplainsAFolderOfTheSearch_AndNoOtherPlace() => OnUi(async (page, tab) =>
    {
        StringAssert.Contains(await AnswerAsync(page, "index_coverage"), tab.Root);

        var outside = await AnswerAsync(page, "index_coverage", new JsonObject { ["path"] = Path.GetDirectoryName(tab.Root) });

        StringAssert.Contains(outside, "outside what this search tab covers");
    }, query: "");

    [TestMethod]
    [AgentCovers("tool:Search/search_page")]
    [AgentCovers("tool:Search/show_search_results")]
    [CoversNode("win-search-ai-act")]
    public void ASearchOfThePage_ShowsOnlyTheFilesChosen() => OnUi(async (page, tab) =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"budget"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", new JsonObject { ["ids"] = new JsonArray(tab.Plan) }.ToJsonString()),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the plan.", model);

        StringAssert.Contains(run.AnswerToStep(0), tab.Notes);
        CollectionAssert.AreEqual(new[] { tab.Plan }, Model(page).Results.Select(row => row.FilePath).ToArray());
    });

    [TestMethod]
    [AgentCovers("tool:Search/search_page")]
    [CoversNode("win-search-ai-act")]
    public void ASearchOfThePage_WithNoIndexRunning_IsNotAnsweredAsNoMatches() => OnUi(async (page, _) =>
    {
        var answer = await AnswerAsync(page, "search_page", new JsonObject { ["query"] = "budget" });

        StringAssert.Contains(answer, Str.Get("WindowsSearch.Status.ServiceUnavailable"));
    }, down: true);
}
