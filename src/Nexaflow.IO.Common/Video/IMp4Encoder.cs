namespace Nexaflow.IO.Common.Video;

/// <summary>The sound a clip carries beside its frames: 16-bit PCM of <paramref name="Channels"/> interleaved at <paramref name="SampleRate"/>, written as AAC.</summary>
public sealed record Mp4Audio(int SampleRate, int Channels);

/// <summary>
/// The H.264 and AAC encoders this OS has, writing an MP4: on the GPU's own video encoder where it has one. Frames go in as NV12 of
/// BT.709 limited-range YUV, and the file says so.
/// </summary>
public interface IMp4Encoder
{
    /// <summary>
    /// An MP4 of <paramref name="width"/> by <paramref name="height"/> frames — both even — at <paramref name="framesPerSecond"/>,
    /// written to <paramref name="destination"/>, a stream that can seek, since the file's index is written last; with
    /// <paramref name="audio"/>'s sound where it is given.
    /// </summary>
    /// <exception cref="IOException">The system has no H.264 or AAC encoder, or it will not take these frames.</exception>
    IMp4Writer Open(Stream destination, int width, int height, int framesPerSecond, Mp4Audio? audio);
}

/// <summary>An MP4 being written: frames and sound go in a piece at a time, each following on from the last, so a clip is never held whole.</summary>
public interface IMp4Writer : IDisposable
{
    /// <summary>The next frame, NV12: the luma plane, then the chroma's interleaved half-size plane, each row as wide as the frame.</summary>
    /// <exception cref="IOException">The encoder failed.</exception>
    void AddFrame(ReadOnlySpan<byte> nv12);

    /// <summary>The next of the sound: whole frames of its channels in turn.</summary>
    /// <exception cref="IOException">The encoder failed.</exception>
    void AddAudio(ReadOnlySpan<short> interleaved);

    /// <summary>Encodes what is still in the encoder and writes the MP4's index; the stream then holds the whole file.</summary>
    /// <exception cref="IOException">The encoder failed.</exception>
    void Finish();
}
