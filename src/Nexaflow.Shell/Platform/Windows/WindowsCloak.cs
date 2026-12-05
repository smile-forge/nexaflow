using System.Runtime.Versioning;
using Avalonia.Controls;

using static Nexaflow.Shell.Platform.Windows.Win32;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>
/// A window hidden by the compositor: cloaked, it is shown as far as Windows and Avalonia are concerned — it lays out and draws —
/// but nothing of it reaches the screen and the window switcher passes it by. Disabled, Windows activates it for nothing.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsCloak(Window window) : IWindowCloak
{
    private const int DWMWA_CLOAK = 13;

    public void Cloak(bool cloaked)
    {
        var hwnd = HandleOf(window);
        if (hwnd == IntPtr.Zero) return;
        int value = cloaked ? 1 : 0;
        DwmSetWindowAttribute(hwnd, DWMWA_CLOAK, ref value, sizeof(int));
    }

    public void AllowActivation(bool allowed)
    {
        var hwnd = HandleOf(window);
        if (hwnd != IntPtr.Zero) EnableWindow(hwnd, allowed);
    }
}
