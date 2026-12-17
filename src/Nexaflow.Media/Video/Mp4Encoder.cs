using Nexaflow.IO.Common.Video;

namespace Nexaflow.Media.Video;

/// <summary>
/// Writes 8-bit RGB frames as an H.264 video in an MP4, through the encoders the OS has (<see cref="IMp4Encoder"/>): for code that
/// makes clips but has no media stack, such as the AI host. Frames are turned into BT.709 limited-range YUV here and the file says
/// so, so every player shows the colours as made. Where it is asked for sound (<see cref="Mp4Audio"/>), PCM goes in beside the frames
/// and is written as AAC. Frames and sound go in a piece at a time, so a clip is never held whole; the MP4 is finished by
/// <see cref="Finish"/>.
/// </summary>
public sealed class Mp4Encoder : IDisposable
{
    private readonly int _width, _height;
    private readonly Mp4Audio? _audio;
    private readonly IMp4Writer _writer;
    private readonly byte[] _yuv;
    private long _frames;
    private bool _finished, _disposed;

    /// <param name="system">The OS's encoders.</param>
    /// <param name="destination">Where the MP4 is written: a stream that can seek, since the file's index is written last.</param>
    /// <param name="audio">The sound the clip carries, where it carries any.</param>
    /// <exception cref="IOException">The OS has no H.264 or AAC encoder — Windows' N editions without their Media Feature Pack.</exception>
    public Mp4Encoder(IMp4Encoder system, Stream destination, int width, int height, int framesPerSecond, Mp4Audio? audio = null)
    {
        ArgumentNullException.ThrowIfNull(system);
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanSeek || !destination.CanWrite) throw new ArgumentException("An MP4 is written to a stream that can seek.", nameof(destination));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(framesPerSecond);
        if (width % 2 != 0 || height % 2 != 0) throw new ArgumentException($"H.264 takes frames of even sides, not {width}x{height}.");

        _width = width;
        _height = height;
        _audio = audio;
        _yuv = new byte[width * height * 3 / 2];
        _writer = system.Open(destination, width, height, framesPerSecond, audio);
    }

    /// <summary>How many frames have gone in.</summary>
    public long Frames => _frames;

    /// <summary>The next frame: <paramref name="rgb"/> holds it row by row, three bytes a pixel.</summary>
    public void AddFrame(ReadOnlySpan<byte> rgb)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished) throw new InvalidOperationException("The clip is finished.");
        if (rgb.Length != _width * _height * 3)
            throw new ArgumentException($"A {_width}x{_height} RGB frame takes {_width * _height * 3} bytes, not {rgb.Length}.", nameof(rgb));

        Yuv.FromRgb(rgb, _width, _height, _yuv);
        _writer.AddFrame(_yuv);
        _frames++;
    }

    /// <summary>The next of the clip's sound: <paramref name="interleaved"/> holds whole frames of its channels in turn, following on from the last.</summary>
    public void AddAudio(ReadOnlySpan<short> interleaved)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished) throw new InvalidOperationException("The clip is finished.");
        if (_audio is not { } audio) throw new InvalidOperationException("The clip was made without sound.");
        if (interleaved.Length == 0) return;
        if (interleaved.Length % audio.Channels != 0)
            throw new ArgumentException($"Sound of {audio.Channels} channels goes in whole frames, not {interleaved.Length} values.", nameof(interleaved));

        _writer.AddAudio(interleaved);
    }

    /// <summary>Encodes what is still in the encoder and writes the MP4's index; the stream then holds the whole file.</summary>
    public void Finish()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished) return;
        if (_frames == 0) throw new InvalidOperationException("A clip has at least one frame.");
        _writer.Finish();
        _finished = true;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _writer.Dispose();
    }
}
