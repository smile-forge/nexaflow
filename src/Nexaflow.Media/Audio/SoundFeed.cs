using System.Numerics;
using System.Runtime.InteropServices;

namespace Nexaflow.Media.Audio;

/// <summary>
/// Where a feed's sound stands in its ring: from ring frame <see cref="Start"/> on it is what seek <see cref="Generation"/> asked for,
/// ring frame <see cref="RingFrame"/> is the sound's frame <see cref="SourceFrame"/> — moved on when a looping sound comes round
/// again — and it ended at ring frame <see cref="End"/>, -1 while it has not.
/// </summary>
internal sealed record FeedMark(int Generation, long Start, long RingFrame, long SourceFrame, long End);

/// <summary>
/// A sound decoded ahead of a player on a thread of its own, into a ring the player's thread takes from. The decoding thread
/// writes and the player's thread takes, and the two meet only at two counters — frames written, frames taken — so neither ever
/// waits on a lock, and the ring, decoded straight into, is the only buffer between the decoder and the device.
/// <para>
/// A seek, asked from any thread, is a numbered request the decoding thread answers with a <see cref="FeedMark"/>: where in the
/// ring the sound from the new frame begins. What lies before it was decoded for the old position, and the taker skips it
/// (<see cref="TryJump"/>). The same marks say where a looping sound came round again and where a sound ended, or failed to
/// decode. A tapped feed also folds what it decodes into a <see cref="SoundTap"/>, by the same ring frames.
/// </para>
/// Owns the sound it decodes, and lets go of it on the decoding thread as that thread ends.
/// </summary>
internal sealed class SoundFeed : IDisposable
{
    /// <summary>The most the decoding thread decodes at a time, in frames.</summary>
    private const int ChunkFrames = 4096;

    private readonly ISoundSource _sound;
    private readonly bool _loop;
    private readonly float[] _ring;
    private readonly int _capacity, _mask;
    private readonly SoundTap? _tap;
    private readonly AutoResetEvent _room = new(false);
    private readonly Thread _thread;

    private long _written;
    private long _taken;
    private long _seekTarget;
    private int _seekRequested;
    private FeedMark _mark;
    private Exception? _failure;
    private volatile bool _disposed;

    /// <summary>The seek generation the taker last jumped to.</summary>
    private int _takenGeneration = -1;

    /// <param name="aheadSeconds">How far ahead of the taker the sound is decoded, rounded up to a power of two of frames.</param>
    /// <param name="tapped">Whether to keep a <see cref="SoundTap"/> of what is decoded.</param>
    /// <param name="tapSeconds">How far behind what is decoded the tap still holds — the taker's own lag and the window drawn.</param>
    public SoundFeed(ISoundSource sound, bool loop, double aheadSeconds, bool tapped, double tapSeconds)
    {
        _sound = sound;
        _loop = loop;
        Channels = sound.Channels;
        SampleRate = sound.SampleRate;
        Frames = sound.Frames;
        _capacity = (int)BitOperations.RoundUpToPowerOf2((uint)Math.Max(ChunkFrames, aheadSeconds * SampleRate));
        _mask = _capacity - 1;
        _ring = new float[_capacity * Channels];
        if (tapped) _tap = new SoundTap(_capacity + (int)(tapSeconds * SampleRate));
        _mark = new FeedMark(0, 0, 0, sound.Position, -1);
        _thread = new Thread(Decode) { IsBackground = true, Priority = ThreadPriority.AboveNormal, Name = "sound decoding" };
        _thread.Start();
    }

    public int Channels { get; }

    public int SampleRate { get; }

    public long Frames { get; }

    /// <summary>How many frames the ring holds.</summary>
    public int Capacity => _capacity;

    /// <summary>What went wrong decoding, which ended the sound where it happened; null while nothing has.</summary>
    public Exception? Failure => Volatile.Read(ref _failure);

    public FeedMark Mark => Volatile.Read(ref _mark);

    /// <summary>A seek has been asked for that the decoding thread has not yet answered: what is in the ring is for the old position.</summary>
    public bool SeekPending => Failure is null && Volatile.Read(ref _seekRequested) != Mark.Generation;

    /// <summary>Asks for the sound from <paramref name="frame"/> on. Any thread.</summary>
    public void RequestSeek(long frame)
    {
        Volatile.Write(ref _seekTarget, frame);
        Interlocked.Increment(ref _seekRequested);
        Signal();
    }

    // ── The taker's side: one thread ─────────────────────────────────────────

    /// <summary>The ring frame the taker takes next.</summary>
    public long Taken => _taken;

    /// <summary>The taker has jumped to the newest seek asked for, so what it has taken is of the sound where it now stands. The
    /// taker's thread only.</summary>
    public bool CaughtUp => !SeekPending && Mark.Generation == _takenGeneration;

    /// <summary>Frames ready to take: none while a seek is pending or answered but not yet jumped to, for what is there is for the
    /// old position.</summary>
    public int Available => CaughtUp ? (int)(Volatile.Read(ref _written) - _taken) : 0;

