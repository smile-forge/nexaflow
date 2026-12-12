using System.Text.Json.Nodes;

using Nexaflow.Features.Projects.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>The agent on one project's page, over the project of a test's own (<see cref="ProjectFixture"/>).</summary>
[TestClass]
[DoNotParallelize]
[CoversNode("projects-ai-act-read-backlog-item")]
public class ProjectDetailAgentTests
{
    private static void OnUi(Func<OpenedPage, Task> body) => AgentTest.OnUi(PageSamples.ProjectPage(), body);

    private static ProjectDetailViewModel Model(OpenedPage page) => (ProjectDetailViewModel)page.ViewModel;

    private static async Task<string> AnswerAsync(OpenedPage page, string tool, JsonObject? arguments = null)
    {
        var run = await page.CalledAsync(tool, arguments);
        run.AssertCalledOnce(tool);
        Assert.AreEqual(0, run.Approver.BatchRequests, $"{tool} runs without asking");
        return run.AnswerToStep(0);
    }

    [TestMethod]
    [AgentCovers("context:ProjectDetail")]
    [CoversNode("projects-ai-context-detail")]
    public void TheModelIsToldTheProjectAndItsBacklog() => OnUi(async page =>
    {
        var asked = await page.AskAsync("What is left?", ModelPlays.Answering("Two items."));

        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "Atlas");
        StringAssert.Contains(page.Context, "Draw the legend");
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/read_project")]
    [CoversNode("projects-ai-act-read-project")]
    public void ReadProject_GivesTheWholeProject() => OnUi(async page =>
    {
        var answer = await AnswerAsync(page, "read_project");

        StringAssert.Contains(answer, "Maps the Contoso estate.");
        StringAssert.Contains(answer, "Walk each one and note its gate.");
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/read_backlog_item")]
    [CoversNode("projects-ai-act-read-backlog-item")]
    public void ReadBacklogItem_GivesTheItemNamed_AndSaysWhenNoneIs() => OnUi(async page =>
    {
        var answer = await AnswerAsync(page, "read_backlog_item", new JsonObject { ["item"] = "draw the legend" });

        StringAssert.Contains(answer, "Colours for each kind of building.");
        Assert.IsFalse(answer.Contains("note its gate"));

        var none = await AnswerAsync(page, "read_backlog_item", new JsonObject { ["item"] = "Paint the gate" });

        StringAssert.Contains(none, "No backlog item matching 'Paint the gate'");
    });

    [TestMethod]
    [AgentCovers("tool:ProjectDetail/search_page")]
    [AgentCovers("tool:ProjectDetail/show_search_results")]
    [CoversNode("projects-detail-search")]
    public void ASearch_NarrowsTheBacklogToTheItemsChosen() => OnUi(async page =>
    {
        var legend = Model(page).Backlog.Single(item => item.Title == "Draw the legend").Id.ToString();
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"legend"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", new JsonObject { ["ids"] = new JsonArray(legend) }.ToJsonString()),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the legend item.", model);

        StringAssert.Contains(run.AnswerToStep(0), legend);
        CollectionAssert.AreEqual(new[] { "Draw the legend" }, Model(page).ShownBacklog.Select(item => item.Title).ToArray());
    });
}
