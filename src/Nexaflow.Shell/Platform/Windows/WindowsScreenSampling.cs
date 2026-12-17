using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Avalonia;
using Avalonia.Controls;

using Nexaflow.Visuals.Avalonia.Common.Controls;

using PixelRect = Avalonia.PixelRect;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>The screen as Windows lets it be sampled: the desktop copied through GDI, and the monitors and pointer <see cref="IMonitors"/> reads.</summary>
[SupportedOSPlatform("windows")]
internal sealed partial class WindowsScreenSampling(IMonitors monitors) : IScreenSampling
{
    private const int SrcCopy = 0x00CC0020, CaptureBlt = 0x40000000;
    private const int VirtualLeft = 76, VirtualTop = 77, VirtualWidth = 78, VirtualHeight = 79;   // SM_XVIRTUALSCREEN … SM_CYVIRTUALSCREEN
    private const uint NoActivate = 0x0010, ShowWindow = 0x0040;                                  // SWP_NOACTIVATE, SWP_SHOWWINDOW
    private static readonly IntPtr TopMost = new(-1);                                             // HWND_TOPMOST

    public ScreenPicture Photograph()
    {
        int left = GetSystemMetrics(VirtualLeft), top = GetSystemMetrics(VirtualTop);
        int width = GetSystemMetrics(VirtualWidth), height = GetSystemMetrics(VirtualHeight);
        var screenDc = GetDC(IntPtr.Zero);
        var memoryDc = CreateCompatibleDC(screenDc);

        // A top-down 32-bit section: BitBlt writes the desktop straight into memory this process can read.
        var header  = new BitmapInfoHeader { Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 };
        var section = CreateDIBSection(screenDc, ref header, 0, out var bits, IntPtr.Zero, 0);
        var old     = SelectObject(memoryDc, section);
        try
        {
            BitBlt(memoryDc, 0, 0, width, height, screenDc, left, top, SrcCopy | CaptureBlt);
            var pixels = new byte[width * 4 * height];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return new ScreenPicture(pixels, new PixelSize(width, height), new PixelPoint(left, top));
        }
        finally
        {
            SelectObject(memoryDc, old);
            DeleteObject(section);
            DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public IReadOnlyList<PixelRect> Monitors()
        => [.. monitors.Read().Select(monitor => new PixelRect(monitor.Bounds.Left, monitor.Bounds.Top, monitor.Bounds.Width, monitor.Bounds.Height))];

    public PixelPoint Pointer()
    {
        var (x, y) = monitors.Pointer();
        return new PixelPoint(x, y);
    }

    public void PlaceOver(Window window, PixelRect bounds)
        => SetWindowPos(Win32.HandleOf(window), TopMost, bounds.X, bounds.Y, bounds.Width, bounds.Height, ShowWindow | NoActivate);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ColoursUsed;
        public int ColoursImportant;
    }

    [LibraryImport("user32.dll")] private static partial int GetSystemMetrics(int index);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [LibraryImport("user32.dll")] private static partial IntPtr GetDC(IntPtr hwnd);
    [LibraryImport("user32.dll")] private static partial int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [LibraryImport("gdi32.dll")] private static partial IntPtr CreateCompatibleDC(IntPtr dc);
    [LibraryImport("gdi32.dll")] private static partial IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfoHeader header, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [LibraryImport("gdi32.dll")] private static partial IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(IntPtr obj);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(IntPtr dc);
    [LibraryImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(IntPtr dest, int x, int y, int cx, int cy, IntPtr src, int sx, int sy, int rop);
}
