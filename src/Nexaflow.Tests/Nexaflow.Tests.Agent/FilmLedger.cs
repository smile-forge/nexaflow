using System.Security.Cryptography;
using System.Text;

using Nexaflow.IO.Common.Video;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// An MP4 encoder that encodes nothing: what it is given — the frame's size and rate, how many frames, a hash of them, how much
/// sound — written as a line of text in the file's place. Two films made alike write the same line, at once, where the OS's
/// encoder takes many seconds a film on a machine with no video encoder of its own.
/// </summary>
internal sealed class FilmLedger : IMp4Encoder
{
    public IMp4Writer Open(Stream destination, int width, int height, int framesPerSecond, Mp4Audio? audio) =>
        new Written(destination, $"{width}x{height}@{framesPerSecond}{(audio is { } a ? $" sound {a.SampleRate}x{a.Channels}" : "")}");

    private sealed class Written(Stream destination, string shape) : IMp4Writer
    {
        private readonly IncrementalHash _frames = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private int _count;
        private long _samples;

        public void AddFrame(ReadOnlySpan<byte> nv12)
        {
            _frames.AppendData(nv12);
            _count++;
        }

        public void AddAudio(ReadOnlySpan<short> interleaved) => _samples += interleaved.Length;

        public void Finish() =>
            destination.Write(Encoding.UTF8.GetBytes($"{shape} frames {_count} {Convert.ToHexString(_frames.GetHashAndReset())[..16]} samples {_samples}"));

        public void Dispose() => _frames.Dispose();
    }
}
