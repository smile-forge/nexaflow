using System.Text.Json.Nodes;

using Avalonia.Controls;
using Avalonia.Controls.Primitives;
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

    /// <summary>Two list pages, each over a projects folder of its own (a move changes the folders), with a project on the shelf of each.</summary>
    private static async Task<(OpenedPage Hand, OpenedPage Agent, ProjectsConfig HandConfig, ProjectsConfig AgentConfig)> TwoWorldsAsync()
    {
        var (handConfig, agentConfig) = (Seeded(), Seeded());
        var byHand  = await OpenedPage.OpenAsync(PageSamples.ProjectList(handConfig));
        var byAgent = await OpenedPage.OpenAsync(PageSamples.ProjectList(agentConfig));
        return (byHand, byAgent, handConfig, agentConfig);

        static ProjectsConfig Seeded()
        {
            var config = ProjectFixture.Create();
            ProjectFixture.Add(config, "borealis", "Borealis", "Lights the northern yard.");
            ProjectFixture.Add(new ProjectsConfig { ProjectDirectory = config.ShelfDirectory }, "dusty", "Dusty", "Put aside for now.");
            Directory.CreateDirectory(config.ArchiveDirectory);   // the folder a project is archived into is the person's to have made
            return config;
        }
    }

    private static string[] Names(OpenedPage page) => [.. Model(page).Projects.Select(p => p.FolderName).Order()];

    private static void Select(OpenedPage page, string folder) => page.Pick("Projects_List", Model(page).Projects.Single(p => p.FolderName == folder));

    private static void ShowBucketByHand(OpenedPage page, string tab)
    {
        page.Named<TabStripItem>(tab).IsSelected = true;
        page.Settle();
    }

    [TestMethod]
    [AgentCovers("tool:Projects/set_project_bucket")]
    [AgentCovers("action:Projects/Projects_BucketProjects")]
    [AgentCovers("action:Projects/Projects_BucketShelf")]
    [AgentCovers("action:Projects/Projects_BucketArchive")]
    [CoversNode("projects-ai-act-set-project-bucket")]
    public void SetProjectBucket_ListsTheBucketAsTheTabsDo() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _, _) = await TwoWorldsAsync();
        using var _ = byHand;
        using var __ = byAgent;

        foreach (var (tab, bucket) in new[] { ("Projects_BucketShelf", "shelf"), ("Projects_BucketArchive", "archive"), ("Projects_BucketProjects", "projects") })
        {
            ShowBucketByHand(byHand, tab);
            var run = await byAgent.CalledAsync("set_project_bucket", new JsonObject { ["bucket"] = bucket });

            run.AssertCalledOnce("set_project_bucket");
            Assert.AreEqual(0, run.Approver.BatchRequests, "choosing what the list shows runs without asking");
            Assert.AreEqual(Model(byHand).SelectedBucket, Model(byAgent).SelectedBucket, bucket);
            CollectionAssert.AreEqual(Names(byHand), Names(byAgent), bucket);
            Assert.AreEqual(byHand.Context, byAgent.Context, bucket);
        }
        StringAssert.Contains(byAgent.Context, "Borealis");

        var wrong = await byAgent.CalledAsync("set_project_bucket", new JsonObject { ["bucket"] = "attic" });
        StringAssert.Contains(wrong.AnswerToStep(0), "projects, shelf or archive");
    });

    [TestMethod]
    [AgentCovers("tool:Projects/archive_project")]
    [AgentCovers("action:Projects/Projects_Archive")]
    [CoversNode("projects-ai-act-archive-project")]
    public void ArchiveProject_PutsTheProjectAwayAsTheArchiveButtonDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, handConfig, agentConfig) = await TwoWorldsAsync();
        using var _ = byHand;
        using var __ = byAgent;
        var atlas = new JsonObject { ["project"] = "atlas" };

        await byAgent.CalledAsync("archive_project", (JsonObject)atlas.DeepClone(), approver: new RecordingApprover { BatchResult = false });
        CollectionAssert.AreEqual(new[] { "atlas", "borealis" }, Names(byAgent), "a declined move moves nothing");

        Select(byHand, "atlas");
        byHand.Press("Projects_Archive");
        await byHand.SettleUntilAsync(() => !Model(byHand).IsMoving && Names(byHand).Length == 1, "the project is put away", 400);
        var run = await byAgent.CalledAsync("archive_project", atlas);

        run.AssertCalledOnce("archive_project");
        Assert.AreEqual(1, run.Approver.BatchRequests, "a project's folder moving is put to the user first");
        CollectionAssert.AreEqual(new[] { "borealis" }, Names(byAgent));
        CollectionAssert.AreEqual(Names(byHand), Names(byAgent));
        Assert.AreEqual(byHand.Context, byAgent.Context);
        Assert.IsTrue(Directory.Exists(Path.Combine(handConfig.ArchiveDirectory, "atlas")));
        Assert.IsTrue(Directory.Exists(Path.Combine(agentConfig.ArchiveDirectory, "atlas")), "the folder arrives in the archive");
        Assert.IsFalse(Directory.Exists(Path.Combine(agentConfig.ProjectDirectory, "atlas")), "and leaves the projects folder");

        var away = await byAgent.CalledAsync("archive_project", new JsonObject { ["project"] = "borealis" });
        Assert.AreEqual(1, away.Approver.BatchRequests);
        Assert.AreEqual(0, Names(byAgent).Length);

        ShowBucketByHand(byAgent, "Projects_BucketArchive");
        var already = await byAgent.CalledAsync("archive_project", new JsonObject { ["project"] = "atlas" });
        StringAssert.Contains(already.AnswerToStep(0), "Only a project among the active projects");
    });

    [TestMethod]
    [AgentCovers("tool:Projects/shelve_project")]
    [AgentCovers("tool:Projects/reactivate_project")]
    [AgentCovers("action:Projects/Projects_Shelf")]
    [AgentCovers("action:Projects/Projects_Reactivate")]
    [CoversNode("projects-ai-act-shelve-project")]
    [CoversNode("projects-ai-act-reactivate-project")]
    public void ShelveAndReactivate_MoveTheProjectAsTheShelfAndReactivateButtonsDo_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (byHand, byAgent, _, agentConfig) = await TwoWorldsAsync();
        using var _ = byHand;
        using var __ = byAgent;
        var atlas = new JsonObject { ["project"] = "atlas" };

        await byAgent.CalledAsync("shelve_project", (JsonObject)atlas.DeepClone(), approver: new RecordingApprover { BatchResult = false });
        CollectionAssert.AreEqual(new[] { "atlas", "borealis" }, Names(byAgent), "a declined move moves nothing");

        Select(byHand, "atlas");
        byHand.Press("Projects_Shelf");
        await byHand.SettleUntilAsync(() => !Model(byHand).IsMoving && Names(byHand).Length == 1, "the project is shelved", 400);
        var shelved = await byAgent.CalledAsync("shelve_project", (JsonObject)atlas.DeepClone());

        shelved.AssertCalledOnce("shelve_project");
        Assert.AreEqual(1, shelved.Approver.BatchRequests);
        CollectionAssert.AreEqual(Names(byHand), Names(byAgent));
        Assert.IsTrue(Directory.Exists(Path.Combine(agentConfig.ShelfDirectory, "atlas")));

        ShowBucketByHand(byHand, "Projects_BucketShelf");
        await byAgent.CalledAsync("set_project_bucket", new JsonObject { ["bucket"] = "shelf" });
        Select(byHand, "atlas");
        byHand.Press("Projects_Reactivate");
        await byHand.SettleUntilAsync(() => !Model(byHand).IsMoving && Names(byHand).Length == 1, "the project is brought back", 400);
        var back = await byAgent.CalledAsync("reactivate_project", atlas);

        back.AssertCalledOnce("reactivate_project");
        Assert.AreEqual(1, back.Approver.BatchRequests);
        CollectionAssert.AreEqual(new[] { "dusty" }, Names(byAgent), "what is left on the shelf");
        CollectionAssert.AreEqual(Names(byHand), Names(byAgent));
        Assert.AreEqual(byHand.Context, byAgent.Context);
        Assert.IsTrue(Directory.Exists(Path.Combine(agentConfig.ProjectDirectory, "atlas")), "the folder is among the active projects again");

        var active = await byAgent.CalledAsync("set_project_bucket", new JsonObject { ["bucket"] = "projects" });
        var notAway = await byAgent.CalledAsync("reactivate_project", atlas);
        StringAssert.Contains(notAway.AnswerToStep(0), "already active");
    });
}
