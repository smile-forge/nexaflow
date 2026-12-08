using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Nexaflow.Features.Images.Services;

/// <summary>
/// Wraps the Windows shell's <c>IShellItemImageFactory</c> so album thumbnails come from the same
/// cache Explorer uses. It asks for a picture of the file only, never its type's icon: where Windows
/// has no thumbnail (no handler for the type, or a folder it makes none for) the answer is null, so
/// the caller draws one itself rather than showing an icon as if it were the photo. The returned
/// bitmap is immutable, so it can be handed to the UI thread from a background populate loop.
/// </summary>
internal static class ShellThumbnail
{
    /// <summary>Returns the shell's thumbnail (≈<paramref name="size"/> px square) of <paramref name="path"/>, or null where it has none.</summary>
    public static Bitmap? TryGet(string path, int size)
    {
        IShellItemImageFactory? factory = null;
        IntPtr hbitmap = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory);
            if (factory is null) return null;

            int hr = factory.GetImage(new SIZE { cx = size, cy = size }, SIIGBF.ThumbnailOnly, out hbitmap);
            if (hr != 0 || hbitmap == IntPtr.Zero) return null;
            return Pixels(hbitmap);
        }
        catch (Exception ex) when (ex is COMException or ArgumentException or UnauthorizedAccessException or IOException)
        {
            return null;
        }
        finally
        {
            if (hbitmap != IntPtr.Zero) DeleteObject(hbitmap);
            if (factory is not null) Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>
    /// The shell's bitmap as premultiplied BGRA, read top row first. A thumbnail with no alpha of its own — every pixel's zero, as a
    /// bitmap without an alpha channel reads — is opaque.
    /// </summary>
    private static Bitmap? Pixels(IntPtr hbitmap)
    {
        if (GetObject(hbitmap, Marshal.SizeOf<BITMAP>(), out var bitmap) == 0 || bitmap.bmWidth <= 0 || bitmap.bmHeight == 0) return null;
        int width = bitmap.bmWidth, height = Math.Abs(bitmap.bmHeight);
        var header = new BITMAPINFOHEADER
        {
            biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = width,
            biHeight = -height,   // top-down
            biPlanes = 1,
            biBitCount = 32,
        };
        var bits = new byte[width * height * 4];
        var dc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(dc, hbitmap, 0, (uint)height, bits, ref header, 0) != height) return null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, dc);
        }

        bool anyAlpha = false;
        for (int i = 3; i < bits.Length && !anyAlpha; i += 4) anyAlpha = bits[i] != 0;
        if (!anyAlpha)
            for (int i = 3; i < bits.Length; i += 4) bits[i] = 255;

        var handle = GCHandle.Alloc(bits, GCHandleType.Pinned);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, handle.AddrOfPinnedObject(), new PixelSize(width, height), new Vector(96, 96), width * 4);
        }
        finally
        {
            handle.Free();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [Flags]
    private enum SIIGBF
    {
        ResizeToFit   = 0x00,
        BiggerSizeOk  = 0x01,
        MemoryOnly    = 0x02,
        IconOnly      = 0x04,
        ThumbnailOnly = 0x08,
        InCacheOnly   = 0x10,
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr handle, int size, out BITMAP bitmap);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr window, IntPtr dc);
}