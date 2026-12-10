using System.Collections.Concurrent;
using Avalonia.Threading;

namespace Nexaflow.Tests.Visuals;

/// <summary>
/// A test thread's own turns, as a window's dispatcher gives the thread it runs on: what is posted to it waits, in order, until the test
/// lets the thread turn (<see cref="Pump"/>), so work an engine follows up on lands when the test says, on the thread that made it.
/// For content shown on a thread of the test's own, with nothing drawing it (<see cref="UiThread"/>); a control is driven on the UI thread
/// (<see cref="VisualsSession.OnUi"/>), whose dispatcher turns of its own accord.
/// </summary>
internal sealed class ThreadTurns : SynchronizationContext
{
    private readonly ConcurrentQueue<(SendOrPostCallback Callback, object? State)> _waiting = new();
    private readonly Thread _owner = Thread.CurrentThread;

    /// <summary>The calling thread's turns, set up the first time it asks.</summary>
    public static ThreadTurns OnThisThread()
    {
        if (Current is ThreadTurns turns && turns._owner == Thread.CurrentThread) return turns;

        var made = new ThreadTurns();
        SetSynchronizationContext(made);
        return made;
    }

    public override void Post(SendOrPostCallback d, object? state) => _waiting.Enqueue((d, state));

    public override void Send(SendOrPostCallback d, object? state)
    {
        if (Thread.CurrentThread != _owner)
            throw new NotSupportedException("A test thread's turns are taken on that thread; another thread posts to it.");
        d(state);
    }

    public override SynchronizationContext CreateCopy() => this;

    /// <summary>Runs everything waiting, and everything that posts in turn, until nothing waits.</summary>
    public void Pump()
    {
        while (_waiting.TryDequeue(out var next)) next.Callback(next.State);
    }

    /// <summary>
    /// Where an engine shown on the calling thread posts what it follows up on: the UI thread's own dispatcher where that is the thread, so
    /// a control and the engine it shows turn together; on any other thread, that thread's turns.
    /// </summary>
    public static SynchronizationContext ForThisThread() =>
        Dispatcher.UIThread.CheckAccess() ? SynchronizationContext.Current ?? new AvaloniaSynchronizationContext() : OnThisThread();
}
