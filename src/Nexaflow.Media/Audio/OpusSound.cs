using System.Buffers.Binary;
using Concentus;
using Nexaflow.IO.Common.Sound;

namespace Nexaflow.Media.Audio;

/// <summary>
/// An Ogg Opus file (RFC 7845) at Opus's own 48 kHz, in the channels its header gives — read by our own Ogg reader
/// (<see cref="OggPackets"/>) and decoded a packet at a time by Concentus straight into float. Its length and every position are
/// granule positions less the header's pre-skip, so the encoder's lead-in and the padding after the last sample are never heard.
/// A seek starts decoding on the page 80 ms before the frame asked for — the pre-roll the RFC gives for the decoder to settle —
/// and drops what comes ahead of the frame, so it lands exactly. Surround (channel mapping family 1) is decoded as multistream
/// and brought from Vorbis's channel order to WAVE's. Windows has no Opus decoder of its own.
/// </summary>
internal sealed class OpusSound : ISoundSource
{
    public const int Rate = 48_000;

    /// <summary>The longest an Opus packet decodes to: 120 ms.</summary>
    private const int LongestPacket = 5760;

    /// <summary>How far before a seek's frame decoding starts, for the decoder to converge (RFC 7845 §4.6).</summary>
    private const int PreRoll = 3840;

    private readonly FileStream _file;
    private readonly OggPackets _ogg;
    private readonly IOpusDecoder? _decoder;
    private readonly IOpusMultiStreamDecoder? _multistream;
    private readonly int _preSkip, _audioStart;
    private readonly float _gain;
    private readonly long _endGranule;
    private readonly float[] _decoded;
    private int _decodedAt, _decodedCount;

    /// <summary>The granule position of the next sample decoded, and the one decoded samples are dropped before.</summary>
    private long _granule, _dropUntil;

    public OpusSound(string path)
    {
        _file = File.OpenRead(path);
        try
        {
            _ogg = new OggPackets(_file);
            _ogg.StartAt(0, afterFinishedPackets: false);
            if (!_ogg.TryRead(out var head) || head.Length < 19 || !head.StartsWith("OpusHead"u8) || head[8] >> 4 != 0)
                throw new InvalidDataException("The stream does not open with an Opus identification header.");
            Channels = head[9];
            _preSkip = BinaryPrimitives.ReadUInt16LittleEndian(head[10..]);
            short gain = BinaryPrimitives.ReadInt16LittleEndian(head[16..]);   // Q7.8 dB
            _gain = gain == 0 ? 1f : MathF.Pow(10f, gain / (20f * 256f));
            int family = head[18];
            if (family == 0)
            {
                if (Channels is < 1 or > 2) throw new InvalidDataException($"An Opus stream of {Channels} channels names no channel mapping.");
                _decoder = OpusCodecFactory.CreateDecoder(Rate, Channels, null);
            }
            else
            {
                if (head.Length < 21 + Channels) throw new InvalidDataException("The Opus header's channel mapping is cut short.");
                _multistream = OpusCodecFactory.CreateMultiStreamDecoder(Rate, Channels, head[19], head[20], head.Slice(21, Channels).ToArray(), null);
                WaveOrder = family == 1;
            }

            if (!_ogg.TryRead(out var tags) || !tags.StartsWith("OpusTags"u8))
                throw new InvalidDataException("The Opus stream has no comment header.");
            _audioStart = _ogg.NextPage;   // audio begins on the page after the headers

            long last = -1;
            foreach (var page in _ogg.Pages) if (page.Granule > last) last = page.Granule;
            _endGranule = Math.Max(last, _preSkip);
            Frames = _endGranule - _preSkip;
            _decoded = new float[LongestPacket * Channels];
            Rewind();
        }
        catch
        {
            _file.Dispose();
            throw;
        }
    }

    public int SampleRate => Rate;

    public int Channels { get; }

    public long Frames { get; }

    public long Position { get; private set; }

    /// <summary>Whether decoded frames are in Vorbis's surround order, and brought to WAVE's.</summary>
    private bool WaveOrder { get; }

    public int Read(Span<float> interleaved)
    {
        int wanted = interleaved.Length - interleaved.Length % Channels, written = 0;
        while (written < wanted)
        {
            if (_decodedAt >= _decodedCount)
            {
                if (_granule >= _endGranule || !Decode()) break;
                continue;
            }
            int n = Math.Min(wanted - written, _decodedCount - _decodedAt);
            _decoded.AsSpan(_decodedAt, n).CopyTo(interleaved[written..]);
            _decodedAt += n;
            written += n;
        }
        Position += written / Channels;
        return written;
    }

    public void Seek(long frame)
    {
        frame = Math.Clamp(frame, 0, Frames);
        long target = frame + _preSkip, from = target - PreRoll;

        // The last page whose finished packets end at or before where decoding should start: the next packet begins there.
        int start = -1;
        var pages = _ogg.Pages;
        for (int p = _audioStart; p < pages.Count && pages[p].Granule <= from; p++)
            if (pages[p].Granule >= 0) start = p;

        if (start < 0) Rewind();
        else
        {
            _ogg.StartAt(start, afterFinishedPackets: true);
            _granule = pages[start].Granule;
            ResetDecoder();
        }
        _dropUntil = target;
        Position = frame;
    }

    public void Dispose() => _file.Dispose();

    private void Rewind()
    {
        _ogg.StartAt(_audioStart, afterFinishedPackets: false);
        _granule = 0;
        _dropUntil = _preSkip;
        ResetDecoder();
        Position = 0;
    }

    private void ResetDecoder()
    {
        _decoder?.ResetState();
        _multistream?.ResetState();
        _decodedAt = _decodedCount = 0;
    }

    /// <summary>The next packet decoded into <see cref="_decoded"/>, less what falls before <see cref="_dropUntil"/> or after the
    /// stream's end; false once there are no more packets.</summary>
    private bool Decode()
    {
        if (!_ogg.TryRead(out var packet)) return false;
        int samples = _decoder is not null
            ? _decoder.Decode(packet, _decoded, LongestPacket, false)
            : _multistream!.DecodeMultistream(packet, _decoded, LongestPacket, false);
        long first = _granule;
        _granule += samples;

        long kept = Math.Min(_granule, _endGranule) - Math.Max(first, _dropUntil);
        if (kept <= 0)
        {
            _decodedAt = _decodedCount = 0;
            return true;
        }
        _decodedAt = (int)(Math.Max(first, _dropUntil) - first) * Channels;
        _decodedCount = _decodedAt + (int)kept * Channels;

        var heard = _decoded.AsSpan(_decodedAt, _decodedCount - _decodedAt);
        if (_gain != 1f) foreach (ref var sample in heard) sample *= _gain;
        if (WaveOrder) VorbisChannelOrder.ToWave(heard, Channels);
        return true;
    }
}
