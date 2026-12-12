using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>
/// Lets the pointer through a window by answering its hit test with <c>HTTRANSPARENT</c>: Windows then asks the window beneath it,
/// which is the app's own — the one thread's windows are the ones the answer passes to.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsPointerPassThrough : IPointerPassThrough
{
    private const uint WM_NCHITTEST = 0x0084;
    private static readonly IntPtr HTTRANSPARENT = new(-1);

    /// <summary>The hook each window answers with, held as long as the window is, so it is installed once.</summary>
    private readonly ConditionalWeakTable<TopLevel, Win32Properties.CustomWndProcHookCallback> _hooked = new();

    public void LetThrough(TopLevel topLevel)
    {
        if (_hooked.TryGetValue(topLevel, out _)) return;
        Win32Properties.CustomWndProcHookCallback hook = PassThrough;
        _hooked.Add(topLevel, hook);
        Win32Properties.AddWndProcHookCallback(topLevel, hook);
    }

    private static IntPtr PassThrough(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_NCHITTEST) return IntPtr.Zero;
        handled = true;
        return HTTRANSPARENT;
    }
}
