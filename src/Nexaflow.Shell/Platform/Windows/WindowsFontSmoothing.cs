using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>Windows' font smoothing, as the system's display settings have it: on, and ClearType rather than standard.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsFontSmoothing : IFontSmoothing
{
    private const uint SpiGetFontSmoothing = 0x004A, SpiGetFontSmoothingType = 0x200A, FeFontSmoothingClearType = 2;

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint parameter, ref uint value, uint update);

    public bool IsSubpixel
    {
        get
        {
            uint smoothing = 0, type = 0;
            return SystemParametersInfo(SpiGetFontSmoothing, 0, ref smoothing, 0) && smoothing != 0
                && SystemParametersInfo(SpiGetFontSmoothingType, 0, ref type, 0) && type == FeFontSmoothingClearType;
        }
    }
}
