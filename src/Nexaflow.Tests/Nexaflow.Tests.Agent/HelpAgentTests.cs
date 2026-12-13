using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

using Nexaflow.Features.Common.Search;

namespace Nexaflow.Tests.Agent;

/// <summary>The agent on the Help pane, over the help the app ships: what the model is told of the page read, and the search
/// across every page.</summary>
[TestClass]
[DoNotParallelize]
[CoversNode("help-ai-tools")]
public class HelpAgentTests
{
    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.HelpPane(), body);

    [TestMethod]
    [AgentCovers("context:Help")]
    [CoversNode("help-ai-context")]
    public void TheModelIsToldWhichHelpPageIsRead() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What am I reading?", ModelPlays.Answering("The help."));

        Assert.IsFalse(string.IsNullOrWhiteSpace(page.Context));
        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
    });

    [TestMethod]
    [AgentCovers("tool:Help/search_page")]
    [CoversNode("help-search")]
    public void SearchPage_AnswersTheMatchesAcrossTheHelp_AndMovesNowhere() => OnUi(async page =>
    {
        var read = page.Context;

        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "terminal" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "match(es)");
        StringAssert.Contains(run.AnswerToStep(0), "id=");
        page.Settle();
        Assert.AreEqual(read, page.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Help/show_search_results")]
    [CoversNode("help-search")]
    public void ShowSearchResults_TurnsToThePageOfTheHitChosen() => OnUi(async page =>
    {
        var read = page.Context;
        var chosen = string.Empty;
        var model = ModelPlays.Deciding((step, said) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"terminal"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results",
                     new JsonObject { ["ids"] = new JsonArray(chosen = Regex.Match(said, @"id=(.+?#\d+) \|").Groups[1].Value) }.ToJsonString()),
            _ => "Done.",
        }, "search_page", "show_search_results");

        await page.AskAsync("Show me where the terminal is explained.", model);

        Assert.AreNotEqual(string.Empty, chosen, "the search answered no id to choose");
        await page.SettleUntilAsync(() => page.Context != read, "the pane stayed on the page it was on");
    });
}
