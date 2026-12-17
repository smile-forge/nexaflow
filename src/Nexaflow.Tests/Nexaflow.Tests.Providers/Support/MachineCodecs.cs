using Nexaflow.IO.Common.Imaging;
using Nexaflow.IO.Common.Video;
using Nexaflow.IO.Native;

namespace Nexaflow.Tests.Providers.Support;

/// <summary>This machine's own picture codecs and video encoders, as the host hands the AI host's providers them: made once for the suite.</summary>
internal static class MachineCodecs
{
    private static readonly Lazy<NativeSystem> Native = new(NativeSystem.ForThisMachine);

    public static IPictureDecoder Pictures => Native.Value.Pictures;

    public static IMp4Encoder Films => Native.Value.Video;
}
