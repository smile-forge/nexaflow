using System.Collections.Concurrent;
using System.Threading;

namespace Nexaflow.Tests.EngineContract;

/// <summary>
/// The thread a headless host shows content on, as the engine sees it: what the engine posts there waits in turn until the host comes back
/// to it (<see cref="Run"/>), as a toolkit's thread runs posted work once what it is running now is done.
/// </summary>
internal sealed class HeadlessHome : SynchronizationContext
{
    private readonly ConcurrentQueue<(SendOrPostCallback Work, object? State)> _posted = new();

    public override void Post(SendOrPostCallback d, object? state) => _posted.Enqueue((d, state));

    /// <summary>Runs everything posted, and whatever that posts in turn.</summary>
    public void Run()
    {
        while (_posted.TryDequeue(out var posted)) posted.Work(posted.State);
    }
}
