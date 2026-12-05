using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>Lets whichever process this one hands a launch to bring its window forward: Windows gives the foreground only to a
/// process the foreground one allows.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsForegroundHandoff : IForegroundHandoff
{
    private const int AsfwAny = -1;

    public void AllowAny() => AllowSetForegroundWindow(AsfwAny);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
