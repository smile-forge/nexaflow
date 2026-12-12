namespace Nexaflow.Features.Video.Interop;

/// <summary>
/// One <typeparamref name="T"/> shared by whoever holds a lease on it, made on the first lease and disposed a while after the last is
/// let go — kept across a quick succession of users, as going from one video to the next is, but not for the rest of the process when
/// nobody is using it.
/// </summary>
internal sealed class IdleShared<T>(Func<T> make, TimeSpan idle) where T : class, IDisposable
{
    private readonly Lock _gate = new();
    private T? _value;
    private int _holders;
    private Timer? _release;

    /// <summary>Bumped by every lease, so a release timed before it no longer stands.</summary>
    private long _generation;

    /// <summary>Whether the value is made now — held, or let go but not yet released.</summary>
    public bool IsMade
    {
        get { lock (_gate) return _value is not null; }
    }

    /// <summary>A lease on the value, made now if it was not: it stays made until the lease is disposed, and a while after.</summary>
    public Lease Acquire()
    {
        lock (_gate)
        {
            _generation++;
            _release?.Dispose();
            _release = null;
            _value ??= make();
            _holders++;
            return new Lease(this, _value);
        }
    }

    private void Let()
    {
        lock (_gate)
        {
            if (--_holders > 0) return;
            var generation = _generation;
            _release = new Timer(_ => ReleaseIfIdle(generation), null, idle, Timeout.InfiniteTimeSpan);
        }
    }

    private void ReleaseIfIdle(long generation)
    {
        T? value;
        lock (_gate)
        {
            if (generation != _generation || _holders > 0 || _value is null) return;
            value = _value;
            _value = null;
            _release?.Dispose();
            _release = null;
        }
        value.Dispose();
    }

    /// <summary>A hold on the shared value; disposing it lets the value go, once.</summary>
    public sealed class Lease(IdleShared<T> owner, T value) : IDisposable
    {
        private int _let;

        public T Value { get; } = value;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _let, 1) == 0) owner.Let();
        }
    }
}
