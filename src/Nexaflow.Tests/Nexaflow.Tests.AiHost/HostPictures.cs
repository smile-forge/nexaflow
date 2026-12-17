using Nexaflow.AiHost.Contracts;
using Nexaflow.IO.Common.Imaging;
using Nexaflow.Media.Video;
using Nexaflow.Media.Png;
using Nexaflow.IO.Common.Video;
using Nexaflow.IO.Native;

namespace Nexaflow.Tests.AiHost;

/// <summary>What the host sends as pixels, made into the files a run's results attach and the tests read back — as the app makes
/// them, the host's part ending at the pixels.</summary>
internal static class HostPictures
{
    /// <summary>A drawn picture as a PNG.</summary>
    public static byte[] AsPng(this Drawn drawn) => PngEncoder.EncodeRgb(drawn.Rgb.Span, drawn.Width, drawn.Height);

    /// <summary>This machine's video encoders, as the host hands them to the AI host's providers.</summary>
    private static readonly Lazy<IMp4Encoder> Films = new(() => NativeSystem.ForThisMachine().Video);

    /// <summary>A clip's frames, as the host sent them, as an H.264 MP4.</summary>
    public static byte[] AsMp4(this IEnumerable<FilmedFrames> frames, int width, int height, int framesPerSecond)
    {
        using var mp4 = new MemoryStream();
        using (var encoder = new Mp4Encoder(Films.Value, mp4, width, height, framesPerSecond))
        {
            int frameBytes = width * height * 3;
            foreach (var sent in frames)
                for (int at = 0; at + frameBytes <= sent.Rgb.Length; at += frameBytes) encoder.AddFrame(sent.Rgb.Span.Slice(at, frameBytes));
            encoder.Finish();
        }
        return mp4.ToArray();
    }
}
