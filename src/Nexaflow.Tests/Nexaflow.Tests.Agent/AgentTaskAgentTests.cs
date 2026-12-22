using System.IO;
using System.Text.Json.Nodes;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Session.Models;
using Nexaflow.Tests.Runtimes;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// A project's task run by the app's own agent loop over the project's own pages, against a scripted model: what the task may do is
/// done to the project's files, what it may not waits, and it may take the steps it was given.
/// </summary>
[TestClass]
[DoNotParallelize]
public class AgentTaskAgentTests
{
    private static string Block(string tool, JsonObject arguments) => ScriptedLlmProvider.ToolBlock(tool, arguments.ToJsonString());

    private static string Create(string name) => Block("create_text_file", new JsonObject { ["name"] = name, ["content"] = "made" });

    /// <summary>Starts a task over a project of its own, the model saying <paramref name="replies"/> in turn.</summary>
    private static (LiveTaskRun Run, AgentTaskRunner Runner, ProjectsConfig Config, ScriptedLlmProvider Model) Started(AgentTask task, params string[] replies)
    {
        var config  = ProjectFixture.Create();
        var ops     = new ProjectOperations(config);
        File.WriteAllText(Path.Combine(ProjectFixture.FolderOf(config), "notes.txt"), "old");
        WorkspaceRuntime runtime = TestRuntimes.Unstarted();
        var model   = new ScriptedLlmProvider(replies);
        var runner  = new AgentTaskRunner(new DoubledShell().Over(runtime.ShellServices), AgentServices.Configured(runtime.AiService, model));
        var run     = runner.Start(ops, ProjectFixture.Folder, new AgentTasks(ops, ProjectFixture.Folder).Save(task));
        Assert.IsNotNull(run);
        return (run, runner, config, model);
    }

    private static async Task Until(Func<bool> done, string because)
    {
        for (var i = 0; i < 600 && !done(); i++) await Task.Delay(50);
        Assert.IsTrue(done(), because);
    }

    [TestMethod]
    [CoversNode("projects-task-runner")]
    public void ATask_ChangesTheProjectsFilesAsItMay_AndDeletesNoneUntilThePersonAllows() => UiTurns.OnUi(async () =>
    {
        var (run, runner, config, model) = Started(
            new AgentTask { Title = "Tidy", Text = "Tidy the notes.", May = new HashSet<TaskPermission> { TaskPermission.Files } },
            Create("tidy.txt"), Block("delete_file", new JsonObject { ["name"] = "notes.txt" }), "I made tidy.txt and left the notes.");
        var folder = ProjectFixture.FolderOf(config);

        await Until(() => run.Record.State == TaskRunState.Waiting, "deleting waits for the person");
        Assert.AreEqual("made", File.ReadAllText(Path.Combine(folder, "tidy.txt")), "what it may do is done");
        Assert.AreEqual("delete_file", run.Record.Question!.Calls.Single().Tool);
        run.Answer(allow: false);

        await Until(() => runner.RunningIn(folder) is null, "it ends");
        Assert.AreEqual((TaskRunState.Finished, "I made tidy.txt and left the notes."), (run.Record.State, run.Record.Report));
        Assert.IsTrue(File.Exists(Path.Combine(folder, "notes.txt")));
        CollectionAssert.Contains(run.Record.Files, "tidy.txt");
        StringAssert.Contains(model.SystemPrompts[0], "by yourself on a task", "it is told nobody is there");
        StringAssert.Contains(model.SystemPrompts[0], "Survey the sites", "and what the project holds");
    });

    [TestMethod]
    [CoversNode("projects-task-runner")]
    public void ATask_GivenNoLeaveToTouchFiles_AsksBeforeTheFirst() => UiTurns.OnUi(async () =>
    {
        var (run, runner, config, _) = Started(new AgentTask { Title = "Look", Text = "Look around." }, Create("made.txt"), "Done.");
        var folder = ProjectFixture.FolderOf(config);

        await Until(() => run.Record.State == TaskRunState.Waiting, "creating a file waits for the person");
        Assert.IsFalse(File.Exists(Path.Combine(folder, "made.txt")));
        run.Stop();

        await Until(() => runner.RunningIn(folder) is null, "it stops while it waits");
        Assert.AreEqual(TaskRunState.Stopped, run.Record.State);
        Assert.IsFalse(File.Exists(Path.Combine(folder, "made.txt")));
    });

    [TestMethod]
    [CoversNode("projects-task-runner")]
    [DataRow(40, 25, TaskRunState.Finished, DisplayName = "more than a request is given")]
    [DataRow(4, 4, TaskRunState.LimitReached, DisplayName = "no more than its own")]
    public void ATask_TakesTheStepsItWasGiven(int given, int taken, TaskRunState ended) => UiTurns.OnUi(async () =>
    {
        var (run, runner, config, _) = Started(
            new AgentTask { Title = "Many", Text = "Make many.", May = new HashSet<TaskPermission> { TaskPermission.Files }, Steps = given },
            [.. Enumerable.Range(0, 25).Select(i => Create($"made-{i}.txt")), "Done."]);
        var folder = ProjectFixture.FolderOf(config);

        await Until(() => runner.RunningIn(folder) is null, "it ends");

        Assert.AreEqual((ended, taken), (run.Record.State, run.Record.Steps));
        Assert.AreEqual("", string.Join("\n", run.Record.Calls.Where(call => call.Failed).Select(call => $"{call.Tool}: {call.Summary}")), "every call did what it says");
        Assert.AreEqual(taken, Directory.GetFiles(folder, "made-*.txt").Length);
    });
}
