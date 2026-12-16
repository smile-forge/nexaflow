using System.Runtime.InteropServices;
using System.Runtime.Versioning;

using Nexaflow.IO.Common.Imaging;
using Nexaflow.Markdown.Prose;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Shell.Platform.Windows;

/// <summary>
/// Pictures as Windows reads them for the text surface: any format its imaging component has a codec for, through the machine's picture
/// decoder, and Windows metafiles played by GDI onto a bitmap, as the WPF surface plays them.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsSurfacePictures(IPictureDecoder decoder) : ISystemPictures
{
    /// <summary><c>MM_ANISOTROPIC</c>: what a metafile written into RTF is played in where it says nothing.</summary>
    private const int Anisotropic = 8;

    /// <summary>How much of an <c>ENHMETAHEADER</c> is read, and where in it the frame is.</summary>
    private const int HeaderSize = 108, FrameAt = 24;

    public SystemPicture? Decode(byte[] bytes)
    {
        try
        {
            var decoded = decoder.DecodePremultipliedBgra(bytes);
            return new SystemPicture(decoded.Width, decoded.Height, decoded.Bgra);
        }
        catch (Exception ex) when (ex is InvalidDataException or COMException)
        {
            return null;
        }
    }

    public SystemPicture? PlayEnhanced(byte[] emf, int largest) => Played(SetEnhMetaFileBits((uint)emf.Length, emf), largest);

    public SystemPicture? PlayWindows(byte[] wmf, PictureMetafile? played, int largest)
    {
        var picture = new MetafilePicture
        {
            Mapping = played?.Mapping is > 0 and var mapping ? mapping : Anisotropic,
            Width = played?.Width ?? 0,
            Height = played?.Height ?? 0,
        };

        return Played(SetWinMetaFileBits((uint)wmf.Length, wmf, IntPtr.Zero, ref picture), largest);
    }

    /// <summary>
    /// An enhanced metafile played onto a white bitmap at its own size, at the reader's pixel density — and let go of, whatever happens. Null
    /// where GDI could not read it.
    /// </summary>
    private static SystemPicture? Played(IntPtr metafile, int largest)
    {
        if (metafile == IntPtr.Zero) return null;

        try
        {
            var header = new byte[HeaderSize];
            if (GetEnhMetaFileHeader(metafile, (uint)header.Length, header) == 0) return null;

            // Its frame, in hundredths of a millimetre.
            var frame = MemoryMarshal.Cast<byte, int>(header.AsSpan(FrameAt, 16));
            var wide = Math.Clamp((int)Math.Round((frame[2] - frame[0]) / 2540.0 * 96), 1, largest);
            var tall = Math.Clamp((int)Math.Round((frame[3] - frame[1]) / 2540.0 * 96), 1, largest);

            return Painted(metafile, wide, tall);
        }
        finally
        {
            DeleteEnhMetaFile(metafile);
        }
    }

    /// <summary>The metafile played onto a <paramref name="wide"/> by <paramref name="tall"/> bitmap, white where it draws nothing.</summary>
    private static SystemPicture? Painted(IntPtr metafile, int wide, int tall)
    {
        var dc = CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return null;

        var info = new BitmapInfo { Size = 40, Width = wide, Height = -tall, Planes = 1, BitCount = 32 };
        var section = CreateDIBSection(dc, ref info, 0, out var bits, IntPtr.Zero, 0);

        try
        {
            if (section == IntPtr.Zero) return null;

            var old = SelectObject(dc, section);
            var pixels = new byte[wide * 4 * tall];

            // White underneath, as the page the writer drew it on was.
            Array.Fill(pixels, (byte)0xFF);
            Marshal.Copy(pixels, 0, bits, pixels.Length);

            var area = new Rectangle { Right = wide, Bottom = tall };
            PlayEnhMetaFile(dc, metafile, ref area);
            GdiFlush();

            Marshal.Copy(bits, pixels, 0, pixels.Length);
            SelectObject(dc, old);

            // GDI leaves the fourth byte of what it drew empty, so the pixels are read as having none: every one is opaque.
            for (var at = 3; at < pixels.Length; at += 4) pixels[at] = 0xFF;

            return new SystemPicture(wide, tall, pixels);
        }
        finally
        {
            if (section != IntPtr.Zero) DeleteObject(section);
            DeleteDC(dc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MetafilePicture
    {
        public int Mapping;
        public int Width;
        public int Height;
        public IntPtr Handle;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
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
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("gdi32.dll")] private static extern IntPtr SetEnhMetaFileBits(uint size, byte[] bytes);
    [DllImport("gdi32.dll")] private static extern IntPtr SetWinMetaFileBits(uint size, byte[] bytes, IntPtr reference, ref MetafilePicture picture);
    [DllImport("gdi32.dll")] private static extern uint GetEnhMetaFileHeader(IntPtr metafile, uint size, byte[] header);
    [DllImport("gdi32.dll")] private static extern bool DeleteEnhMetaFile(IntPtr metafile);
    [DllImport("gdi32.dll")] private static extern bool PlayEnhMetaFile(IntPtr dc, IntPtr metafile, ref Rectangle area);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
}
