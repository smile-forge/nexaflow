using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Avalonia.Controls.Primitives;

using Nexaflow.Features.Tabular.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the table page, on <c>tabular/comma_header.csv</c> (eight rows) and <c>tabular/comma_long.csv</c> (5000) of the shared
/// samples: what the model is told of the table and of what the user has in view, that each tool does what it says to the grid, and
/// that opening the filter leaves the page as a column's funnel does.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("tabular-ai-act")]
public class TabularAgentTests
{
    private static TabularViewModel ModelOf(OpenedPage page) => (TabularViewModel)page.ViewModel;

    private static void OnUi(PageSample sample, Func<OpenedPage, Task> body) => AgentTest.OnUi(sample, async page =>
    {
        await page.SettleUntilAsync(() => ModelOf(page).Window.Count > 0, "the first rows are read");
        await body(page);
    });

    private static PageSample Long => PageSamples.Tabular("comma_long.csv");

    private static (int First, int Last) InView(OpenedPage page)
    {
        var said = Regex.Match(page.Context, @"Visible rows (\d+)–(\d+) of");
        Assert.IsTrue(said.Success, "the context says which rows are in view");
        return (int.Parse(said.Groups[1].Value), int.Parse(said.Groups[2].Value));
    }

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Tabular")]
    [CoversNode("tabular-ai-context")]
    public void TheModelIsToldTheColumnsAndRows_AndWhatTheUserFiltersTo() => OnUi(PageSamples.Tabular(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A parts list."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "'comma_header.csv'");
        StringAssert.Contains(told, "8 rows, 4 columns");
        StringAssert.Contains(told, "[2] name");
        StringAssert.Contains(told, "row 3: 3 | Gizmo | 4.00 | yes");
        StringAssert.Contains(told, "No column filter is active.");

        ModelOf(page).Columns[1].IsSelected = true;
        ((TextFilterEditor)ModelOf(page).Columns[1].FilterEditor).Text = "Gi";
        await page.SettleUntilAsync(() => ModelOf(page).ShownRowCount == 1, "the filter narrows the rows");

        var afterwards = await page.AskAsync("And now?", ModelPlays.Answering("The gizmo."));

        StringAssert.Contains(afterwards.Instructions(), "Active filter on: name — 1 row(s) pass it");
    });

    [TestMethod]
    [AgentCovers("context:Tabular")]
    [CoversNode("tabular-ai-context")]
    public void TheModelIsToldTheRowsInView_NotAllThatWasRead() => OnUi(Long, async page =>
    {
        await page.SettleUntilAsync(() => InView(page).Last < 100, "the rows in view are fewer than the rows read");

        Assert.AreEqual(1, InView(page).First);
        Assert.IsTrue(ModelOf(page).Window.Count > InView(page).Last, "more rows are read than are on screen");
        StringAssert.Contains(page.Context, "5000 rows");
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Tabular/read_rows")]
    [CoversNode("tabular-ai-act-read-rows")]
    public void ReadRows_GivesTheModelAnyRowsOfTheFile() => OnUi(Long, async page =>
    {
        var run = await page.CalledAsync("read_rows", new JsonObject { ["start"] = 4000, ["count"] = 2 });

        run.AssertCalledOnce("read_rows");
        var answer = run.AnswerToStep(0);
        var file = File.ReadAllLines(Long.Params["path"]);
        StringAssert.Contains(answer, "row | value | category");
        StringAssert.Contains(answer, "row 4000: " + file[4000].Replace(",", " | "));
        StringAssert.Contains(answer, "row 4001: " + file[4001].Replace(",", " | "));
        Assert.IsFalse(answer.Contains("row 4002:"), "as many as were asked for");
    });

    // ── Moving about ──────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Tabular/scroll_to_end")]
    [AgentCovers("tool:Tabular/scroll_to_top")]
    [CoversNode("tabular-ai-act-scroll-to-end")]
    [CoversNode("tabular-ai-act-scroll-to-top")]
    public void ScrollToEndAndTop_BringThoseRowsIntoView() => OnUi(Long, async page =>
    {
        var end = await page.CalledAsync("scroll_to_end");

        end.AssertCalledOnce("scroll_to_end");
        await page.SettleUntilAsync(() => page.Context.Contains("–5000 of 5000"), "the last row is in view");
        Assert.IsTrue(InView(page).First > 4900);

        var top = await page.CalledAsync("scroll_to_top");

        top.AssertCalledOnce("scroll_to_top");
        await page.SettleUntilAsync(() => page.Context.Contains("Visible rows 1–"), "the first row is in view again");
        Assert.IsTrue(InView(page).Last < 100);
    });

    [TestMethod]
    [AgentCovers("tool:Tabular/open_filter")]
    [AgentCovers("action:Tabular/Tabular_ColumnFilter")]
    [CoversNode("tabular-ai-act-open-filter")]
    public void OpenFilter_LeavesThePageAsAColumnsFunnelDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Tabular());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Tabular());
        foreach (var page in new[] { byHand, byAgent })
            await page.SettleUntilAsync(() => ModelOf(page).Window.Count > 0, "the first rows are read");

        byHand.Named<ToggleButton>("Tabular_ColumnFilter").IsChecked = true;
        byHand.Settle();
        var run = await byAgent.CalledAsync("open_filter");

        run.AssertCalledOnce("open_filter");
        Assert.IsTrue(ModelOf(byAgent).IsFilterPanelOpen);
        CollectionAssert.AreEqual(ModelOf(byHand).PickedColumns.Select(c => c.Header).ToArray(),
                                  ModelOf(byAgent).PickedColumns.Select(c => c.Header).ToArray(), "the same column is picked out");
        Assert.AreEqual(true, byAgent.Named<ToggleButton>("Tabular_ColumnFilter").IsChecked, "and its funnel shows it");
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    // ── Searching: what a page gets by being searchable ───────────────────────

    [TestMethod]
    [AgentCovers("tool:Tabular/search_page")]
    [CoversNode("tabular-ai-act")]
    public void SearchPage_GivesTheModelTheRowsThatMatch_AndLeavesWhatTheUserSeesAlone() => OnUi(PageSamples.Tabular(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Gizmo" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "1 match(es)");
        StringAssert.Contains(run.AnswerToStep(0), "Gizmo");
        Assert.IsFalse(ModelOf(page).IsSearchActive, "searching to look is not searching to show");
        Assert.AreEqual(8, ModelOf(page).ShownRowCount);
    });

    [TestMethod]
    [AgentCovers("tool:Tabular/show_search_results")]
    [CoversNode("tabular-ai-act")]
    public void ShowSearchResults_ListsForTheUserOnlyTheRowsTheModelKept() => OnUi(PageSamples.Tabular(), async page =>
    {
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Gizmo"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{Regex.Match(lastAnswer, @"id=(\S+)").Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the gizmo.", model);

        Assert.AreEqual(3, run.Steps, "the search, the choice, then the model is told what the choice did");
        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        await page.SettleUntilAsync(() => ModelOf(page).Window.Count == 1, "the grid lists that row alone");
        Assert.AreEqual(1, ModelOf(page).ShownRowCount);
        Assert.IsTrue(ModelOf(page).IsNarrowed);
        StringAssert.Contains(page.Context, "row 3: 3 | Gizmo");
        Assert.IsFalse(page.Context.Contains("Widget"));
    });
}
