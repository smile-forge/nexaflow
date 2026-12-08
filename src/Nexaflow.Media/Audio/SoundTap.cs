using System.Numerics;

namespace Nexaflow.Media.Audio;

/// <summary>
/// The latest of a sound as it is fed to a player, folded to one channel and kept in a ring by frame, for something that draws it —
/// a spectrum — to copy the stretch ending where the listener has got to. One thread writes and any may read, and neither waits on
/// the other: the writer says which frames it is about to overwrite before it writes them, so a reader whose stretch was written
/// over while it copied is told so, and simply tries again on its next frame.
/// </summary>
public sealed class SoundTap
{
    private readonly float[] _ring;
    private readonly int _mask;

    /// <summary>Frames the writer has begun writing: everything older than this less the capacity may be written over.</summary>
    private long _writing;

    /// <summary>Frames written whole.</summary>
    private long _written;

    /// <param name="capacityFrames">The most frames held, rounded up to a power of two.</param>
    public SoundTap(int capacityFrames)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacityFrames);
        _ring = new float[(int)BitOperations.RoundUpToPowerOf2((uint)capacityFrames)];
        _mask = _ring.Length - 1;
    }

    public int Capacity => _ring.Length;

    /// <summary>How many frames have been written since the tap was made.</summary>
    public long Written => Volatile.Read(ref _written);

    /// <summary>Appends whole frames of <paramref name="channels"/>, each folded to the average of its channels. The writer's alone.</summary>
    public void Append(ReadOnlySpan<float> interleaved, int channels)
    {
        int frames = interleaved.Length / channels;
        long start = _written;
        Interlocked.Exchange(ref _writing, start + frames);
        for (int f = 0; f < frames; f++)
        {
            float sum = 0;
            var frame = interleaved.Slice(f * channels, channels);
            for (int c = 0; c < channels; c++) sum += frame[c];
            _ring[(int)((start + f) & _mask)] = sum / channels;
        }
        Volatile.Write(ref _written, start + frames);
    }

    /// <summary>
    /// Copies the frames ending just before frame <paramref name="end"/> into <paramref name="into"/>, oldest first — silence for any
    /// before the first frame written. False when they are not all written yet, or are no longer held.
    /// </summary>
    public bool CopyEnding(long end, Span<float> into)
    {
        if (end > Volatile.Read(ref _written)) return false;
        long start = end - into.Length;
        for (int k = 0; k < into.Length; k++)
        {
            long frame = start + k;
            into[k] = frame < 0 ? 0 : _ring[(int)(frame & _mask)];
        }
        Interlocked.MemoryBarrier();
        return Math.Max(start, 0) >= Volatile.Read(ref _writing) - _ring.Length;
    }
}
