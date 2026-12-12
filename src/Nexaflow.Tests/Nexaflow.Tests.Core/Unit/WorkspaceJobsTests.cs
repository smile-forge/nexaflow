using Nexaflow.Shell.Models;
using Nexaflow.Shell.Services;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Jobs;
using Nexaflow.Tests.Fixtures;
using static Nexaflow.Tests.Runtimes.UiTurns;
using TaskStatus = Nexaflow.Session.Models.TaskStatus;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// Work a page hands to its workspace (<see cref="IShellServices.StartWorkspaceJob"/>): listed with the workspace's background tasks,
/// saying what it is doing, until it ends, is stopped or fails — the user told why. One that can pause lets go of the step under
/// way when paused, waits, and does that step again once resumed; paused, it is not counted as activity, and it is deleted or — where
/// its work so far can be seen — opened there. A workspace's paused jobs end with it.
/// </summary>
[TestClass]
[CoversNode("aibar-background-tasks")]
public class WorkspaceJobsTests
{
    /// <summary>A job of a few steps, each let finish by the test. A step under way when the job is paused is let go and done again.</summary>
    private class Steps(int count) : IWorkspaceJob
    {
        public readonly TaskCompletionSource[] Finish = Sources(count);
        public readonly TaskCompletionSource[] Begun  = Sources(count);
        public readonly int[] Tries = new int[count];

        public string Description => "Counting";

        public async Task RunAsync(IJobRun run, CancellationToken stop)
        {
            for (var step = 0; step < count; step++)
            {
                while (true)
                {
                    await run.WhileRunningAsync(stop);
                    run.Tell($"Step {step + 1}");
                    Tries[step]++;
                    Begun[step].TrySetResult();
                    using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, run.Pausing);
                    try
                    {
                        await Finish[step].Task.WaitAsync(either.Token);
                        break;
                    }
                    catch (OperationCanceledException) when (!stop.IsCancellationRequested) { }   // paused: done again once resumed
                }
            }
        }

