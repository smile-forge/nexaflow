using System.Runtime.InteropServices;
using Avalonia.Controls;

using SessionRect = Nexaflow.Session.Models.PixelRect;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>The Win32 shapes and calls the Windows platform services share.</summary>
internal static class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT { public int Left, Top, Right, Bottom; }

    internal static SessionRect ToPixelRect(RECT r) => new(r.Left, r.Top, r.Right, r.Bottom);

    /// <summary>The window's native handle; zero while it has none.</summary>
    internal static IntPtr HandleOf(TopLevel window) => window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    internal const uint MONITOR_DEFAULTTONEAREST = 2;

    [DllImport("user32.dll")]
    internal static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("dwmapi.dll")]
    internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    internal static extern bool EnableWindow(IntPtr hwnd, bool enable);
}
