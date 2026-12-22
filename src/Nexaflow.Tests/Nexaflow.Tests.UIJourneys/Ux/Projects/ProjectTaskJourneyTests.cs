using System.IO;
using System.Linq;
using System.Text.Json;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// A task handed to the assistant from a backlog item and run in the app, the model a loopback one saying what this journey gives it:
/// a file it may make is made, a file it would delete waits to be allowed, a run is stopped, and what was done is looked over. Each
/// project folder is this journey's own.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("projects")]
public class ProjectTaskJourneyTests : OptionsOverlayJourney
{
    private readonly LoopbackModel _model = new();
    private string _project = string.Empty;

    protected override void SeedConfig(string configDir)
    {
        var root = TestTemp.CreateSubdirectory("ux-project-tasks-").FullName;
        _project = Path.Combine(root, "projects", "Garden");
        var items = Directory.CreateDirectory(Path.Combine(_project, ".nf", "items")).FullName;
        File.WriteAllText(Path.Combine(_project, ".nf", "project.json"),
            """{ "SchemaVersion": 3, "Id": "a1fa0000-0000-0000-0000-000000000003", "Name": "Garden", "Description": "A garden." }""");
        File.WriteAllText(Path.Combine(items, "00000000-0000-0000-0000-000000000001.md"), "---\ntitle: Tidy the shed\nstatus: NotStarted\nrank: 1024\n---\nMake a list.");
        foreach (var file in new[] { "old-one.txt", "old-two.txt" }) File.WriteAllText(Path.Combine(_project, file), "old");

        var config = Directory.CreateDirectory(Path.Combine(configDir, "Contexts", "Default", "projects")).FullName;
        File.WriteAllText(Path.Combine(config, "config_0.0.0.1.json"), JsonSerializer.Serialize(new
        {
            EnableProjects = true, ProjectDirectory = Path.Combine(root, "projects"), ShelfDirectory = Path.Combine(root, "shelf"), ArchiveDirectory = Path.Combine(root, "archive"),
        }));
        _model.Seed(configDir);
    }

    [TestCleanup]
    public void StopModel() => _model.Dispose();

    [TestMethod]
    [JourneyCovers("node:projects-task-runner")]
    [JourneyCovers("node:projects-task-store")]
    [SecondLaunch(SecondLaunchReason.SecondState, "a workspace that starts with Projects on and a model answering; the settings journey starts with neither, and turns Projects on itself")]
    public void A_task_does_what_it_may_asks_for_the_rest_and_is_looked_over()
    {
        _model.Says(
            LoopbackModel.Calls("create_text_file", new { name = "shed-list.txt", content = "spade" }),
            LoopbackModel.Calls("delete_file", new { name = "old-one.txt" }),
            LoopbackModel.Calls("delete_file", new { name = "old-two.txt" }),
            "I made the list.");

        RunStep("a task is made from a backlog item, run, answered and looked over", () =>
        {
            Check("the project opens", () => OpenPageViaSlash("projects", "ProjectsView") is not null && Picked("Garden")
                                             && PressNth("Projects_OpenProject", 0) && WaitForId("ProjectDetailView", 10) is not null);
            CheckDoes("its backlog", "Projects_Tab_Backlog", () => WaitForName("Tidy the shed", 5) is not null);
            Check("the item is picked", () => Picked("Tidy the shed") && WaitForId("Projects_Detail_MakeTask", 5) is not null);
            SetUp();
            RunAndAnswer();
            LookOver();
            RunRefusedThenStopped();
            CheckDoes("Delete asks first", "Projects_Tasks_Delete", () => WaitForId("Chrome_ConfirmOk", 5) is not null);
            CheckDoes("and deletes the task", "Chrome_ConfirmOk", () => WaitForFs(() => Files("tasks", "*.md") == 0, 5));
        });
        AssertJourney();
    }

