using System;
using System.Collections.Concurrent;
using System.Threading;

using Nexaflow.Markdown.Engine;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// The thread an engine is made on, for a test that drives the engine by hand: what it posts home — more of a long document to lay, a slower
/// reading landed, bound content changed — waits here until the test runs it, so a test can say whether the engine asked, and then let it.
/// </summary>
internal sealed class EngineHome : SynchronizationContext
{
    private readonly ConcurrentQueue<(SendOrPostCallback Work, object? State)> _posted = new();
    private readonly SemaphoreSlim _arrived = new(0);

    /// <summary>The engine <paramref name="make"/> makes, at home here.</summary>
    public static ContentEngine Made(Func<ContentEngine> make, out EngineHome home)
    {
        var was = Current;
        home = new EngineHome();
        SetSynchronizationContext(home);

        try
        {
            return make();
        }
        finally
        {
            SetSynchronizationContext(was);
        }
    }

    public override void Post(SendOrPostCallback d, object? state)
    {
        _posted.Enqueue((d, state));
        _arrived.Release();
    }

    /// <summary>How much the engine has posted home that has not been run.</summary>
    public int Waiting => _posted.Count;

    /// <summary>Runs everything posted, waiting up to <paramref name="patience"/> for the first of it — false where nothing came.</summary>
    public bool Run(TimeSpan patience)
    {
        if (!_arrived.Wait(patience)) return false;

        do
        {
            if (_posted.TryDequeue(out var posted)) posted.Work(posted.State);
        }
        while (_arrived.Wait(0));

        return true;
    }

    /// <summary>Lets go of everything posted without running it, as nobody acting on it would.</summary>
    public void Drop()
    {
        while (_posted.TryDequeue(out _)) _arrived.Wait(0);
    }
}
