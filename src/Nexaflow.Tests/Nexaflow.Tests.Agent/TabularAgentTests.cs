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

    /// <summary>What the model is told, less where each page's grid happens to stand: which rows are in view follows the window's size, not the filter.</summary>
    private static string Stable(OpenedPage page) => Regex.Replace(page.Context, @"\nVisible rows[^\n]*\n(First visible|Selected) rows:(\n  row [^\n]*)*", string.Empty);

    /// <summary>Two pages on the same file, each read through to its first rows: one the person works, one the model.</summary>
    private static async Task<(OpenedPage Hand, OpenedPage Agent)> TwoTablesAsync(PageSample sample)
    {
        var byHand  = await OpenedPage.OpenAsync(sample);
        var byAgent = await OpenedPage.OpenAsync(sample);
        foreach (var page in new[] { byHand, byAgent })
            await page.SettleUntilAsync(() => ModelOf(page).Window.Count > 0, "the first rows are read");
        return (byHand, byAgent);
    }

    [TestMethod]
    [AgentCovers("tool:Tabular/set_column_filter")]
    [AgentCovers("action:Tabular/Tabular_FilterText")]
    [AgentCovers("action:Tabular/Tabular_FilterMin")]
    [AgentCovers("action:Tabular/Tabular_FilterMax")]
    [AgentCovers("action:Tabular/Tabular_FilterTrue")]
    [AgentCovers("action:Tabular/Tabular_FilterFalse")]
    [CoversNode("tabular-ai-act-set-column-filter")]
    public void SetColumnFilter_LeavesThePageAsTheFilterPanelsBoxesDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoTablesAsync(PageSamples.Tabular());
        using var _ = byHand;
        using var __ = byAgent;
        var (hand, agent) = (ModelOf(byHand), ModelOf(byAgent));

        // A word a cell must contain.
        hand.Columns[1].IsSelected = true;
        ((TextFilterEditor)hand.Columns[1].FilterEditor).Text = "Gi";
        await byHand.SettleUntilAsync(() => hand.ShownRowCount == 1, "the filter narrows the rows");
        var text = await byAgent.CalledAsync("set_column_filter", new JsonObject { ["column"] = "name", ["text"] = "Gi" });
        text.AssertCalledOnce("set_column_filter");
        Assert.AreEqual(0, text.Approver.BatchRequests, "narrowing the view runs without asking");
        Assert.AreEqual(hand.ShownRowCount, agent.ShownRowCount);
        Assert.IsTrue(agent.Columns[1].IsSelected, "and the column is picked out in the panel, as the funnel does");
        Assert.AreEqual(Stable(byHand), Stable(byAgent));

        // Then cleared, and the number column bounded.
        await byAgent.CalledAsync("set_column_filter", new JsonObject { ["column"] = 2, ["clear"] = true });
        Assert.AreEqual(8, agent.ShownRowCount, "a cleared filter shows every row again");
        ((TextFilterEditor)hand.Columns[1].FilterEditor).Text = string.Empty;
        hand.Columns[1].IsSelected = false;
        hand.Columns[2].IsSelected = true;
        var handNumbers = (NumberFilterEditor)hand.Columns[2].FilterEditor;
        handNumbers.MinText = "5";
        handNumbers.MaxText = "15";
        await byHand.SettleUntilAsync(() => !hand.IsFiltering && hand.ShownRowCount < 8, "the bounds narrow the rows");
        await byAgent.CalledAsync("set_column_filter", new JsonObject { ["column"] = "price", ["min"] = 5, ["max"] = 15 });
        Assert.AreEqual(hand.ShownRowCount, agent.ShownRowCount);
        Assert.AreEqual(Stable(byHand), Stable(byAgent));

        // And a column of truths.
        await byAgent.CalledAsync("set_column_filter", new JsonObject { ["column"] = "price", ["clear"] = true });
        ((NumberFilterEditor)hand.Columns[2].FilterEditor).MinText = string.Empty;
        ((NumberFilterEditor)hand.Columns[2].FilterEditor).MaxText = string.Empty;
        hand.Columns[2].IsSelected = false;
        hand.Columns[3].IsSelected = true;
        ((TruthFilterEditor)hand.Columns[3].FilterEditor).ShowFalse = false;
        await byHand.SettleUntilAsync(() => !hand.IsFiltering && hand.ShownRowCount < 8, "the truths narrow the rows");
        await byAgent.CalledAsync("set_column_filter", new JsonObject { ["column"] = "in_stock", ["show_false"] = false });
        Assert.AreEqual(hand.ShownRowCount, agent.ShownRowCount);
        Assert.AreEqual(Stable(byHand), Stable(byAgent));

        var unknown = await byAgent.CalledAsync("set_column_filter", new JsonObject { ["column"] = "colour", ["text"] = "red" });
        StringAssert.Contains(unknown.AnswerToStep(0), "No column 'colour'");
        var wrongBox = await byAgent.CalledAsync("set_column_filter", new JsonObject { ["column"] = "name", ["min"] = 3 });
        StringAssert.Contains(wrongBox.AnswerToStep(0), "filtered by 'text'");
    });

    [TestMethod]
    [AgentCovers("tool:Tabular/set_column_filter")]
    [AgentCovers("action:Tabular/Tabular_FilterFrom")]
    [AgentCovers("action:Tabular/Tabular_FilterFromTime")]
    [AgentCovers("action:Tabular/Tabular_FilterTo")]
    [AgentCovers("action:Tabular/Tabular_FilterToTime")]
    [CoversNode("tabular-ai-act-set-column-filter")]
    public void SetColumnFilter_OnADateColumn_LeavesThePageAsTheDateBoxesDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoTablesAsync(PageSamples.Tabular("iso_dates.csv"));
        using var _ = byHand;
        using var __ = byAgent;
        var (hand, agent) = (ModelOf(byHand), ModelOf(byAgent));
        Assert.IsInstanceOfType<DateFilterEditor>(hand.Columns[0].FilterEditor, "the first column of the sample reads as dates");

        hand.Columns[0].IsSelected = true;
        var dates = (DateFilterEditor)hand.Columns[0].FilterEditor;
        dates.FromDate = new DateTime(2000, 6, 1);
        dates.ToDate = new DateTime(2001, 6, 1);
        await byHand.SettleUntilAsync(() => !hand.IsFiltering && hand.ShownRowCount < hand.TotalRowCount, "the dates narrow the rows");
        await byAgent.CalledAsync("set_column_filter", new JsonObject { ["column"] = "Date", ["from"] = "2000-06-01", ["to"] = "2001-06-01" });

        Assert.AreEqual(hand.ShownRowCount, agent.ShownRowCount);
        Assert.AreEqual(Stable(byHand), Stable(byAgent));

        var unreadable = await byAgent.CalledAsync("set_column_filter", new JsonObject { ["column"] = "Date", ["from"] = "last spring" });
        StringAssert.Contains(unreadable.AnswerToStep(0), "Dates are ISO");
    });

    [TestMethod]
    [AgentCovers("tool:Tabular/list_templates")]
    [AgentCovers("tool:Tabular/save_template")]
    [AgentCovers("tool:Tabular/apply_template")]
    [AgentCovers("tool:Tabular/delete_template")]
    [AgentCovers("action:Tabular/Tabular_TemplateSave")]
    [AgentCovers("action:Tabular/Tabular_TemplateDelete")]
    [AgentCovers("action:Tabular/Tabular_TemplateApply")]
    [AgentCovers("action:Tabular/Tabular_ScopeManual")]
    [AgentCovers("action:Tabular/Tabular_ScopeFolder")]
    [AgentCovers("action:Tabular/Tabular_ScopeGlob")]
    [AgentCovers("action:Tabular/Tabular_GlobPattern")]
    [AgentCovers("action:Tabular/Tabular_TemplateName")]
    [CoversNode("tabular-ai-act-save-template")]
    [CoversNode("tabular-ai-act-list-templates")]
    [CoversNode("tabular-ai-act-apply-template")]
    [CoversNode("tabular-ai-act-delete-template")]
    public void Templates_AreSavedListedAppliedAndDeleted_AsTheTemplateControlsDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent) = await TwoTablesAsync(PageSamples.Tabular());
        using var _ = byHand;
        using var __ = byAgent;
        var (hand, agent) = (ModelOf(byHand), ModelOf(byAgent));
        var (handName, agentName) = ("hand" + Guid.NewGuid().ToString("N")[..8], "agent" + Guid.NewGuid().ToString("N")[..8]);

        // Template This, as the person fills it: manual, so that no file opened later is shaped by a test's template.
        hand.OpenTemplateThisCommand.Execute(null);
        hand.TemplateName = handName;
        hand.SelectedScope = Nexaflow.Features.Tabular.Templates.TemplateScope.Manual;
        hand.SaveTemplateCommand.Execute(null);

        await byAgent.CalledAsync("save_template", new JsonObject { ["name"] = agentName, ["scope"] = "manual" }, approver: new RecordingApprover { BatchResult = false });
        Assert.IsFalse(agent.SavedTemplates().Any(item => item.Name == agentName), "a declined save writes nothing");
        var saved = await byAgent.CalledAsync("save_template", new JsonObject { ["name"] = agentName, ["scope"] = "manual" });
        saved.AssertCalledOnce("save_template");
        Assert.AreEqual(1, saved.Approver.BatchRequests, "writing the settings is put to the user first");
        var (made, byTool) = (hand.SavedTemplates().Single(item => item.Name == handName), agent.SavedTemplates().Single(item => item.Name == agentName));
        Assert.AreEqual(made.Template.Scope, byTool.Template.Scope);
        Assert.AreEqual(made.Template.Separator, byTool.Template.Separator);
        Assert.AreEqual(made.Template.HasHeader, byTool.Template.HasHeader);
        Assert.AreEqual(made.Template.FieldCount, byTool.Template.FieldCount);

        await byAgent.CalledAsync("save_template", new JsonObject { ["name"] = agentName + "d", ["scope"] = "glob" });
        Assert.AreEqual("*.csv", agent.SavedTemplates().Single(item => item.Name == agentName + "d").Template.Glob, "the pattern Template This starts from: this file's extension");
        var globbed = await byAgent.CalledAsync("save_template", new JsonObject { ["name"] = agentName + "g", ["scope"] = "glob", ["glob"] = "*.nothing" });
        Assert.AreEqual(Nexaflow.Features.Tabular.Templates.TemplateScope.Glob, agent.SavedTemplates().Single(item => item.Name == agentName + "g").Template.Scope);
        Assert.AreEqual("*.nothing", agent.SavedTemplates().Single(item => item.Name == agentName + "g").Template.Glob);

        var listed = await byAgent.CalledAsync("list_templates");
        listed.AssertCalledOnce("list_templates");
        StringAssert.Contains(listed.AnswerToStep(0), agentName);
        StringAssert.Contains(listed.AnswerToStep(0), "fits this file");

        await hand.ApplyTemplateCommand.ExecuteAsync(made);
        var applied = await byAgent.CalledAsync("apply_template", new JsonObject { ["name"] = agentName });
        applied.AssertCalledOnce("apply_template");
        Assert.AreEqual(hand.Columns.Count, agent.Columns.Count);
        Assert.AreEqual(byHand.Context.Replace(handName, "x"), byAgent.Context.Replace(agentName, "x"));
        var nobody = await byAgent.CalledAsync("apply_template", new JsonObject { ["name"] = "no such template" });
        StringAssert.Contains(nobody.AnswerToStep(0), "No template named");

        hand.DeleteTemplateCommand.Execute(made);
        await byAgent.CalledAsync("delete_template", new JsonObject { ["name"] = agentName }, approver: new RecordingApprover { BatchResult = false });
        Assert.IsTrue(agent.SavedTemplates().Any(item => item.Name == agentName), "a declined deletion keeps the template");
        var deleted = await byAgent.CalledAsync("delete_template", new JsonObject { ["name"] = agentName });
        Assert.AreEqual(1, deleted.Approver.BatchRequests, "deleting a template is put to the user first");
        await byAgent.CalledAsync("delete_template", new JsonObject { ["name"] = agentName + "g" });
        await byAgent.CalledAsync("delete_template", new JsonObject { ["name"] = agentName + "d" });
        Assert.IsFalse(agent.SavedTemplates().Any(item => item.Name.StartsWith(agentName)));
        Assert.IsFalse(hand.SavedTemplates().Any(item => item.Name == handName));
    });
}
