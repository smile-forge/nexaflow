using NVorbis;
using Nexaflow.IO.Common.Sound;

namespace Nexaflow.Media.Audio;

/// <summary>
/// An Ogg Vorbis file, decoded as it is read by NVorbis — which decodes to float at the file's own rate and channel count, so what
/// is read is decoded straight into the caller's buffer, surround brought from Vorbis's channel order to WAVE's. Reading from the
/// start is exact; NVorbis's seek lands near the frame asked for rather than on it — up to a block early, by how the packets
/// around it are blocked (128 frames, 3 ms, on a 44.1 kHz file of short blocks) — while saying it is where it was asked. Windows
/// has no Vorbis decoder of its own.
/// </summary>
internal sealed class VorbisSound(string path) : ISoundSource
{
    private readonly VorbisReader _reader = new(path);

    public int SampleRate => _reader.SampleRate;

    public int Channels => _reader.Channels;

    public long Frames => _reader.TotalSamples;

    public long Position => _reader.SamplePosition;

    public int Read(Span<float> interleaved)
    {
        int whole = interleaved.Length - interleaved.Length % Channels;
        if (whole == 0) return 0;
        int read = _reader.ReadSamples(interleaved[..whole]);
        VorbisChannelOrder.ToWave(interleaved[..read], Channels);
        return read;
    }

    public void Seek(long frame) => _reader.SeekTo(Math.Clamp(frame, 0, Frames), SeekOrigin.Begin);

    public void Dispose() => _reader.Dispose();
}
