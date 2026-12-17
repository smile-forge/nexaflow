using Nexaflow.Media.Audio;
using Nexaflow.IO.Common.Sound;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// A sound whose every sample is computed from its frame — the same in every channel — so what a pipeline makes of it can be checked
/// sample for sample against <see cref="At"/>. It can be made to fail part-way, as a damaged file does, and says when it is disposed.
/// </summary>
internal sealed class ComputedSound(int sampleRate, int channels, long frames, Func<long, float> sample, long failAt = -1) : ISoundSource
{
    /// <summary>A sine tone of <paramref name="frequency"/> Hz at <paramref name="amplitude"/>.</summary>
    public static ComputedSound Tone(int sampleRate, int channels, double seconds, double frequency, float amplitude = 0.5f, long failAt = -1) =>
        new(sampleRate, channels, (long)(seconds * sampleRate), f => (float)(amplitude * Math.Sin(2 * Math.PI * frequency * f / sampleRate)), failAt);

    public int SampleRate => sampleRate;

    public int Channels => channels;

    public long Frames => frames;

    public long Position { get; private set; }

    public bool Disposed { get; private set; }

    /// <summary>The sample at <paramref name="frame"/>.</summary>
    public float At(long frame) => sample(frame);

    public int Read(Span<float> interleaved)
    {
        if (failAt >= 0 && Position >= failAt) throw new InvalidDataException("The sound is damaged here.");
        long end = failAt >= 0 ? Math.Min(frames, failAt) : frames;
        int count = (int)Math.Min(interleaved.Length / channels, end - Position);
        for (int f = 0; f < count; f++)
        {
            float value = sample(Position + f);
            for (int c = 0; c < channels; c++) interleaved[f * channels + c] = value;
        }
        Position += count;
        return count * channels;
    }

    public void Seek(long frame) => Position = Math.Clamp(frame, 0, frames);

    public void Dispose() => Disposed = true;
}
