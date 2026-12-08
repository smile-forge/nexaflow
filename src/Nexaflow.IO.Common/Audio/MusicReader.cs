using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Nexaflow.IO.Common.Video;

namespace Nexaflow.IO.Common.Audio;

/// <summary>
/// A song read as 16-bit stereo PCM at <see cref="SampleRate"/>, whatever it is stored as — MP3, AAC, WMA, FLAC, WAV, whatever
/// Windows reads — through Media Foundation's source reader, which decodes it and brings it to that rate and to two channels. Read
/// a buffer at a time, so a song is never held whole, and started again from its beginning when a slideshow outlasts it.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class MusicReader : IDisposable
{
    public const int SampleRate = 48_000;
    public const int Channels = 2;

    private const uint FirstAudioStream = 0xFFFFFFFD;   // MF_SOURCE_READER_FIRST_AUDIO_STREAM
    private const uint AllStreams = 0xFFFFFFFE;         // MF_SOURCE_READER_ALL_STREAMS
    private const uint EndOfStream = 0x2;               // MF_SOURCE_READERF_ENDOFSTREAM

    private readonly MediaFoundation.IMFSourceReader _reader;
    private short[] _held = [];
    private int _heldAt;
    private bool _disposed;

    /// <exception cref="COMException">Windows cannot read the file as sound.</exception>
    public MusicReader(string path)
    {
        MediaFoundation.Check(MediaFoundation.MFStartup(MediaFoundation.Version, 0));
        try
        {
            MediaFoundation.Check(MediaFoundation.MFCreateSourceReaderFromURL(path, null, out _reader));
            MediaFoundation.Check(_reader.SetStreamSelection(AllStreams, false));
            MediaFoundation.Check(_reader.SetStreamSelection(FirstAudioStream, true));
            MediaFoundation.Check(MediaFoundation.MFCreateMediaType(out var pcm));
            try
            {
                MediaFoundation.DescribePcm(pcm, SampleRate, Channels);
                MediaFoundation.Check(_reader.SetCurrentMediaType(FirstAudioStream, IntPtr.Zero, pcm));
            }
            finally { Marshal.ReleaseComObject(pcm); }
        }
        catch
        {
            if (_reader is not null) Marshal.ReleaseComObject(_reader);
            MediaFoundation.MFShutdown();
            throw;
        }
    }

    /// <summary>The song has been read to its end.</summary>
    public bool Ended { get; private set; }

    /// <summary>
    /// The next of the song into <paramref name="interleaved"/> — left and right in turn — as much as it holds or the song has left;
    /// how many values were written, 0 once it has ended.
    /// </summary>
    public int Read(Span<short> interleaved)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        int written = 0;
        while (written < interleaved.Length)
        {
            if (_heldAt >= _held.Length && !Next()) break;
            int n = Math.Min(interleaved.Length - written, _held.Length - _heldAt);
            _held.AsSpan(_heldAt, n).CopyTo(interleaved[written..]);
            _heldAt += n;
            written += n;
        }
        return written;
    }

    /// <summary>Back to the song's beginning.</summary>
    public void Restart()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var start = new MediaFoundation.PropVariant { Type = MediaFoundation.PropVariant.Int64, Value = 0 };
        MediaFoundation.Check(_reader.SetCurrentPosition(Guid.Empty, in start));
        _held = [];
        _heldAt = 0;
        Ended = false;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Marshal.ReleaseComObject(_reader);
        MediaFoundation.MFShutdown();
    }

    /// <summary>The next decoded buffer of the song held; false once it has ended.</summary>
    private bool Next()
    {
        while (!Ended)
        {
            MediaFoundation.Check(_reader.ReadSample(FirstAudioStream, 0, out _, out uint flags, out _, out var sample));
            if ((flags & EndOfStream) != 0) Ended = true;
            if (sample is null) continue;
            try
            {
                MediaFoundation.Check(sample.ConvertToContiguousBuffer(out var buffer));
                try
                {
                    MediaFoundation.Check(buffer.Lock(out IntPtr data, out _, out uint length));
                    try
                    {
                        _held = new short[length / sizeof(short)];
                        Marshal.Copy(data, _held, 0, _held.Length);
                    }
                    finally { buffer.Unlock(); }
                }
                finally { Marshal.ReleaseComObject(buffer); }
            }
            finally { Marshal.ReleaseComObject(sample); }
            _heldAt = 0;
            if (_held.Length > 0) return true;
        }
        return false;
    }
}
