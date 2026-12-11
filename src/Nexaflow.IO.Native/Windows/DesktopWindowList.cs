using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Nexaflow.IO.Common.Shell;

namespace Nexaflow.IO.Native.Windows;

/// <summary>The other applications' windows open on the desktop, as Windows lists them (EnumWindows).</summary>
[SupportedOSPlatform("windows")]
public sealed class DesktopWindowList : IDesktopWindowList
{
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    public IReadOnlyList<string> VisibleTitles(int cap)
    {
        var titles = new List<string>();
        var seen   = new HashSet<string>(StringComparer.Ordinal);

        EnumWindows((hWnd, _) =>
        {
            if (titles.Count >= cap) return false;          // stop enumerating
            if (!IsWindowVisible(hWnd)) return true;

            var length = GetWindowTextLength(hWnd);
            if (length <= 0) return true;

            var text = new StringBuilder(length + 1);
            GetWindowText(hWnd, text, text.Capacity);
            var title = text.ToString();
            if (!string.IsNullOrWhiteSpace(title) && seen.Add(title))
                titles.Add(title);
            return true;
        }, IntPtr.Zero);

        return titles;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);
}
