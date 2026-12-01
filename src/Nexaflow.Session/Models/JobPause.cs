namespace Nexaflow.Session.Models;

/// <summary>
/// A job's pause, between its row in the activity list and the work it does. Paused, the work's <see cref="Pausing"/> token is
/// cancelled — what it has under way is let go, to be done again — and <see cref="WhileRunningAsync"/> holds it at its next step
/// until it is resumed, when it gets a <see cref="Pausing"/> token of its own again. Thread-safe.
/// </summary>
public sealed class JobPause
{
    private readonly Lock _gate = new();
    private CancellationTokenSource _pausing = new();

    /// <summary>Completed when it is resumed; null while it runs.</summary>
    private TaskCompletionSource? _resumed;

    /// <summary>Raised when it is paused (true) or resumed (false), on the thread that asked.</summary>
    public event Action<bool>? Changed;

    /// <summary>Whether it is paused now.</summary>
    public bool IsPaused
    {
        get { lock (_gate) return _resumed is not null; }
    }

    /// <summary>Cancelled when it is paused; a fresh one once it is resumed.</summary>
    public CancellationToken Pausing
    {
        get { lock (_gate) return _pausing.Token; }
    }

    /// <summary>Pauses it, where it runs: the work under way is let go.</summary>
    public void Pause()
    {
        CancellationTokenSource pausing;
        lock (_gate)
        {
            if (_resumed is not null) return;
            _resumed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            pausing  = _pausing;
        }
        pausing.Cancel();
        Changed?.Invoke(true);
    }

    /// <summary>Resumes it, where it is paused: the work goes on from its next step.</summary>
    public void Resume()
    {
        TaskCompletionSource resumed;
        lock (_gate)
        {
            if (_resumed is null) return;
            resumed  = _resumed;
            _resumed = null;
            _pausing = new CancellationTokenSource();
        }
        Changed?.Invoke(false);
        resumed.SetResult();
    }

    /// <summary>Returns at once while it runs; while it is paused, once it is resumed — or throws once <paramref name="stop"/> is cancelled.</summary>
    public Task WhileRunningAsync(CancellationToken stop)
    {
        Task? paused;
        lock (_gate) paused = _resumed?.Task;
        return paused is null ? Task.CompletedTask : paused.WaitAsync(stop);
    }
}
