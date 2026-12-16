using Nexaflow.IO.Common.Sound;
using Nexaflow.IO.Common.Video;
using Nexaflow.IO.Native;
using Nexaflow.Media.Audio;

namespace Nexaflow.Tests.Components.Media;

/// <summary>This machine's media stack, as the app is handed it (<see cref="NativeSystem"/>): made once for the suite.</summary>
internal static class SystemMedia
{
    private static readonly Lazy<NativeSystem> Native = new(NativeSystem.ForThisMachine);

    public static ISoundDevices Sound => Native.Value.Sound;

    public static IMp4Encoder Video => Native.Value.Video;

    /// <summary>Sound files opened as the app opens them: Ogg by Media's own decoders, the rest by the OS's.</summary>
    public static SoundFiles Songs => new(Native.Value.SoundDecoder);
}
