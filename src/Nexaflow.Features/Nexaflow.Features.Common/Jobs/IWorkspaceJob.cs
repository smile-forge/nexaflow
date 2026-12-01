namespace Nexaflow.Features.Common.Jobs;

/// <summary>
/// Work a page hands to its workspace to carry on with (<see cref="IShellServices.StartWorkspaceJob"/>): from then on it is the
/// workspace's, not the page's. It is listed among the workspace's background tasks — the AI bar's pill — with what it says it is
/// doing, for as long as it runs, wherever the user goes and whether or not the page that started it is still open, and it can be
/// stopped there. A job that can stop part-way and go on later says so (<see cref="IPausableJob"/>).
/// </summary>
public interface IWorkspaceJob
{
    /// <summary>What it is, as its row in the list names it: "Converting scan.pdf to Markdown".</summary>
    string Description { get; }

    /// <summary>
    /// Does the work, off the UI thread. <paramref name="run"/> is its row: what it is doing now is told there, and a pausable job
    /// is held there while it is paused. <paramref name="stop"/> is cancelled when the user stops it — or deletes it while it is
    /// paused — and what it has done so far is let go: it ends by throwing <see cref="OperationCanceledException"/>. Any other
    /// exception ends it failed, and the user is told why.
    /// </summary>
    Task RunAsync(IJobRun run, CancellationToken stop);
}

/// <summary>
/// A job that can be paused and resumed. Paused, its work under way is let go — <see cref="IJobRun.Pausing"/> is cancelled — and
/// it waits at its next step (<see cref="IJobRun.WhileRunningAsync"/>) until it is resumed, when what was let go is done again.
/// Paused, the user can resume it or delete it; one whose work so far can be looked at offers that too (<see cref="IPauseViewableJob"/>).
/// </summary>
public interface IPausableJob : IWorkspaceJob;

/// <summary>A pausable job whose work so far can be opened while it is paused, as it stands — it stays paused.</summary>
public interface IPauseViewableJob : IPausableJob
{
    /// <summary>Opens what has been done so far. Called on the UI thread, only while the job is paused.</summary>
    void OpenSoFar();
}

/// <summary>A workspace job's hold on its row in the list of background tasks.</summary>
public interface IJobRun
{
    /// <summary>Says what it is doing now — "Page 3 of 12 · about 2 min left" — on its row; null says nothing.</summary>
    void Tell(string? detail);

    /// <summary>
    /// Cancelled when the job is paused: work under way is let go, to be done again once it resumes. Read afresh for each step — a
    /// resumed job has a new one. Never cancelled for a job that cannot pause.
    /// </summary>
    CancellationToken Pausing { get; }

    /// <summary>Returns at once while the job runs; while it is paused, once it is resumed — or throws once <paramref name="stop"/> is cancelled.</summary>
    Task WhileRunningAsync(CancellationToken stop);
}
