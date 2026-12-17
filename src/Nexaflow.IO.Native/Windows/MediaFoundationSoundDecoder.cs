using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Nexaflow.IO.Common.Sound;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// A sound Windows reads — MP3, AAC, WMA, FLAC, WAV, whatever Media Foundation has a decoder for — through its source reader, decoded
/// to float at the file's own rate and channel count. A seek lands where the reader's timestamps put the frame asked for: the reader
/// starts at the packet before it, and what is decoded ahead of the frame is dropped — exact for PCM, within a few frames of a decode
/// from the start for MP3, whose timestamps after a seek run a little apart from it. The buffer the decoded sound is held in grows
/// to the largest the reader hands over and is kept, so reading allocates nothing past the first few buffers.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class MediaFoundationSoundDecoder : ISoundDecoder
{
    public ISoundSource Open(string path)
    {
        try { return new MediaFoundationSound(path); }
        catch (COMException failure) { throw Undecodable(path, failure); }
    }

    /// <summary>What Media Foundation refusing a file says to a caller: the file is not sound it can read.</summary>
    internal static InvalidDataException Undecodable(string path, COMException failure) =>
        new($"Windows cannot read '{Path.GetFileName(path)}' as sound: {failure.Message}", failure);
}

/// <summary>One sound Media Foundation decodes (<see cref="MediaFoundationSoundDecoder"/>); its failures said as the file being unreadable.</summary>
[SupportedOSPlatform("windows")]
internal sealed class MediaFoundationSound : ISoundSource
{
    private const uint FirstAudioStream = 0xFFFFFFFD;   // MF_SOURCE_READER_FIRST_AUDIO_STREAM
    private const uint AllStreams = 0xFFFFFFFE;         // MF_SOURCE_READER_ALL_STREAMS
    private const uint MediaSource = 0xFFFFFFFF;        // MF_SOURCE_READER_MEDIASOURCE
    private const uint EndOfStream = 0x2;               // MF_SOURCE_READERF_ENDOFSTREAM
    private const long TicksPerSecond = 10_000_000;     // Media Foundation counts time in 100 ns

    private readonly MediaFoundation.IMFSourceReader _reader;
    private float[] _held;
    private int _heldAt, _heldCount;

    /// <summary>The frame a seek asked for, until the decoded buffer that reaches it; -1 when no seek is landing.</summary>
    private long _seekingTo = -1;

    private bool _ended, _disposed;

    private readonly string _path;

    /// <exception cref="COMException">Windows cannot read the file as sound.</exception>
    public MediaFoundationSound(string path)
    {
        _path = path;
        // Made in the multithreaded apartment whatever thread opens it, so the thread that reads it — a player's decoding thread —
        // calls it directly: a source reader made on an STA thread (a window's) cannot be reached from another apartment.
        (_reader, SampleRate, Channels, Frames, _held, _heldCount, _ended) = Thread.CurrentThread.GetApartmentState() == ApartmentState.MTA
            ? Open(path)
            : Task.Run(() => Open(path)).GetAwaiter().GetResult();
    }

    /// <summary>
    /// A source reader on <paramref name="path"/> decoding its first sound to float, what it decodes to, and the first buffer it decoded —
    /// held, since reading it was how the decoder said what it decodes to.
    /// </summary>
    private static (MediaFoundation.IMFSourceReader Reader, int Rate, int Channels, long Frames, float[] Held, int HeldCount, bool Ended) Open(string path)
    {
        MediaFoundation.Check(MediaFoundation.MFStartup(MediaFoundation.Version, 0));
        MediaFoundation.IMFSourceReader? reader = null;
        try
        {
            MediaFoundation.Check(MediaFoundation.MFCreateSourceReaderFromURL(path, null, out reader));
            MediaFoundation.Check(reader.SetStreamSelection(AllStreams, false));
            MediaFoundation.Check(reader.SetStreamSelection(FirstAudioStream, true));

            // Float at whatever rate and channel count the file holds: the reader decodes to it, and says which.
            MediaFoundation.Check(MediaFoundation.MFCreateMediaType(out var wanted));
            try
            {
                MediaFoundation.Check(wanted.SetGUID(MediaFoundation.MajorType, MediaFoundation.MediaTypeAudio));
                MediaFoundation.Check(wanted.SetGUID(MediaFoundation.Subtype, MediaFoundation.FormatFloat));
                MediaFoundation.Check(reader.SetCurrentMediaType(FirstAudioStream, IntPtr.Zero, wanted));
            }
            finally { Marshal.ReleaseComObject(wanted); }

            // What the decoder decodes to is settled by the first buffer it decodes: AAC at 24 kHz or less is announced at twice its rate
            // and in stereo, as if it carried SBR and parametric stereo, until a frame shows it carries neither. Read before that, a
            // 22.05 kHz mono file would play four times too fast. So the first buffer is decoded first, and the format read after it.
            MediaFoundation.IMFSample? first = null;
            var ended = false;
            while (first is null && !ended)
            {
                MediaFoundation.Check(reader.ReadSample(FirstAudioStream, 0, out _, out uint flags, out _, out first));
                ended = (flags & EndOfStream) != 0;
            }

            uint rate, channels;
            MediaFoundation.Check(reader.GetCurrentMediaType(FirstAudioStream, out var decoded));
            try
            {
                MediaFoundation.Check(decoded.GetUINT32(MediaFoundation.AudioSamplesPerSecond, out rate));
                MediaFoundation.Check(decoded.GetUINT32(MediaFoundation.AudioChannels, out channels));
            }
            finally { Marshal.ReleaseComObject(decoded); }

            var held = new float[8192];
            var heldCount = 0;
            if (first is not null)
            {
                try { heldCount = Hold(first, (int)channels, ref held); }
                finally { Marshal.ReleaseComObject(first); }
            }

            // A source that cannot say how long it lasts (a stream still being written) leaves the length unknown.
            long frames = reader.GetPresentationAttribute(MediaSource, MediaFoundation.PresentationDuration, out var duration) >= 0
                ? (duration.Value * rate + TicksPerSecond / 2) / TicksPerSecond
                : 0;
            return (reader, (int)rate, (int)channels, frames, held, heldCount, ended);
        }
        catch
        {
            if (reader is not null) Marshal.ReleaseComObject(reader);
            MediaFoundation.MFShutdown();
            throw;
        }
    }

