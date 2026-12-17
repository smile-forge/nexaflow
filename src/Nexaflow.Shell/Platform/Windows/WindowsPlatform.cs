using System.Runtime.Versioning;
using Nexaflow.IO.Native.Windows;
using Nexaflow.Shell.Platform.Windows.Printing;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>The platform services as Windows answers them.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsPlatform
{
    internal static PlatformServices Create()
    {
        var monitors = new WindowsMonitors();
        return new PlatformServices(
            monitors,
            new WindowsPowerSource(),
            () => new WindowsClipboardWatch(),
            new WindowsJumpList(),
            new WindowsForegroundHandoff(),
            window => new WindowsPlacement(window, monitors),
            window => new WindowsCloak(window),
            new WindowsUserIdleClock(),
            new WindowsFontSmoothing(),
            new WindowsPointerPassThrough(),
            new WindowsSystemInput(),
            new WindowsScreenSampling(monitors),
            new WindowsPrintSpooler(),
            new WindowsSurfacePictures(new PictureDecoder()),
            new WindowsAccessibilityBridge());
    }
}