        private static TaskCompletionSource[] Sources(int count) =>
            [.. Enumerable.Range(0, count).Select(_ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously))];
    }

    private sealed class PausableSteps(int count) : Steps(count), IPausableJob;

    private sealed class ViewableSteps(int count) : Steps(count), IPauseViewableJob
    {
        public int Opened { get; private set; }
        public void OpenSoFar() => Opened++;
    }

    private sealed class Failing : IWorkspaceJob
    {
        public string Description => "Breaking";
        public Task RunAsync(IJobRun run, CancellationToken stop) => throw new InvalidOperationException("the file went away");
    }

    private static (BackgroundActivityManager Tasks, WorkspaceRuntime Workspace) Workspace(List<NotificationItem> told)
    {
        var tasks = new BackgroundActivityManager(TestRuntimes.CurrentUi());
        return (tasks, TestRuntimes.FactoryWith(tasks, told.Add).CreateUnstarted(TestRuntimes.Saved(new Workspace())));
    }

    private static BackgroundTask Row(BackgroundActivityManager tasks) => tasks.Tasks.Single(t => t.Workspace is not null);

    [TestMethod]
    public void AJobAPageHandsOver_IsListedWithItsWorkspace_SayingWhatItDoes_UntilItIsDone() => OnUi(async () =>
    {
        var told = new List<NotificationItem>();
        var (tasks, workspace) = Workspace(told);
        var job = new Steps(1);

        workspace.ShellServices.StartWorkspaceJob(job);
        await job.Begun[0].Task;
        var row = Row(tasks);
        await Until(() => row.Detail == "Step 1");

        Assert.AreSame(workspace, row.Workspace);
        Assert.AreEqual("Counting", row.Description);
        CollectionAssert.Contains(tasks.JobsOf(workspace), row);
        Assert.IsTrue(row.CanStop);
        Assert.IsFalse(row.CanPause, "a job that cannot pause offers no pause");

        job.Finish[0].SetResult();
        await Until(() => row.Status != TaskStatus.Running);
        Assert.AreEqual(TaskStatus.Completed, row.Status);
        Assert.AreEqual(0, tasks.JobsOf(workspace).Count);
        Assert.AreEqual(0, told.Count, "a job that ends well tells nothing of its own");
    });

    [TestMethod]
    public void APausedJob_LetsGoOfTheStepUnderWay_AndWaits_ThenDoesItAgainOnceResumed() => OnUi(async () =>
    {
        var (tasks, workspace) = Workspace([]);
        var job = new PausableSteps(2);
        workspace.ShellServices.StartWorkspaceJob(job);
        job.Finish[0].SetResult();
        await job.Begun[1].Task;
        var row = Row(tasks);

        row.PauseCommand.Execute(null);
        await Until(() => row.Status == TaskStatus.Paused);
        Assert.IsFalse(tasks.IsActive, "a paused job is not activity");
        CollectionAssert.Contains(tasks.JobsOf(workspace), row, "a paused job is still the workspace's");
        Assert.IsTrue(row.CanResume && row.CanDelete);
        Assert.IsFalse(row.CanStop || row.CanPause);
        Assert.IsFalse(row.CanOpen, "a job whose work cannot be seen offers no Open");
        await Task.Delay(100);
        Assert.AreEqual(1, job.Tries[1], "paused, it waits");

        row.ResumeCommand.Execute(null);
        await Until(() => job.Tries[1] == 2);
        Assert.AreEqual(TaskStatus.Running, row.Status);
        Assert.IsTrue(tasks.IsActive);

        job.Finish[1].SetResult();
        await Until(() => row.Status == TaskStatus.Completed);
        Assert.AreEqual(1, job.Tries[0], "what was done before the pause is not done again");
    });

    [TestMethod]
    public void APausedJobWhoseWorkCanBeSeen_OpensIt_StayingPaused_AndDeletedEndsStopped() => OnUi(async () =>
    {
        var told = new List<NotificationItem>();
        var (tasks, workspace) = Workspace(told);
        var job = new ViewableSteps(1);
        workspace.ShellServices.StartWorkspaceJob(job);
        await job.Begun[0].Task;
        var row = Row(tasks);

        row.PauseCommand.Execute(null);
        await Until(() => row.CanOpen);
        row.OpenCommand.Execute(null);
        Assert.AreEqual(1, job.Opened);
        Assert.AreEqual(TaskStatus.Paused, row.Status, "opening what it has done leaves it paused");

        row.DeleteCommand.Execute(null);
        await Until(() => row.Status == TaskStatus.Stopped);
        Assert.AreEqual(0, tasks.JobsOf(workspace).Count);
        Assert.IsFalse(tasks.IsActive);
        Assert.AreEqual(0, told.Count, "the user deleted it, so there is nothing to tell them");
    });

    [TestMethod]
    public void AJobThatFails_EndsFailed_AndTheUserIsToldWhy() => OnUi(async () =>
    {
        var told = new List<NotificationItem>();
        var (tasks, workspace) = Workspace(told);

        workspace.ShellServices.StartWorkspaceJob(new Failing());
        await Until(() => tasks.Tasks.Any(t => t.Workspace is not null && t.Status == TaskStatus.Failed));

        var notice = told.Single();
        StringAssert.Contains(notice.Title, "Breaking");
        StringAssert.Contains(notice.Body, "the file went away");
        Assert.AreEqual(MessageSeverity.Error, notice.Severity);
    });

    [TestMethod]
    public void AWorkspacesPausedJobs_EndWithIt() => OnUi(async () =>
    {
        var (tasks, workspace) = Workspace([]);
        var job = new PausableSteps(1);
        workspace.ShellServices.StartWorkspaceJob(job);
        await job.Begun[0].Task;
        var row = Row(tasks);
        row.PauseCommand.Execute(null);
        await Until(() => row.Status == TaskStatus.Paused);

        tasks.StopJobsOf(workspace);
        await Until(() => row.Status == TaskStatus.Stopped);
    });
}
