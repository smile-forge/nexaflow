using System.Text.Json.Nodes;

using Nexaflow.Features.Common.Search;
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

    // ── The page's offers: the scan and the check of the rest ───────────────────

    /// <summary>Two tabs over one folder holding files whose text says <c>needle</c>, so a thing done by hand on one and by tool on the
    /// other can be held side by side. The index of each is down (so the scan is offered) or holds <paramref name="candidates"/> files
    /// that only might match.</summary>
    private static void OnTwoTabs(string query, int files, bool indexDown, Func<OpenedPage, OpenedPage, string, Task> body) => UiTurns.OnUi(async () =>
    {
        var root = TestTemp.CreateSubdirectory("agent-scan-").FullName;
        var paths = Enumerable.Range(0, files).Select(n => Path.Combine(root, $"note-{n:00}.txt")).ToList();
        for (var n = 0; n < paths.Count; n++) File.WriteAllText(paths[n], n % 2 == 0 ? "a needle in the text" : "plain hay");

        FakeSearchIndex Index() { var index = new FakeSearchIndex { Down = indexDown }; index.Holds.AddRange(paths); return index; }
        using var byHand = await OpenedPage.OpenAsync(PageSamples.SearchTab(Index(), root, query));
        using var byTool = await OpenedPage.OpenAsync(PageSamples.SearchTab(Index(), root, query));
        await body(byHand, byTool, root);
    });

    private static string ListedBy(OpenedPage page) =>
        string.Join("|", Model(page).Results.Where(row => row.State != SearchHitState.Rejected)
                                            .Select(row => Path.GetFileName(row.FilePath) + ":" + row.State).Order(StringComparer.Ordinal));

    [TestMethod]
    [AgentCovers("tool:Search/scan_folder")]
    [AgentCovers("action:WindowsSearch/ScanFolder")]
    [CoversNode("win-search-ai-act-scan-folder")]
    public void ScanFolder_AsksFirst_AndListsWhatTheScanButtonFinds() => OnTwoTabs("needle", 4, indexDown: true, async (byHand, byTool, _) =>
    {
        Assert.IsTrue(Model(byHand).IsOfferingScan, "an index that is down offers the scan");
        StringAssert.Contains(byTool.Context, "scan_folder");

        byHand.Press("ScanFolder");
        await byHand.SettleUntilAsync(() => !Model(byHand).IsScanning && Model(byHand).ResultCount > 0, "the button's scan finishes");

        var answer = await byTool.AskedFirstAsync("scan_folder", null, () => Model(byTool).IsOfferingScan && Model(byTool).ResultCount == 0);

        StringAssert.Contains(answer, "note-00.txt");
        Assert.AreEqual(ListedBy(byHand), ListedBy(byTool));
        Assert.AreEqual(Model(byHand).VerificationBanner, Model(byTool).VerificationBanner);
    });

    [TestMethod]
    [AgentCovers("tool:Search/stop_scan")]
    [AgentCovers("action:WindowsSearch/DeclineScan")]
    [CoversNode("win-search-ai-act-stop-scan")]
    public void StopScan_TurnsDownTheOffer_AsTheNoThanksButtonDoes() => OnTwoTabs("needle", 4, indexDown: true, async (byHand, byTool, _) =>
    {
        byHand.Press("DeclineScan");
        byHand.Settle();

        var run = await byTool.CalledAsync("stop_scan");

        run.AssertCalledOnce("stop_scan");
        Assert.AreEqual(0, run.Approver.BatchRequests, "turning a scan down asks nobody");
        Assert.AreEqual(Model(byHand).VerificationPhase, Model(byTool).VerificationPhase);
        Assert.AreEqual(Model(byHand).VerificationBanner, Model(byTool).VerificationBanner);
        Assert.AreEqual(0, Model(byTool).ResultCount, "nothing was scanned");

        var again = await byTool.CalledAsync("stop_scan");
        StringAssert.Contains(again.AnswerToStep(0), "No folder scan is running or on offer");
    });

    [TestMethod]
    [AgentCovers("tool:Search/verify_remaining")]
    [AgentCovers("action:WindowsSearch/VerifyRemaining")]
    [CoversNode("win-search-ai-act-verify-remaining")]
    public void VerifyRemaining_ReadsTheRest_AsTheCheckThemButtonDoes() => OnTwoTabs("/needle/", 60, indexDown: false, async (byHand, byTool, _) =>
    {
        await byHand.SettleUntilAsync(() => Model(byHand).IsAskingToVerify && Model(byTool).IsAskingToVerify, "more than the first slice is unchecked, so the page asks");

        byHand.Press("VerifyRemaining");
        await byHand.SettleUntilAsync(() => Model(byHand).PendingCount == 0 && !Model(byHand).IsAskingToVerify, "the button reads the rest");

        var run = await byTool.CalledAsync("verify_remaining");

        run.AssertCalledOnce("verify_remaining");
        Assert.AreEqual(0, run.Approver.BatchRequests, "reading what the index suggested is what the search tool does already");
        byTool.Settle();
        Assert.AreEqual(ListedBy(byHand), ListedBy(byTool));
        Assert.AreEqual(Model(byHand).VerificationBanner, Model(byTool).VerificationBanner);
    });

    [TestMethod]
    [AgentCovers("tool:Search/skip_verification")]
    [AgentCovers("action:WindowsSearch/SkipVerification")]
    [CoversNode("win-search-ai-act-skip-verification")]
    public void SkipVerification_LeavesTheRestUnread_AsTheSkipButtonDoes() => OnTwoTabs("/needle/", 60, indexDown: false, async (byHand, byTool, _) =>
    {
        await byHand.SettleUntilAsync(() => Model(byHand).IsAskingToVerify && Model(byTool).IsAskingToVerify, "more than the first slice is unchecked, so the page asks");
        await byHand.SettleUntilAsync(() => Model(byHand).PendingCount > 0, "the first slice has been read");
        await byTool.SettleUntilAsync(() => Model(byTool).PendingCount > 0, "the first slice has been read");

        byHand.Press("SkipVerification");
        byHand.Settle();

        var run = await byTool.CalledAsync("skip_verification");

        run.AssertCalledOnce("skip_verification");
        Assert.AreEqual(Model(byHand).VerificationPhase, Model(byTool).VerificationPhase);
        Assert.AreEqual(Model(byHand).VerificationBanner, Model(byTool).VerificationBanner);
        Assert.AreEqual(ListedBy(byHand), ListedBy(byTool));
    });
}
