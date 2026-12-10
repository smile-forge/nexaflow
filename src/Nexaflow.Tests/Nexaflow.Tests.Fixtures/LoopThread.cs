using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Nexaflow.Tests.Fixtures;

/// <summary>
/// A thread of its own that runs what is handed to it one at a time, in order, until it is disposed — a UI thread with no toolkit
/// behind it, for view-models and engines that post back to the thread that made them. Whatever runs on it sees its
/// <see cref="Context"/> as the current synchronization context, so an <c>await</c> there comes back to it.
/// </summary>
public sealed class LoopThread : IDisposable
{
    private readonly BlockingCollection<Action> _work = new();
    private readonly Thread _thread;

    public LoopThread()
    {
        Context = new Posting(this);
        _thread = new Thread(Loop) { IsBackground = true, Name = nameof(LoopThread) };
        if (OperatingSystem.IsWindows()) _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>The synchronization context that hands work to this thread.</summary>
    public SynchronizationContext Context { get; }

    /// <summary>Whether the caller is this thread.</summary>
    public bool CheckAccess() => Thread.CurrentThread == _thread;

    /// <summary>Runs <paramref name="action"/> on this thread, completing — or faulting with what it threw — once it has run.</summary>
    public Task InvokeAsync(Action action) => InvokeAsync(() =>
    {
        action();
        return true;
    });

    /// <summary>Runs <paramref name="read"/> on this thread, completing with what it returned — or faulting with what it threw.</summary>
    public Task<T> InvokeAsync<T>(Func<T> read)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Hand(() =>
        {
            try { done.SetResult(read()); }
            catch (Exception failure) { done.SetException(failure); }
        });
        return done.Task;
    }

    /// <summary>Runs <paramref name="action"/> on this thread and waits for it: at once when the caller is this thread.</summary>
    public void Invoke(Action action)
    {
        if (CheckAccess()) action();
        else InvokeAsync(action).GetAwaiter().GetResult();
    }

    /// <summary>Runs <paramref name="read"/> on this thread and waits for what it returns: at once when the caller is this thread.</summary>
    public T Invoke<T>(Func<T> read) => CheckAccess() ? read() : InvokeAsync(read).GetAwaiter().GetResult();

    /// <summary>Ends the loop once what is already handed to it has run; anything handed to it after is not run.</summary>
    public void Dispose() => _work.CompleteAdding();

    private void Hand(Action action)
    {
        // Work started on the thread can outlive it — a timer, a read loop — and post back after the test is over: that is let fall.
        try { _work.Add(action); }
        catch (InvalidOperationException) { }
    }

    private void Loop()
    {
        SynchronizationContext.SetSynchronizationContext(Context);
        foreach (var action in _work.GetConsumingEnumerable()) action();
    }

    private sealed class Posting(LoopThread loop) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => loop.Hand(() => d(state));

        public override void Send(SendOrPostCallback d, object? state) => loop.Invoke(() => d(state));

        public override SynchronizationContext CreateCopy() => this;
    }
}
