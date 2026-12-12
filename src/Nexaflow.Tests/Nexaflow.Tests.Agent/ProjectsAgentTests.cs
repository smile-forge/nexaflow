using System.Text.Json.Nodes;

using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the Projects page, over a projects folder of the test's own (<see cref="ProjectFixture"/>): what the model is
/// told of the list, the tools that read it, and the search. The user's projects are not read.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("projects-ai-act-list-projects")]
public class ProjectsAgentTests
{
    private static void OnUi(Func<OpenedPage, ProjectsConfig, Task> body)
    {
        var config = ProjectFixture.Create();
        ProjectOperations.SaveProjectAt(Path.Combine(config.ProjectDirectory, "borealis"),
                                        new ProjectInfo { Name = "Borealis", Description = "Lights the northern yard." });
        AgentTest.OnUi(PageSamples.ProjectList(config), page => body(page, config));
    }

    private static ProjectsViewModel Model(OpenedPage page) => (ProjectsViewModel)page.ViewModel;

    private static async Task<string> AnswerAsync(OpenedPage page, string tool, JsonObject? arguments = null)
    {
        var run = await page.CalledAsync(tool, arguments);
        run.AssertCalledOnce(tool);
        Assert.AreEqual(0, run.Approver.BatchRequests, $"{tool} runs without asking");
        return run.AnswerToStep(0);
    }

    [TestMethod]
    [AgentCovers("context:Projects")]
    [CoversNode("projects-ai-context-list")]
    public void TheModelIsToldWhichProjectsAreListed() => OnUi(async (page, _) =>
    {
        var asked = await page.AskAsync("What are we working on?", ModelPlays.Answering("Two projects."));

        StringAssert.Contains(asked.Instructions(), page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(page.Context, "Atlas");
        StringAssert.Contains(page.Context, "Borealis");
    });

    [TestMethod]
    [AgentCovers("tool:Projects/list_projects")]
    [CoversNode("projects-ai-act-list-projects")]
    public void ListProjects_NamesEveryProjectOfTheBucket() => OnUi(async (page, _) =>
    {
        var answer = await AnswerAsync(page, "list_projects");

        StringAssert.Contains(answer, "Atlas");
        StringAssert.Contains(answer, "Borealis");
    });

    [TestMethod]
    [AgentCovers("tool:Projects/read_project")]
    [CoversNode("projects-ai-act-read-project")]
    public void ReadProject_GivesTheProjectNamed_AndSaysWhenNoneIs() => OnUi(async (page, _) =>
    {
        var answer = await AnswerAsync(page, "read_project", new JsonObject { ["project"] = "atlas" });

        StringAssert.Contains(answer, "Maps the Contoso estate.");
        StringAssert.Contains(answer, "Survey the sites");
        StringAssert.Contains(answer, "Every site is on the map");

        var none = await AnswerAsync(page, "read_project", new JsonObject { ["project"] = "Cirrus" });

        StringAssert.Contains(none, "No project named 'Cirrus'");
    });

    [TestMethod]
    [AgentCovers("tool:Projects/list_projects")]
    [AgentCovers("context:Projects")]
    [CoversNode("projects-ai-act-list-projects")]
    public void WithProjectsOff_TheModelIsToldSo() => AgentTest.OnUi(PageSamples.ProjectList(new ProjectsConfig { EnableProjects = false }), async page =>
    {
        var answer = await AnswerAsync(page, "list_projects");

        StringAssert.Contains(answer, "disabled");
    });

    [TestMethod]
    [AgentCovers("tool:Projects/search_page")]
    [AgentCovers("tool:Projects/show_search_results")]
    [CoversNode("projects-search")]
    public void ASearch_NarrowsTheListToTheProjectsChosen() => OnUi(async (page, _) =>
    {
        var model = ModelPlays.Deciding((step, _) => step switch
        {
            0 => ScriptedLlmProvider.ToolBlock("search_page", """{"query":"Borealis"}"""),
            1 => ScriptedLlmProvider.ToolBlock("show_search_results", """{"ids":["borealis"]}"""),
            _ => "Done.",
        }, "search_page", "show_search_results");

        var run = await page.AskAsync("Show me Borealis.", model);

        StringAssert.Contains(run.AnswerToStep(0), "id=borealis");
        CollectionAssert.AreEqual(new[] { "borealis" }, Model(page).ShownProjects.Select(p => p.FolderName).ToArray());
    });
}
