using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>The machine's idle time as Windows keeps it: the tick of the last input any session's desktop received.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsUserIdleClock : IUserIdleClock
{
    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint cbSize;
        public uint dwTime;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetLastInputInfo(ref LastInputInfo info);

    public TimeSpan SinceLastInput
    {
        get
        {
            var info = new LastInputInfo { cbSize = (uint)Marshal.SizeOf<LastInputInfo>() };
            if (!GetLastInputInfo(ref info)) return TimeSpan.Zero;

            // Both are GetTickCount values, so unsigned subtraction stays right across the ~49-day wrap.
            return TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - info.dwTime));
        }
    }
}
