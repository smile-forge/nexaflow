using System.IO;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects;
using Nexaflow.Features.Projects.Model;
using Nexaflow.Features.Projects.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Projects;

/// <summary>Tasks the assistant runs by itself: what each may do unasked, what waits for the person, its limits, and the record it
/// leaves. The assistant is a double that drives the run as the agent loop does. Each test works in its own temp folder.</summary>
[TestClass]
public class AgentTaskTests
{
    private ProjectsConfig _config = null!;
    private ProjectOperations _ops = null!;
    private AgentTasks _tasks = null!;
    private string _project = string.Empty;
    private IShellServices _shell = null!;
    private IAIService _ai = null!;
    private AgentTaskRunner _runner = null!;
    private Action _second = null!;

    [TestInitialize]
    public void Setup()
    {
        var root = TestTemp.CreateSubdirectory("proj-tasks-").FullName;
        _config  = new ProjectsConfig { EnableProjects = true, ProjectDirectory = root };
        _ops     = new ProjectOperations(_config);
        _tasks   = new AgentTasks(_ops, "alpha");
        _project = Directory.CreateDirectory(Path.Combine(root, "alpha")).FullName;

        _shell = Substitute.For<IShellServices>();
        _shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        _shell.CreateUiTimer(Arg.Any<TimeSpan>(), Arg.Do<Action>(tick => _second = tick), Arg.Any<UiTimerPriority>()).Returns(Substitute.For<IUiTimer>());
        _ai = Substitute.For<IAIService>();
        _ai.RestoreContextPages(Arg.Any<ConversationRecord>()).Returns([]);
        _runner = new AgentTaskRunner(_shell, _ai);
    }

    /// <summary>What the assistant does with a run, given what stands for the person, and what stops it.</summary>
    private void Assistant(Func<IAIResponseHandler, CancellationToken, Task<string?>> works) =>
        _ai.RunAgentAsync(Arg.Any<IPageViewModel?>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<IAIResponseHandler>(), Arg.Any<CancellationToken>())
           .Returns(async call => await works(call.Arg<IAIResponseHandler>(), call.Arg<CancellationToken>()) is { } said ? AiResponse.AsMessage(said, []) : null);

    private AgentTask Task_(params TaskPermission[] may) => _tasks.Save(new AgentTask { Title = "Tidy", Text = "Tidy up.", May = may.ToHashSet(), Minutes = 1, Steps = 10 });

    private static ToolCall Call(string tool) => new(tool, new JsonObject { ["name"] = "a.txt" });

    private async Task<AgentTaskRun> Ended()
    {
        for (var i = 0; i < 500 && _runner.RunningIn(_project) is not null; i++) await Task.Delay(10);
        Assert.IsNull(_runner.RunningIn(_project), "the run ends");
        return _tasks.Runs()[0];
    }

    [TestMethod]
    [CoversNode("projects-functionality")]
    public void ATask_ReadsBackAsKept_AndAWordItDoesNotKnowAllowsNothing()
    {
        var kept = _tasks.Save(new AgentTask { Title = "Tidy", Text = "Do it.\n", May = new HashSet<TaskPermission> { TaskPermission.Files, TaskPermission.Backlog }, Minutes = 5, Steps = 7 });
        var path = Path.Combine(ProjectStore.TasksFolderOf(_project), $"{kept.Id}.md");
        File.WriteAllText(path, File.ReadAllText(path).Replace("may: backlog, files", "may: files, everything, 7"));

        var read = _tasks.Read().Tasks.Single();

        Assert.AreEqual(("Tidy", "Do it.\n", 5, 7), (read.Title, read.Text, read.Minutes, read.Steps));
        CollectionAssert.AreEqual(new[] { TaskPermission.Files }, read.May.ToArray());
    }

