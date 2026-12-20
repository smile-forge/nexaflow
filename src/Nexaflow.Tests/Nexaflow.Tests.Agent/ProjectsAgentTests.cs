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
        ProjectFixture.Add(config, "borealis", "Borealis", "Lights the northern yard.");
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

    /// <summary>Two list pages over one projects folder: one the person works, one the model.</summary>
    private static async Task<(OpenedPage Hand, OpenedPage Agent, ProjectsConfig Config)> TwoListsAsync()
    {
        var config = ProjectFixture.Create();
        ProjectFixture.Add(config, "borealis", "Borealis", "Lights the northern yard.");
        var byHand  = await OpenedPage.OpenAsync(PageSamples.ProjectList(config));
        var byAgent = await OpenedPage.OpenAsync(PageSamples.ProjectList(config));
        return (byHand, byAgent, config);
    }

    [TestMethod]
    [AgentCovers("tool:Projects/refresh_projects")]
    [AgentCovers("action:Projects/Projects_Refresh")]
    [CoversNode("projects-ai-act-refresh-projects")]
    public void RefreshProjects_ListsWhatIsOnDisk_AsTheRefreshButtonDoes() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, config) = await TwoListsAsync();
        using var _ = byHand;
        using var __ = byAgent;
        ProjectFixture.Add(config, "cirrus", "Cirrus", "Watches the sky.");
        Assert.AreEqual(2, Model(byAgent).Projects.Count, "a project added on disk is not listed until the folder is read again");

        byHand.Press("Projects_Refresh");
        var run = await byAgent.CalledAsync("refresh_projects");

        run.AssertCalledOnce("refresh_projects");
        Assert.AreEqual(0, run.Approver.BatchRequests, "refresh_projects runs without asking");
        Assert.AreEqual(3, Model(byAgent).Projects.Count);
        Assert.AreEqual(Model(byHand).Projects.Count, Model(byAgent).Projects.Count);
        Assert.AreEqual(byHand.Context, byAgent.Context);
        StringAssert.Contains(byAgent.Context, "Cirrus");
    });

    [TestMethod]
    [AgentCovers("tool:Projects/open_project")]
    [AgentCovers("tool:Projects/open_project_files")]
    [AgentCovers("action:Projects/Projects_OpenProject")]
    [AgentCovers("action:Projects/Projects_OpenFiles")]
    [CoversNode("projects-ai-act-open-project")]
    [CoversNode("projects-ai-act-open-project-files")]
    public void OpenProjectAndItsFiles_AskTheShellAsTheListsButtonsDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _) = await TwoListsAsync();
        using var _ = byHand;
        using var __ = byAgent;
        var (handOpened, agentOpened) = (new List<string>(), new List<string>());
        Model(byHand).OpenProjectRequested += path => handOpened.Add("page " + path);
        Model(byHand).OpenFilesRequested   += path => handOpened.Add("files " + path);
        Model(byAgent).OpenProjectRequested += path => agentOpened.Add("page " + path);
        Model(byAgent).OpenFilesRequested   += path => agentOpened.Add("files " + path);

        byHand.Press("Projects_OpenProject");
        byHand.Press("Projects_OpenFiles");
        var page = await byAgent.CalledAsync("open_project");
        var files = await byAgent.CalledAsync("open_project_files");

        page.AssertCalledOnce("open_project");
        files.AssertCalledOnce("open_project_files");
        Assert.AreEqual(0, page.Approver.BatchRequests + files.Approver.BatchRequests, "opening runs without asking");
        Assert.AreEqual(2, agentOpened.Count);
        CollectionAssert.AreEqual(handOpened, agentOpened);

        var named = await byAgent.CalledAsync("open_project", new JsonObject { ["project"] = "borealis" });
        StringAssert.Contains(named.AnswerToStep(0), "Borealis");
        StringAssert.EndsWith(agentOpened[^1], "borealis");
        var nobody = await byAgent.CalledAsync("open_project_files", new JsonObject { ["project"] = "Cirrus" });
        StringAssert.Contains(nobody.AnswerToStep(0), "No project named 'Cirrus'");
        Assert.AreEqual(3, agentOpened.Count, "a project there is none of opens nothing");
    });
}
