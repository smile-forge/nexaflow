using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Nexaflow.IO.Common.Video;

namespace Nexaflow.IO.Native.Windows;

/// <summary>
/// The H.264 and AAC encoders Windows has built in, through Media Foundation's sink writer: hardware transforms allowed, so the GPU's
/// own video encoder does the work where it has one. A Windows N edition without its Media Feature Pack has neither, and says so.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class MediaFoundationMp4Encoder : IMp4Encoder
{
    public IMp4Writer Open(Stream destination, int width, int height, int framesPerSecond, Mp4Audio? audio)
    {
        try { return new Writer(destination, width, height, framesPerSecond, audio); }
        catch (COMException failure) { throw Failed(failure); }
    }

    private static IOException Failed(COMException failure) => new($"Windows' video encoder failed: {failure.Message}", failure);

    private sealed class Writer : IMp4Writer
    {
        /// <summary>The bitrate a clip is written at, per pixel of each frame: generous, since a made clip is kept.</summary>
        private const double BitsPerPixel = 0.3;

        private const long TicksPerSecond = 10_000_000;

        private readonly int _framesPerSecond;
        private readonly MediaFoundation.ManagedStream _stream;
        private readonly MediaFoundation.IMFSinkWriter _writer;
        private readonly uint _streamIndex;
        private readonly Mp4Audio? _audio;
        private readonly uint _audioIndex;
        private long _frames, _audioSamples;
        private bool _disposed;

        public Writer(Stream destination, int width, int height, int framesPerSecond, Mp4Audio? audio)
        {
            _framesPerSecond = framesPerSecond;
            _stream = new MediaFoundation.ManagedStream(destination);

            MediaFoundation.Check(MediaFoundation.MFStartup(MediaFoundation.Version, 0));
            try
            {
                _writer = CreateWriter(_stream);
                _streamIndex = AddVideoStream(_writer, width, height, framesPerSecond);
                _audio = audio;
                if (audio is not null) _audioIndex = AddAudioStream(_writer, audio);
                MediaFoundation.Check(_writer.BeginWriting());
            }
            catch
            {
                MediaFoundation.MFShutdown();
                throw;
            }
        }

        public void AddFrame(ReadOnlySpan<byte> nv12)
        {
            try
            {
                long start = Time(_frames), end = Time(_frames + 1);
                Write(_streamIndex, MemoryMarshal.AsBytes(nv12), start, end - start);
                _frames++;
            }
            catch (COMException failure) { throw Failed(failure); }
        }

        public void AddAudio(ReadOnlySpan<short> interleaved)
        {
            var audio = _audio ?? throw new InvalidOperationException("The clip was made without sound.");
            try
            {
                long frames = interleaved.Length / audio.Channels;
                long start = _audioSamples * TicksPerSecond / audio.SampleRate, end = (_audioSamples + frames) * TicksPerSecond / audio.SampleRate;
                Write(_audioIndex, MemoryMarshal.AsBytes(interleaved), start, end - start);
                _audioSamples += frames;
            }
            catch (COMException failure) { throw Failed(failure); }
        }

        public void Finish()
        {
            try { MediaFoundation.Check(_writer.FinalizeWriting()); }
            catch (COMException failure) { throw Failed(failure); }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            Marshal.ReleaseComObject(_writer);
            MediaFoundation.MFShutdown();
        }

        /// <summary><paramref name="bytes"/> as one sample of stream <paramref name="index"/>, starting and lasting as given in 100 ns units.</summary>
        private void Write(uint index, ReadOnlySpan<byte> bytes, long start, long duration)
        {
            MediaFoundation.Check(MediaFoundation.MFCreateMemoryBuffer((uint)bytes.Length, out var buffer));
            try
            {
                MediaFoundation.Check(buffer.Lock(out IntPtr data, out _, out _));
                try
                {
                    unsafe { bytes.CopyTo(new Span<byte>((void*)data, bytes.Length)); }
                }
                finally { buffer.Unlock(); }
                MediaFoundation.Check(buffer.SetCurrentLength((uint)bytes.Length));

                MediaFoundation.Check(MediaFoundation.MFCreateSample(out var sample));
                try
                {
                    MediaFoundation.Check(sample.AddBuffer(buffer));
                    MediaFoundation.Check(sample.SetSampleTime(start));
                    MediaFoundation.Check(sample.SetSampleDuration(duration));
                    MediaFoundation.Check(_writer.WriteSample(index, sample));
                }
                finally { Marshal.ReleaseComObject(sample); }
            }
            finally { Marshal.ReleaseComObject(buffer); }
        }

        /// <summary>When frame <paramref name="index"/> starts, in 100 ns units: whole frames from 0, so the timestamps never drift.</summary>
        private long Time(long index) => index * TicksPerSecond / _framesPerSecond;

        private static MediaFoundation.IMFSinkWriter CreateWriter(MediaFoundation.ManagedStream stream)
        {
            MediaFoundation.Check(MediaFoundation.MFCreateMFByteStreamOnStream(stream, out IntPtr byteStream));
            try
            {
                MediaFoundation.Check(MediaFoundation.MFCreateAttributes(out var attributes, 3));
                try
                {
                    MediaFoundation.Check(attributes.SetGUID(MediaFoundation.TranscodeContainerType, MediaFoundation.ContainerMpeg4));
                    MediaFoundation.Check(attributes.SetUINT32(MediaFoundation.EnableHardwareTransforms, 1));
                    MediaFoundation.Check(attributes.SetUINT32(MediaFoundation.DisableThrottling, 1));
                    MediaFoundation.Check(MediaFoundation.MFCreateSinkWriterFromURL(null, byteStream, attributes, out var writer));
                    return writer;
                }
                finally { Marshal.ReleaseComObject(attributes); }
            }
            finally { Marshal.Release(byteStream); }
        }

        /// <summary>An H.264 High-profile stream, fed NV12 frames of the same size and rate.</summary>
        private static uint AddVideoStream(MediaFoundation.IMFSinkWriter writer, int width, int height, int framesPerSecond)
        {
            uint index;
            MediaFoundation.Check(MediaFoundation.MFCreateMediaType(out var output));
            try
            {
                Describe(output, MediaFoundation.FormatH264, width, height, framesPerSecond);
                MediaFoundation.Check(output.SetUINT32(MediaFoundation.AverageBitrate, (uint)(width * height * framesPerSecond * BitsPerPixel)));
                MediaFoundation.Check(output.SetUINT32(MediaFoundation.Mpeg2Profile, MediaFoundation.H264ProfileHigh));
                MediaFoundation.Check(writer.AddStream(output, out index));
            }
            finally { Marshal.ReleaseComObject(output); }

            MediaFoundation.Check(MediaFoundation.MFCreateMediaType(out var input));
            try
            {
                Describe(input, MediaFoundation.FormatNv12, width, height, framesPerSecond);
                MediaFoundation.Check(input.SetUINT32(MediaFoundation.DefaultStride, (uint)width));
                MediaFoundation.Check(writer.SetInputMediaType(index, input, null));
            }
            finally { Marshal.ReleaseComObject(input); }
            return index;
        }

        /// <summary>An AAC stream at 192 kbit/s, fed 16-bit PCM of the same rate and channels.</summary>
        private static uint AddAudioStream(MediaFoundation.IMFSinkWriter writer, Mp4Audio audio)
        {
            uint index;
            MediaFoundation.Check(MediaFoundation.MFCreateMediaType(out var output));
            try
            {
                MediaFoundation.Check(output.SetGUID(MediaFoundation.MajorType, MediaFoundation.MediaTypeAudio));
                MediaFoundation.Check(output.SetGUID(MediaFoundation.Subtype, MediaFoundation.FormatAac));
                MediaFoundation.Check(output.SetUINT32(MediaFoundation.AudioBitsPerSample, 16));
                MediaFoundation.Check(output.SetUINT32(MediaFoundation.AudioSamplesPerSecond, (uint)audio.SampleRate));
                MediaFoundation.Check(output.SetUINT32(MediaFoundation.AudioChannels, (uint)audio.Channels));
                MediaFoundation.Check(output.SetUINT32(MediaFoundation.AudioAverageBytesPerSecond, 24_000));
                MediaFoundation.Check(writer.AddStream(output, out index));
            }
            finally { Marshal.ReleaseComObject(output); }

            MediaFoundation.Check(MediaFoundation.MFCreateMediaType(out var input));
            try
            {
                MediaFoundation.DescribePcm(input, audio.SampleRate, audio.Channels);
                MediaFoundation.Check(writer.SetInputMediaType(index, input, null));
            }
            finally { Marshal.ReleaseComObject(input); }
            return index;
        }

        /// <summary>What both ends of the stream share: progressive frames of this size and rate, square pixels, BT.709 colour.</summary>
        private static void Describe(MediaFoundation.IMFMediaType type, Guid subtype, int width, int height, int framesPerSecond)
        {
            MediaFoundation.Check(type.SetGUID(MediaFoundation.MajorType, MediaFoundation.MediaTypeVideo));
            MediaFoundation.Check(type.SetGUID(MediaFoundation.Subtype, subtype));
            MediaFoundation.Check(type.SetUINT32(MediaFoundation.InterlaceMode, MediaFoundation.Progressive));
            MediaFoundation.Check(type.SetUINT64(MediaFoundation.FrameSize, Pair(width, height)));
            MediaFoundation.Check(type.SetUINT64(MediaFoundation.FrameRate, Pair(framesPerSecond, 1)));
            MediaFoundation.Check(type.SetUINT64(MediaFoundation.PixelAspectRatio, Pair(1, 1)));
            MediaFoundation.Check(type.SetUINT32(MediaFoundation.YuvMatrix, MediaFoundation.MatrixBt709));
            MediaFoundation.Check(type.SetUINT32(MediaFoundation.NominalRange, MediaFoundation.Range16To235));
            MediaFoundation.Check(type.SetUINT32(MediaFoundation.Primaries, MediaFoundation.PrimariesBt709));
            MediaFoundation.Check(type.SetUINT32(MediaFoundation.TransferFunction, MediaFoundation.Transfer709));
        }

        private static ulong Pair(int high, int low) => ((ulong)(uint)high << 32) | (uint)low;
    }
}
