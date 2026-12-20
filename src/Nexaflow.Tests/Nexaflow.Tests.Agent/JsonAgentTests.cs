using System.Text.Json;
using System.Text.Json.Nodes;

using Avalonia.Controls;

using Nexaflow.Features.Json.Services;
using Nexaflow.Features.Json.ViewModels;
using Nexaflow.Providers.Common;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the JSON page: the page opened as the app opens it, on <c>json/object.json</c> of the shared samples, and the
/// agent loop the app runs, answered by a scripted model. What it proves is what the model is told of the page, that each tool it is
/// offered does what it says to the page, and that where a user can do the same by pressing a button, the tool leaves the page as
/// the button does.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("json-ai-act")]
public class JsonAgentTests
{
    private static readonly string Sample = PageSamples.Json().Params["path"];

    private static JsonViewModel ModelOf(OpenedPage page) => (JsonViewModel)page.ViewModel;

    // ── What the model is told of the page ────────────────────────────────────

    [TestMethod]
    [AgentCovers("context:Json")]
    [CoversNode("json-ai-context")]
    public void TheModelIsToldWhatTheFileIs_AndWhereTheUserIs() => AgentTest.OnUi(PageSamples.Json(), async page =>
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Sample));
        var properties = file.RootElement.EnumerateObject().Count();

        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A JSON object."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "object.json");
        StringAssert.Contains(told, $"an object with {properties} properties", "the root is described as the file has it, not as a default");
        foreach (var key in file.RootElement.EnumerateObject().Select(property => property.Name)) StringAssert.Contains(told, $"\"{key}\"", "every top-level key of the file is in front of the model, not only how many there are");
        StringAssert.Contains(told, "tree view");
        StringAssert.Contains(told, "selected node: none");
        Assert.IsFalse(page.Context.Contains("unsaved"), "a page nobody changed does not say it was");

        // What the user does to the page is what the model is told next: the row clicked in the page's own list.
        var list    = page.Named<ListBox>("Json_DisplayList");
        var version = ModelOf(page).DisplayItems.OfType<JsonTreeDisplayItem>().First(item => item.Node.Key == "version");
        list.SelectedItem = version;
        page.Settle();

        var afterwards = await page.AskAsync("And now?", ModelPlays.Answering("The version."));

        StringAssert.Contains(afterwards.Instructions(), "selected node: $.version");
    });

    // ── Reading ───────────────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Json/read_json")]
    [CoversNode("json-ai-act-read-json")]
    public void ReadJson_GivesTheModelTheWholeDocument() => AgentTest.OnUi(PageSamples.Json(), async page =>
    {
        var run = await page.CalledAsync("read_json");

        run.AssertCalledOnce("read_json");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "\"name\": \"Nexaflow\"", "a value of the top level");
        StringAssert.Contains(answer, "\"minor\": 4", "one a level down");
        StringAssert.Contains(answer, "\"wpf\"", "and one in an array");
        Assert.IsFalse(ModelOf(page).IsModified, "reading changes nothing");
    });

    [TestMethod]
    [AgentCovers("tool:Json/query_json_path")]
    [CoversNode("json-ai-act-query-json-path")]
    public void QueryJsonPath_GivesTheModelTheValueAtAPath_AndSaysWhenThereIsNone() => AgentTest.OnUi(PageSamples.Json(), async page =>
    {
        var minor = await page.CalledAsync("query_json_path", new JsonObject { ["path"] = "$.version.minor" });
        minor.AssertCalledOnce("query_json_path");
        StringAssert.Contains(minor.AnswerToStep(0), "4");

        var tag = await page.CalledAsync("query_json_path", new JsonObject { ["path"] = "$.tags[1]" });
        StringAssert.Contains(tag.AnswerToStep(0), "wpf", "through an array, by index");

        var none = await page.CalledAsync("query_json_path", new JsonObject { ["path"] = "$.nope" });
        StringAssert.Contains(none.AnswerToStep(0), "No node matched", "no such key is an answer the model can use, not a failure");

        Assert.IsFalse(ModelOf(page).IsModified, "reading changes nothing");
    });

    // ── Searching: what a page gets by being searchable ───────────────────────

    [TestMethod]
    [AgentCovers("tool:Json/search_page")]
    [CoversNode("json-ai-act")]
    public void SearchPage_GivesTheModelTheMatchesInTheFile_AndLeavesWhatTheUserSeesAlone() => AgentTest.OnUi(PageSamples.Json(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "wpf" });

        run.AssertCalledOnce("search_page");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "1 match(es)");
        StringAssert.Contains(answer, "wpf", "the match is shown as it is in the file");
        Assert.IsFalse(ModelOf(page).HasSearchMatches, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:Json/show_search_results")]
    [CoversNode("json-ai-act")]
    public void ShowSearchResults_NarrowsWhatTheUserSeesToTheMatchesTheModelKept() => AgentTest.OnUi(PageSamples.Json(), async page =>
    {
        // A model that searches, then keeps the first match it was given.
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"wpf"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{System.Text.RegularExpressions.Regex.Match(lastAnswer, @"id=(\S+)").Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me wpf.", model);

        Assert.AreEqual(3, run.Steps, "the search, the choice, then the model is told what the choice did");
        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        Assert.IsTrue(ModelOf(page).HasSearchMatches, "what the model kept is what the user is now shown");
    });

    // ── Changing the page ─────────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Json/format_json")]
    [CoversNode("json-ai-act-format-json")]
    public void FormatJson_ReindentsTheDocument_AndLeavesItUnsaved() => AgentTest.OnUi(PageSamples.Json(), async page =>
    {
        Assert.IsFalse(ModelOf(page).IsModified);

        var run = await page.CalledAsync("format_json");

        run.AssertCalledOnce("format_json");
        StringAssert.Contains(run.AnswerToStep(0), "Re-indented");
        Assert.IsTrue(ModelOf(page).IsModified, "the re-indent is the user's to save");
        Assert.AreEqual(0, run.Approver.BatchRequests, "a reflow is safe, so the user is not asked");
        StringAssert.Contains(page.Context, "unsaved changes", "and the model is told so from then on");
    });

    // ── The same as the user ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Json/Json_Format")]
    [CoversNode("json-ai-act-format-json")]
    public void FormatJson_LeavesThePageAsTheFormatButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Json());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Json());

        var button = byHand.Named<Button>("Json_Format");
        Assert.IsTrue(button.Command!.CanExecute(button.CommandParameter), "the button is there to be pressed");
        button.Command.Execute(button.CommandParameter);
        byHand.Settle();
        await byAgent.CalledAsync("format_json");

        var user = ModelOf(byHand);
        var tool = ModelOf(byAgent);
        Assert.IsTrue(user.IsModified);
        Assert.AreEqual(user.IsModified, tool.IsModified);
        Assert.AreEqual(JsonNodeSerializer.Serialize(user.Root!, indented: true), JsonNodeSerializer.Serialize(tool.Root!, indented: true),
                        "the document the two leave is the same text");
        Assert.AreEqual(user.DisplayItems.Count, tool.DisplayItems.Count, "and the rows the user sees are the same rows");
        Assert.AreEqual(byHand.Context, byAgent.Context, "and so is what the model is told of it");
    });

    // ── How the selected node is drawn ────────────────────────────────────────

    [TestMethod]
    [AgentCovers("tool:Json/show_selected_node_as")]
    [AgentCovers("action:Json/Json_TableMode")]
    [AgentCovers("action:Json/Json_TextMode")]
    [AgentCovers("action:Json/Json_TreeMode")]
    [CoversNode("json-ai-act-show-selected-node-as")]
    public void ShowSelectedNodeAs_LeavesThePageAsTheModeTogglesDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Json("array.json"));
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Json("array.json"));
        foreach (var page in new[] { byHand, byAgent })
        {
            ModelOf(page).SelectedDisplayItem = ModelOf(page).DisplayItems.OfType<JsonTreeDisplayItem>().First();
            page.Settle();
        }
        Assert.IsTrue(ModelOf(byAgent).IsTableModeAvailable, "the root of the sample is an array of objects");

        byHand.Toggle("Json_TableMode");
        var table = await byAgent.CalledAsync("show_selected_node_as", new JsonObject { ["mode"] = "table" });

        table.AssertCalledOnce("show_selected_node_as");
        Assert.IsTrue(ModelOf(byAgent).IsTableModeActive);
        Assert.AreEqual(ModelOf(byHand).IsRootTableShown, ModelOf(byAgent).IsRootTableShown);
        Assert.AreEqual(byHand.Context, byAgent.Context);
        StringAssert.Contains(byAgent.Context, "Showing the table view");

        byHand.Toggle("Json_TextMode");
        await byAgent.CalledAsync("show_selected_node_as", new JsonObject { ["mode"] = "text" });

        Assert.IsTrue(ModelOf(byAgent).IsTextModeActive);
        Assert.AreEqual(ModelOf(byHand).IsTextModeActive, ModelOf(byAgent).IsTextModeActive);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        byHand.Toggle("Json_TreeMode");
        await byAgent.CalledAsync("show_selected_node_as", new JsonObject { ["mode"] = "tree" });

        Assert.IsTrue(ModelOf(byAgent).IsTreeModeActive);
        Assert.AreEqual(ModelOf(byHand).IsTreeModeActive, ModelOf(byAgent).IsTreeModeActive);
        Assert.AreEqual(byHand.Context, byAgent.Context);

        var unknown = await byAgent.CalledAsync("show_selected_node_as", new JsonObject { ["mode"] = "pie" });
        StringAssert.Contains(unknown.AnswerToStep(0), "tree, table or text");
    });
}