    private void SetUp()
    {
        CheckDoes("Make a task begins one", "Projects_Detail_MakeTask", () => WaitForId("Projects_Tasks_Title", 5) is not null);
        CheckPresent("the tasks tab", "Projects_Tab_Tasks");
        CheckPresent("the tasks", "Projects_Tasks_List");
        CheckPresent("a new one", "Projects_Tasks_New");
        CheckPresent("leave to change the backlog", "Projects_Tasks_MayBacklog");
        CheckPresent("leave to write plans", "Projects_Tasks_MayPlans");
        CheckPresent("its minutes", "Projects_Tasks_Minutes");
        CheckPresent("its steps", "Projects_Tasks_Steps");
        Check("it is given leave to change files", () => SetToggle("Projects_Tasks_MayFiles", true));
        CheckDoes("Save keeps it as a file", "Projects_Tasks_Save", () => WaitForFs(() => Files("tasks", "*.md") == 1, 5));
    }

    private void RunAndAnswer()
    {
        CheckDoes("Start runs it, and it makes the file it may", "Projects_Tasks_Start", () => WaitForFs(() => Has("shed-list.txt"), 30), 15);
        Check("deleting waits to be allowed", () => WaitForId("Projects_Tasks_Allow", 20) is not null && Has("old-one.txt"));
        CheckPresent("or allowed for the run", "Projects_Tasks_AllowAlways");
        CheckPresent("or refused", "Projects_Tasks_Refuse");
        CheckPresent("it can be stopped", "Projects_Tasks_Stop");
        CheckPresent("from the status area too", "Projects_TaskRemote_Stop");
        CheckDoes("which leads to the project", "Projects_TaskRemote_Show", () => WaitForId("ProjectDetailView", 5) is not null);
        CheckDoes("the overview says it waits", "Projects_Tab_Overview", () => WaitForId("Projects_Overview_OpenTask", 5) is not null);
        CheckDoes("and leads to it", "Projects_Overview_OpenTask", () => WaitForId("Projects_Tasks_AllowAlways", 5) is not null);
        CheckDoes("allowed for the run, it deletes that file and the next unasked", "Projects_Tasks_AllowAlways",
                  () => WaitForFs(() => !Has("old-one.txt") && !Has("old-two.txt"), 30));
    }

    private void LookOver()
    {
        Check("it ends, to be looked over", () => WaitForId("Projects_Tasks_Reviewed", 30) is not null);
        CheckPresent("its runs", "Projects_Tasks_Runs");
        CheckDoes("Mark as reviewed says it was", "Projects_Tasks_Reviewed", () => WaitForGone("Projects_Tasks_Reviewed", 5));
    }

    private void RunRefusedThenStopped()
    {
        _model.Says(LoopbackModel.Calls("delete_file", new { name = "shed-list.txt" }), LoopbackModel.Calls("rename_file", new { name = "shed-list.txt", new_name = "list.txt" }),
                    LoopbackModel.Calls("delete_file", new { name = "list.txt" }));
        CheckDoes("started again, it asks again", "Projects_Tasks_Start", () => WaitForId("Projects_Tasks_Refuse", 30) is not null, 15);
        CheckDoes("refused, it leaves the file, does what it may, and asks for the next", "Projects_Tasks_Refuse",
                  () => WaitForFs(() => Has("list.txt"), 30) && WaitForId("Projects_Tasks_Allow", 30) is not null);
        CheckDoes("Stop ends it where it is", "Projects_Tasks_Stop", () => WaitForId("Projects_Tasks_Reviewed", 20) is not null && Has("list.txt"));
    }

    private bool Has(string file) => File.Exists(Path.Combine(_project, file));

    private int Files(string folder, string pattern) =>
        Directory.Exists(Path.Combine(_project, ".nf", folder)) ? Directory.GetFiles(Path.Combine(_project, ".nf", folder), pattern).Length : 0;

    /// <summary>The row named <paramref name="name"/> pressed, to pick it out.</summary>
    private bool Picked(string name)
    {
        if (WaitForName(name, 5) is not { } row) return false;
        row.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