    /// <summary>The sound was taken to its end — or to where it failed — in the generation the taker last jumped to.</summary>
    public bool Ended
    {
        get
        {
            var mark = Mark;
            return mark.Generation == _takenGeneration && mark.End >= 0 && _taken >= mark.End;
        }
    }

    /// <summary>
    /// Whether the sound moved — a seek answered — since the taker last looked: the taker then resumes from where the sound now
    /// begins, skipping what was decoded for the old position, and should drop anything of it it still holds.
    /// </summary>
    public bool TryJump(out FeedMark mark)
    {
        mark = Mark;
        if (mark.Generation == _takenGeneration) return false;
        _takenGeneration = mark.Generation;
        Volatile.Write(ref _taken, mark.Start);
        Signal();
        return true;
    }

    /// <summary>Takes up to <paramref name="frames"/> frames into unmanaged memory — a device's buffer; how many it took.</summary>
    public int Take(IntPtr into, int frames)
    {
        frames = Math.Min(frames, Available);
        int start = (int)(_taken & _mask);
        int first = Math.Min(frames, _capacity - start);
        Marshal.Copy(_ring, start * Channels, into, first * Channels);
        if (frames > first) Marshal.Copy(_ring, 0, into + first * Channels * sizeof(float), (frames - first) * Channels);
        Advance(frames);
        return frames;
    }

    /// <summary>Takes up to as many frames as <paramref name="into"/> holds; how many it took.</summary>
    public int Take(Span<float> into)
    {
        int frames = Math.Min(into.Length / Channels, Available);
        int start = (int)(_taken & _mask);
        int first = Math.Min(frames, _capacity - start);
        _ring.AsSpan(start * Channels, first * Channels).CopyTo(into);
        _ring.AsSpan(0, (frames - first) * Channels).CopyTo(into[(first * Channels)..]);
        Advance(frames);
        return frames;
    }

    /// <summary>The sound's frame at ring frame <paramref name="ringFrame"/>, round again for a looping sound.</summary>
    public long SourceFrameAt(long ringFrame)
    {
        var mark = Mark;
        long frame = mark.SourceFrame + (ringFrame - mark.RingFrame);
        if (_loop && Frames > 0) return (frame % Frames + Frames) % Frames;
        return Math.Clamp(frame, 0, Frames > 0 ? Frames : long.MaxValue);
    }

    /// <summary>Copies the tap's frames ending at ring frame <paramref name="end"/>; false for a feed with no tap, or frames it does not hold.</summary>
    public bool CopyTapped(long end, Span<float> into) => _tap?.CopyEnding(end, into) ?? false;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Signal();
        if (Thread.CurrentThread != _thread) _thread.Join();
        _room.Dispose();
    }

    private void Advance(int frames)
    {
        if (frames == 0) return;
        Volatile.Write(ref _taken, _taken + frames);
        Signal();
    }

    private void Signal()
    {
        try { _room.Set(); }
        catch (ObjectDisposedException) { }   // a request after the feed is gone has no one to wake
    }

    // ── The decoding thread ───────────────────────────────────────────────────

    private void Decode()
    {
        int answered = 0;
        bool over = false;
        try
        {
            while (!_disposed)
            {
                int requested = Volatile.Read(ref _seekRequested);
                if (requested != answered)
                {
                    _sound.Seek(Volatile.Read(ref _seekTarget));
                    answered = requested;
                    over = false;
                    Publish(new FeedMark(answered, _written, _written, _sound.Position, -1));
                    continue;
                }

                long room = _capacity - (_written - Volatile.Read(ref _taken));
                if (over || room < Math.Min(ChunkFrames, _capacity / 4))
                {
                    _room.WaitOne();
                    continue;
                }

                int start = (int)(_written & _mask);
                int frames = (int)Math.Min(Math.Min(room, ChunkFrames), _capacity - start);
                var chunk = _ring.AsSpan(start * Channels, frames * Channels);
                int got = _sound.Read(chunk) / Channels;
                if (got > 0)
                {
                    _tap?.Append(chunk[..(got * Channels)], Channels);
                    Volatile.Write(ref _written, _written + got);
                    continue;
                }

                // The sound is over. A looping one starts again — unless it holds nothing, which would loop for ever.
                var mark = _mark;
                bool empty = mark.RingFrame == _written && mark.SourceFrame == 0;
                if (_loop && !empty)
                {
                    _sound.Seek(0);
                    Publish(mark with { RingFrame = _written, SourceFrame = 0 });
                }
                else
                {
                    over = true;
                    Publish(mark with { End = _written });
                }
            }
        }
        catch (Exception failure)
        {
            Volatile.Write(ref _failure, failure);
            Publish(_mark with { End = _written });
        }
        finally
        {
            // Let go of on the thread that read it, in the apartment its decoder was reached from.
            _sound.Dispose();
        }
    }

    private void Publish(FeedMark mark) => Volatile.Write(ref _mark, mark);
}
