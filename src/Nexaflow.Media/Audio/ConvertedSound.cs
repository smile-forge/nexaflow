using Nexaflow.IO.Common.Sound;

namespace Nexaflow.Media.Audio;

/// <summary>
/// A sound brought to a rate and channel count fixed in advance — what a format that names them asks for: an MP4's AAC track, the
/// 16 kHz mono a speech model hears. Channels are folded or spread by <see cref="ChannelMix"/> and the rate changed by a
/// <see cref="SampleRateConverter"/>; a sound already at the rate is only mixed. Owns the sound it converts.
/// </summary>
public sealed class ConvertedSound : ISoundSource
{
    private const int BlockFrames = 4096;

    private readonly ISoundSource _source;
    private readonly SampleRateConverter? _converter;
    private readonly float[] _decoded, _mixed;
    private bool _sourceEnded;

    public ConvertedSound(ISoundSource source, int sampleRate, int channels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        _source = source;
        SampleRate = sampleRate;
        Channels = channels;
        _decoded = new float[BlockFrames * source.Channels];
        _mixed = new float[BlockFrames * channels];
        if (source.SampleRate != sampleRate) _converter = new SampleRateConverter(source.SampleRate, sampleRate, channels, BlockFrames);
        Frames = ToOutput(source.Frames);
        Position = ToOutput(source.Position);
    }

    public int SampleRate { get; }

    public int Channels { get; }

    public long Frames { get; }

    public long Position { get; private set; }

    public int Read(Span<float> interleaved)
    {
        int wanted = interleaved.Length - interleaved.Length % Channels, written = 0;
        while (written < wanted)
        {
            if (_converter is null)
            {
                int frames = Math.Min(BlockFrames, (wanted - written) / Channels);
                int got = _source.Read(_decoded.AsSpan(0, frames * _source.Channels)) / _source.Channels;
                if (got == 0) break;
                ChannelMix.Mix(_decoded.AsSpan(0, got * _source.Channels), _source.Channels, interleaved.Slice(written, got * Channels), Channels);
                written += got * Channels;
                continue;
            }

            int pulled = _converter.Pull(interleaved[written..wanted]);
            written += pulled;
            if (pulled > 0) continue;
            if (_converter.Finished) break;
            Feed(_converter);
        }
        Position += written / Channels;
        return written;
    }

    public void Seek(long frame)
    {
        frame = Math.Clamp(frame, 0, Frames > 0 ? Frames : long.MaxValue);
        _source.Seek(frame * _source.SampleRate / SampleRate);
        _converter?.Reset();
        _sourceEnded = false;
        Position = frame;
    }

    public void Dispose() => _source.Dispose();

    /// <summary>The next block of the source, mixed to the output's channels, into the converter; the converter told it is over once
    /// the source has nothing left.</summary>
    private void Feed(SampleRateConverter converter)
    {
        int got = _sourceEnded ? 0 : _source.Read(_decoded) / _source.Channels;
        if (got == 0)
        {
            _sourceEnded = true;
            converter.Finish();
            return;
        }
        var mixed = _mixed.AsSpan(0, got * Channels);
        ChannelMix.Mix(_decoded.AsSpan(0, got * _source.Channels), _source.Channels, mixed, Channels);
        converter.Push(mixed);
    }

    private long ToOutput(long sourceFrames) => sourceFrames * SampleRate / _source.SampleRate;
}