    [TestMethod]
    [CoversNode("projects-functionality")]
    public async Task WhatTheTaskMayDo_IsDoneUnasked_AndEverythingElseWaitsForThePerson()
    {
        var answers = new List<bool>();
        Assistant(async (person, ct) =>
        {
            answers.Add(await person.RequestToolBatchApprovalAsync("", [Call("create_text_file"), Call("file_tools")], ct));
            answers.Add(await person.RequestToolBatchApprovalAsync("It is a duplicate.", [Call("create_text_file"), Call("delete_file")], ct));
            answers.Add(await person.RequestToolBatchApprovalAsync("", [Call("set_rule")], ct));
            answers.Add(await person.RequestToolBatchApprovalAsync("", [Call("set_rule")], ct));
            answers.Add(await person.RequestPlanApprovalAsync(new ClientPlan { Title = "Do anything" }, ct));
            return "Done.";
        });

        var run = _runner.Start(_ops, "alpha", Task_(TaskPermission.Files))!;
        Assert.AreEqual(TaskRunState.Waiting, run.Record.State);
        Assert.AreEqual(("It is a duplicate.", "delete_file"), (run.Record.Question!.Why, run.Record.Question.Calls.Single().Tool), "only what is not allowed is asked");
        Assert.AreEqual(TaskRunState.Waiting, _tasks.Runs()[0].State, "the question is on disk");
        _shell.Received(1).ShowNotification(Arg.Any<string>());

        run.Answer(allow: false);
        for (var i = 0; i < 200 && run.Record.Question is null; i++) await Task.Delay(5);
        run.Answer(allow: true, always: true);
        var ended = await Ended();

        CollectionAssert.AreEqual(new[] { true, false, true, true, false }, answers, "allowed; refused; allowed for the run; so not asked again; a plan never");
        Assert.AreEqual((TaskRunState.Finished, "Done."), (ended.State, ended.Report));
        Assert.IsTrue(ended.NeedsPerson, "not looked over yet");
        CollectionAssert.AreEqual(new[] { ProjectChangeKind.TaskAdded, ProjectChangeKind.TaskStarted, ProjectChangeKind.TaskEnded }, _ops.GetActivity("alpha").Select(entry => entry.Kind).ToArray());
    }

    [TestMethod]
    [CoversNode("projects-functionality")]
    public async Task ARun_StopsAtItsTime_WaitingNotCounted_AndIsToldToFinishBefore()
    {
        var told = new List<string>();
        var asked = new TaskCompletionSource();
        Assistant(async (person, ct) =>
        {
            await person.RequestToolBatchApprovalAsync("", [Call("delete_file")], ct);
            asked.SetResult();
            try { await Task.Delay(Timeout.Infinite, ct); }
            catch (OperationCanceledException) { told.AddRange(person.TakeInterjections()); told.AddRange(person.TakeInterjections()); }
            return null;
        });

        var run = _runner.Start(_ops, "alpha", Task_())!;
        for (var i = 0; i < 500; i++) _second();
        Assert.AreEqual(0, run.Record.Worked, "a run that waits uses no time");
        run.Answer(true);
        await asked.Task;
        for (var i = 0; i < 60; i++) _second();

        var ended = await Ended();
        Assert.AreEqual((TaskRunState.LimitReached, 60), (ended.State, ended.Worked));
        Assert.AreEqual(1, told.Count, "told once");
    }

