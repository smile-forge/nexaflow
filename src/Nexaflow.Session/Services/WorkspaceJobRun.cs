using Nexaflow.Features.Common.Jobs;

namespace Nexaflow.Session.Services;

/// <summary>
/// A workspace job's hold on its <paramref name="row"/> among the session's background tasks: what it says it is doing goes on the
/// row, and its pause, where it has one, is the row's. Where the session lists no background tasks there is no row, and the job
/// runs untold and unpaused.
/// </summary>
internal sealed class WorkspaceJobRun(BackgroundActivityManager? tasks, BackgroundTask? row) : IJobRun
{
    public void Tell(string? detail)
    {
        if (row is not null) tasks?.Tell(row, detail);
    }

    public CancellationToken Pausing => row?.Pausing?.Pausing ?? CancellationToken.None;

    public Task WhileRunningAsync(CancellationToken stop) => row?.Pausing?.WhileRunningAsync(stop) ?? Task.CompletedTask;
}