    public int SampleRate { get; }

    public int Channels { get; }

    public long Frames { get; }

    public long Position { get; private set; }

    public int Read(Span<float> interleaved)
    {
        try { return ReadDecoded(interleaved); }
        catch (COMException failure) { throw MediaFoundationSoundDecoder.Undecodable(_path, failure); }
    }

    public void Seek(long frame)
    {
        try { SeekDecoded(frame); }
        catch (COMException failure) { throw MediaFoundationSoundDecoder.Undecodable(_path, failure); }
    }

    private int ReadDecoded(Span<float> interleaved)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int wanted = interleaved.Length - interleaved.Length % Channels, written = 0;
        while (written < wanted)
        {
            if (_heldAt >= _heldCount && !Next()) break;
            int n = Math.Min(wanted - written, _heldCount - _heldAt);
            _held.AsSpan(_heldAt, n).CopyTo(interleaved[written..]);
            _heldAt += n;
            written += n;
        }
        Position += written / Channels;
        return written;
    }

    private void SeekDecoded(long frame)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        frame = Math.Max(0, frame);
        _heldAt = _heldCount = 0;
        Position = frame;
        if (Frames > 0 && frame >= Frames)
        {
            Position = Frames;
            _ended = true;
            _seekingTo = -1;
            return;
        }

        var at = new MediaFoundation.PropVariant { Type = MediaFoundation.PropVariant.Int64, Value = frame * TicksPerSecond / SampleRate };
        MediaFoundation.Check(_reader.SetCurrentPosition(Guid.Empty, in at));
        _ended = false;
        _seekingTo = frame;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Marshal.ReleaseComObject(_reader);
        MediaFoundation.MFShutdown();
    }

    /// <summary>The frame a time in Media Foundation's 100 ns falls on, to the nearest.</summary>
    private long FrameAt(long ticks) => (ticks * SampleRate + TicksPerSecond / 2) / TicksPerSecond;

    /// <summary>The next decoded buffer held, from the frame a seek asked for where one is landing; false once the sound has ended.</summary>
    private bool Next()
    {
        while (!_ended)
        {
            MediaFoundation.Check(_reader.ReadSample(FirstAudioStream, 0, out _, out uint flags, out long time, out var sample));
            if ((flags & EndOfStream) != 0) _ended = true;
            if (sample is null) continue;
            try { _heldCount = Hold(sample, Channels, ref _held); }
            finally { Marshal.ReleaseComObject(sample); }
            _heldAt = 0;

            if (_seekingTo >= 0)
            {
                long ahead = _seekingTo - FrameAt(time);
                if (ahead * Channels >= _heldCount) continue;   // all of this buffer comes before the frame asked for
                if (ahead > 0) _heldAt = (int)ahead * Channels;
                _seekingTo = -1;
            }
            if (_heldAt < _heldCount) return true;
        }
        return false;
    }

    /// <summary>Copies the sample's sound into <paramref name="held"/>, grown to take it; how many values it holds, whole frames only.</summary>
    private static int Hold(MediaFoundation.IMFSample sample, int channels, ref float[] held)
    {
        MediaFoundation.Check(sample.ConvertToContiguousBuffer(out var buffer));
        try
        {
            MediaFoundation.Check(buffer.Lock(out IntPtr data, out _, out uint length));
            try
            {
                int count = (int)(length / sizeof(float));
                count -= count % channels;
                if (held.Length < count) held = new float[count];
                Marshal.Copy(data, held, 0, count);
                return count;
            }
            finally { buffer.Unlock(); }
        }
        finally { Marshal.ReleaseComObject(buffer); }
    }
}