    [TestMethod]
    [CoversNode("projects-functionality")]
    public async Task ARunsRecord_SaysWhatItDidAndWhichFilesChanged_AndAStoppedOneSaysSo()
    {
        Directory.CreateDirectory(Path.Combine(_project, "docs"));
        File.WriteAllText(Path.Combine(_project, "old.txt"), "x");
        File.SetLastWriteTimeUtc(Path.Combine(_project, "old.txt"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        File.SetCreationTimeUtc(Path.Combine(_project, "old.txt"), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Assistant(async (person, ct) =>
        {
            person.OnToolBatchStarting([Call("create_text_file")]);
            File.WriteAllText(Path.Combine(_project, "docs", "new.md"), "x");
            person.OnToolBatchFinished([new ToolRunResult("create_text_file", ToolResult.Ok("created new.md"))]);
            await Task.Delay(Timeout.Infinite, ct);
            return null;
        });

        var run = _runner.Start(_ops, "alpha", Task_(TaskPermission.Files))!;
        Assert.IsNull(_runner.Start(_ops, "alpha", Task_()), "one at a time");
        Assert.IsNull(new AgentTaskRunner(_shell, _ai).Start(_ops, "alpha", Task_()), "in another Nexaflow too");
        run.Stop();

        var ended = await Ended();
        Assert.AreEqual((TaskRunState.Stopped, 1), (ended.State, ended.Steps));
        Assert.AreEqual(("create_text_file", "created new.md", false), (ended.Calls.Single().Tool, ended.Calls.Single().Summary, ended.Calls.Single().Failed));
        CollectionAssert.AreEqual(new[] { "docs/new.md" }, ended.Files);
    }

    [TestMethod]
    [CoversNode("projects-functionality")]
    public async Task ARunLeftLiveByANexaflowThatHasGone_IsInterrupted_AndOneNoModelAnsweredFailed()
    {
        _tasks.Save(new AgentTaskRun { Title = "Left", State = TaskRunState.Waiting, Started = DateTime.UtcNow.AddHours(-1), Question = new TaskQuestion(DateTime.UtcNow, "?", []) });
        var left = _tasks.Runs().Single();
        Assert.AreEqual(TaskRunState.Interrupted, left.State);
        Assert.IsNull(left.Question);

        Assistant((_, _) => Task.FromResult<string?>(null));
        _runner.Start(_ops, "alpha", Task_());
        Assert.AreEqual(TaskRunState.Failed, (await Ended()).State);
    }

    [TestMethod]
    [CoversNode("projects-detail")]
    public async Task TheTasksTab_StartsWhatIsSaved_AnswersIt_AndTheOverviewListsItUntilItIsLookedOver()
    {
        var item = _ops.AddToDo("alpha", "Clean up", "The old notes.");
        Assistant(async (person, ct) => await person.RequestToolBatchApprovalAsync("", [Call("delete_file")], ct) ? "Deleted it." : "Left it.");
        var page = new ProjectDetailViewModel(_ops, _config, "alpha", _shell, _ai, runner: _runner);
        var tab  = page.Tasks;

        page.MakeTaskCommand.Execute(page.Backlog.Single());
        Assert.AreEqual(ProjectDetailViewModel.TasksTab, page.SelectedTabIndex);
        StringAssert.Contains(tab.Selected!.TextDocument.ToString(), "The old notes.");
        Assert.IsFalse(tab.StartTaskCommand.CanExecute(null), "not until the person has saved it");
        tab.SaveTaskCommand.Execute(null);
        Assert.AreEqual(item, _tasks.Read().Tasks.Single().Item);
        Assert.AreEqual(0, _tasks.Read().Tasks.Single().May.Count, "a new task may do nothing unasked");

        tab.StartTaskCommand.Execute(null);
        Assert.IsFalse(tab.StartTaskCommand.CanExecute(null), "one at a time");
        Assert.IsTrue(tab.SelectedRun!.IsWaiting);
        StringAssert.Contains(tab.SelectedRun.Asked, "delete_file");
        page.SelectedTabIndex = ProjectDetailViewModel.OverviewTab;
        page.Overview.OpenTaskCommand.Execute(page.Overview.ForYou.Single());
        Assert.AreEqual(ProjectDetailViewModel.TasksTab, page.SelectedTabIndex);

        tab.RefuseCommand.Execute(null);
        await Ended();
        page.ReadAgain();
        Assert.AreEqual("Left it.", tab.SelectedRun!.Report.ToString());
        Assert.IsTrue(tab.SelectedRun.NeedsReview);

        tab.MarkReviewedCommand.Execute(null);
        Assert.IsTrue(_tasks.Runs().Single().Reviewed);
        page.SelectedTabIndex = ProjectDetailViewModel.OverviewTab;
        Assert.IsFalse(page.Overview.HasForYou);
    }

    [TestMethod]
    [CoversNode("projects-ai-act")]
    public async Task TheAssistant_WritesATaskForThePersonToStart_AndReadsHowItWent()
    {
        var page = new ProjectDetailViewModel(_ops, _config, "alpha", runner: _runner);
        Task<ToolResult> Use(string tool, JsonObject args) => page.GetClientTools().Single(one => one.Name == tool).InvokeAsync(args, CancellationToken.None);

        Assert.IsTrue((await Use("write_task", new() { ["title"] = "Tidy", ["text"] = "Tidy.", ["may"] = "delete" })).IsError);
        Assert.IsFalse((await Use("write_task", new() { ["title"] = "Tidy", ["text"] = "Tidy.", ["may"] = "files, plans", ["minutes"] = "5" })).IsError);
        var task = _tasks.Read().Tasks.Single();
        CollectionAssert.AreEquivalent(new[] { TaskPermission.Files, TaskPermission.Plans }, task.May.ToArray());
        Assert.AreEqual((5, AgentTask.UsualSteps, ProjectActor.Agent), (task.Minutes, task.Steps, task.By));
        Assert.IsFalse(page.GetClientTools().Any(tool => tool.Name.Contains("start") || tool.Name.Contains("run_task")), "starting one is the person's");

        _tasks.Save(new AgentTaskRun { Task = task.Id, Title = "Tidy", State = TaskRunState.Finished, Started = DateTime.UtcNow, Report = "All tidy.", Files = ["a.txt"] });
        var read = (await Use("read_tasks", new() { ["task"] = "Tidy" })).ModelText;
        StringAssert.Contains(read, "All tidy.");
        StringAssert.Contains(read, "not looked over yet");
    }
}
