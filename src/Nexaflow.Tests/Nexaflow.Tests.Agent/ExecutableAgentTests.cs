using Nexaflow.Features.Executable.ViewModels;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the executable inspector, on a program this build made, which is read and never run: what the model is told of it. The
/// page offers the model no tools.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("executable-ai-context")]
public class ExecutableAgentTests
{
    private static ExecutableViewModel ModelOf(OpenedPage page) => (ExecutableViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:Executable")]
    public void TheModelIsToldWhatTheProgramIs() => AgentTest.OnUi(PageSamples.Executable(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A library."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "Nexaflow.Tests.Fixtures.dll");
        Assert.IsFalse(page.Context.Contains("still loading"), "the page is asked of once it has read the file");
        CollectionAssert.AreEquivalent(new[] { "search_page", "show_search_results" }, page.Tools.Select(tool => tool.Name).ToArray(),
                                       "the inspector's own tools are those of a page that can be searched");
    });

    [TestMethod]
    [AgentCovers("context:Executable")]
    public void TheModelIsToldWhyAFileThatIsNotAProgramCouldNotBeRead() => UiTurns.OnUi(async () =>
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("agent-").FullName, "notes.exe");
        File.WriteAllText(path, "These are notes, not a program.");
        using var page = await OpenedPage.OpenAsync(new PageSample("Executable", new Dictionary<string, string> { ["path"] = path }));

        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("Not a program."));

        Assert.IsFalse(string.IsNullOrWhiteSpace(ModelOf(page).LoadError));
        StringAssert.Contains(asked.Instructions(), $"notes.exe: {ModelOf(page).LoadError}");
    });

    [TestMethod]
    [AgentCovers("tool:Executable/search_page")]
    public void SearchPage_GivesTheModelRowsOfTheReport_AndLeavesWhatTheUserSeesAlone() => AgentTest.OnUi(PageSamples.Executable(), async page =>
    {
        var run = await page.CalledAsync("search_page", new JsonObject { ["query"] = "Machine" });

        run.AssertCalledOnce("search_page");
        StringAssert.Contains(run.AnswerToStep(0), "Machine");
        Assert.IsFalse(run.AnswerToStep(0).Contains("No matches"));
        Assert.IsFalse(ModelOf(page).IsSearchActive, "searching to look is not searching to show");
    });

    [TestMethod]
    [AgentCovers("tool:Executable/show_search_results")]
    public void ShowSearchResults_MarksForTheUserTheRowsTheModelKept() => AgentTest.OnUi(PageSamples.Executable(), async page =>
    {
        var model = ModelPlays.Deciding((step, lastAnswer) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Machine"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", $$"""{"ids":["{{Regex.Match(lastAnswer, @"id=(.+?)(?= \||\n|$)").Groups[1].Value}}"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me the machine.", model);

        StringAssert.Contains(run.AnswerToStep(1), "Showing 1 result(s)");
        Assert.AreEqual(1, ModelOf(page).SearchMatchCount);
    });
}
