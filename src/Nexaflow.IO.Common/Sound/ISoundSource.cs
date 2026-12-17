namespace Nexaflow.IO.Common.Sound;

/// <summary>
/// A sound as it is decoded: interleaved float samples in [-1, 1] — a frame is one sample for each channel — at the sound's own
/// rate and channel count, read a buffer at a time so a song is never held whole, and moved to any frame. One reader at a time:
/// a player's decoding thread, or one pass over a file.
/// </summary>
public interface ISoundSource : IDisposable
{
    int SampleRate { get; }

    int Channels { get; }

    /// <summary>How many frames the sound lasts; 0 where its file does not say.</summary>
    long Frames { get; }

    /// <summary>The frame the next <see cref="Read"/> starts at.</summary>
    long Position { get; }

    /// <summary>How long the sound lasts.</summary>
    TimeSpan Length => SampleRate == 0 ? TimeSpan.Zero : TimeSpan.FromSeconds((double)Frames / SampleRate);

    /// <summary>
    /// The next of the sound into <paramref name="interleaved"/>, whole frames only, as much as it has room for or the sound has
    /// left; how many samples — not frames — were written, 0 once the sound has ended.
    /// </summary>
    int Read(Span<float> interleaved);

    /// <summary>Moves to <paramref name="frame"/>, kept within the sound: the next <see cref="Read"/> starts there — exactly, or as near
    /// as the format's decoder seeks, which each source says.</summary>
    void Seek(long frame);
}
