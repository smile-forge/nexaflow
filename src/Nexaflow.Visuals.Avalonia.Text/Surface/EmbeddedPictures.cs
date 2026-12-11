using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Markdown.Prose;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// A picture written into a document's own source (<see cref="EmbeddedPicture"/>), decoded into something to draw: a PNG, a JPEG or a
/// bitmap by the picture decoders (<see cref="PictureDecoding"/>), and a Windows metafile — which no decoder reads — played by GDI onto
/// a bitmap, as the WPF surface plays it.
///
/// <para>
/// <strong>Decoded once.</strong> A document is laid out again whenever its room changes, and the same reading of it holds the same
/// pictures, so what each decodes to is kept for as long as the picture is.
/// </para>
/// </summary>
public static class EmbeddedPictures
{
    /// <summary>The widest or tallest a metafile is played at, in pixels, whatever size it says it is.</summary>
    private const int Largest = 4096;

    private static readonly ConditionalWeakTable<EmbeddedPicture, Decoding> Decoded = new();

    /// <summary>What was made of one picture: the bitmap, or nothing where its bytes are not a picture this machine reads — and the last size it was drawn at.</summary>
    private sealed class Decoding(Bitmap? bitmap)
    {
        public Bitmap? Bitmap { get; } = bitmap;

        /// <summary>What it was last drawn as, and at which text size — swapped whole, so a thread reading it sees one or the other.</summary>
        public SizedPicture? Sized { get; set; }
    }

    /// <summary>A picture as drawn for text of one size.</summary>
    private sealed record SizedPicture(double TextSize, IImage Picture);

    /// <summary>
    /// <paramref name="picture"/>, decoded and drawn at the size its writer asked for — measured in the size the source calls ordinary text,
    /// which is drawn at <paramref name="textSize"/> — or its own size where they did not say. Null where its bytes are not a picture this
    /// machine can read.
    /// </summary>
    public static IImage? Drawn(EmbeddedPicture picture, double textSize)
    {
        var decoding = Decoded.GetValue(picture, static read => new Decoding(Decode(read)));
        if (decoding.Bitmap is not { } bitmap) return null;

        // The one drawn at this size last time, so a document laid out again draws the same picture rather than one that looks the same.
        if (decoding.Sized is { } kept && kept.TextSize == textSize) return kept.Picture;

        var (wide, tall) = Size(picture, bitmap, textSize);
        IImage drawn = bitmap;

        if (Math.Abs(wide - bitmap.Size.Width) >= 0.5 || Math.Abs(tall - bitmap.Size.Height) >= 0.5)
        {
            // Drawn at the size asked for rather than resampled to it, so it stays as sharp as its pixels allow.
            drawn = new DrawingImage(new ImageDrawing { ImageSource = bitmap, Rect = new Rect(0, 0, wide, tall) });
        }

        decoding.Sized = new SizedPicture(textSize, drawn);
        return drawn;
    }

    /// <summary>How big it is drawn: as asked, keeping its shape where only one side was asked for.</summary>
    private static (double Wide, double Tall) Size(EmbeddedPicture picture, Bitmap bitmap, double textSize)
    {
        var wide = picture.Width is > 0 ? picture.Width.Value * textSize : (double?)null;
        var tall = picture.Height is > 0 ? picture.Height.Value * textSize : (double?)null;
        var own = bitmap.Size;

        if (wide is null && tall is null) return (own.Width, own.Height);

        var aspect = own.Height > 0 ? own.Width / own.Height : 1;

        return (wide ?? tall!.Value * aspect, tall ?? wide!.Value / aspect);
    }

    private static Bitmap? Decode(EmbeddedPicture picture)
    {
        try
        {
            return picture.MediaType switch
            {
                "image/emf" => Played(EnhancedFrom(picture.Bytes)),
                "image/wmf" => Played(EnhancedFrom(picture.Bytes, picture.Metafile)),
                _ => PictureDecoding.Decode(picture.Bytes),
            };
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException or ExternalException or OverflowException)
        {
            // Not a picture, or not one this machine reads: nothing is drawn for it.
            return null;
        }
    }

    // ── Metafiles ───────────────────────────────────────────────────────────

    /// <summary>
    /// A metafile as a file holds it — an enhanced one, a placeable Windows one whose header says how large it is drawn, or a bare Windows one —
    /// played onto a bitmap at its own size; null for bytes that are none of them, or that GDI does not read.
    /// </summary>
    internal static Bitmap? Metafile(byte[] bytes)
    {
        try
        {
            if (bytes.Length > 44 && BitConverter.ToUInt32(bytes, 0) == 1 && BitConverter.ToUInt32(bytes, 40) == Native.EnhancedSignature)
                return Played(EnhancedFrom(bytes));

            if (bytes.Length > Native.PlaceableSize && BitConverter.ToUInt32(bytes, 0) == Native.PlaceableKey)
            {
                // Its box in its own units, and how many of those make an inch: the size it is drawn at, in hundredths of a millimetre.
                var inch = BitConverter.ToUInt16(bytes, 14) is > 0 and var units ? units : 1440;
                var picture = new Native.MetafilePicture
                {
                    Mapping = Native.Anisotropic,
                    Width = (int)Math.Round(Math.Abs(BitConverter.ToInt16(bytes, 10) - BitConverter.ToInt16(bytes, 6)) * 2540.0 / inch),
                    Height = (int)Math.Round(Math.Abs(BitConverter.ToInt16(bytes, 12) - BitConverter.ToInt16(bytes, 8)) * 2540.0 / inch),
                };

                var records = bytes[Native.PlaceableSize..];
                return Played(Native.SetWinMetaFileBits((uint)records.Length, records, IntPtr.Zero, ref picture));
            }

            if (bytes.Length > 18 && BitConverter.ToUInt16(bytes, 0) is 1 or 2 && BitConverter.ToUInt16(bytes, 2) == 9)
                return Played(EnhancedFrom(bytes, null));

            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ExternalException or OverflowException)
        {
            return null;
        }
    }

    /// <summary>An enhanced metafile's bytes, as GDI holds one.</summary>
    private static IntPtr EnhancedFrom(byte[] bytes) => Native.SetEnhMetaFileBits((uint)bytes.Length, bytes);

    /// <summary>
    /// A Windows metafile's bytes, made into an enhanced one with what playing it needs said about it — its mapping mode and extent, which a
    /// metafile written into RTF carries beside it rather than in a header of its own.
    /// </summary>
    private static IntPtr EnhancedFrom(byte[] bytes, PictureMetafile? played)
    {
        var picture = new Native.MetafilePicture
        {
            Mapping = played?.Mapping is > 0 and var mapping ? mapping : Native.Anisotropic,
            Width = played?.Width ?? 0,
            Height = played?.Height ?? 0,
        };

        return Native.SetWinMetaFileBits((uint)bytes.Length, bytes, IntPtr.Zero, ref picture);
    }

    /// <summary>
    /// An enhanced metafile played onto a white bitmap at its own size, at the reader's pixel density — and let go of, whatever happens. Null
    /// where GDI could not read it.
    /// </summary>
    private static Bitmap? Played(IntPtr metafile)
    {
        if (metafile == IntPtr.Zero) return null;

        try
        {
            var header = new byte[Native.HeaderSize];
            if (Native.GetEnhMetaFileHeader(metafile, (uint)header.Length, header) == 0) return null;

            // Its frame, in hundredths of a millimetre.
            var frame = MemoryMarshal.Cast<byte, int>(header.AsSpan(Native.FrameAt, 16));
            var wide = Math.Clamp((int)Math.Round((frame[2] - frame[0]) / 2540.0 * 96), 1, Largest);
            var tall = Math.Clamp((int)Math.Round((frame[3] - frame[1]) / 2540.0 * 96), 1, Largest);

            return Painted(metafile, wide, tall);
        }
        finally
        {
            Native.DeleteEnhMetaFile(metafile);
        }
    }

    /// <summary>The metafile played onto a <paramref name="wide"/> by <paramref name="tall"/> bitmap, white where it draws nothing.</summary>
    private static Bitmap? Painted(IntPtr metafile, int wide, int tall)
    {
        var dc = Native.CreateCompatibleDC(IntPtr.Zero);
        if (dc == IntPtr.Zero) return null;

        var info = new Native.BitmapInfo { Size = 40, Width = wide, Height = -tall, Planes = 1, BitCount = 32 };
        var section = Native.CreateDIBSection(dc, ref info, 0, out var bits, IntPtr.Zero, 0);

        try
        {
            if (section == IntPtr.Zero) return null;

            var old = Native.SelectObject(dc, section);
            var stride = wide * 4;
            var pixels = new byte[stride * tall];

            // White underneath, as the page the writer drew it on was.
            Array.Fill(pixels, (byte)0xFF);
            Marshal.Copy(pixels, 0, bits, pixels.Length);

            var area = new Native.Rectangle { Right = wide, Bottom = tall };
            Native.PlayEnhMetaFile(dc, metafile, ref area);
            Native.GdiFlush();

            Marshal.Copy(bits, pixels, 0, pixels.Length);
            Native.SelectObject(dc, old);

            // GDI leaves the fourth byte of what it drew empty, so the pixels are read as having none: every one is opaque.
            for (var at = 3; at < pixels.Length; at += 4) pixels[at] = 0xFF;

            var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                return new Bitmap(PixelFormats.Bgra8888, AlphaFormat.Opaque, held.AddrOfPinnedObject(), new PixelSize(wide, tall), new Vector(96, 96), stride);
            }
            finally
            {
                held.Free();
            }
        }
        finally
        {
            if (section != IntPtr.Zero) Native.DeleteObject(section);
            Native.DeleteDC(dc);
        }
    }

    private static class Native
    {
        /// <summary><c>MM_ANISOTROPIC</c>: what a metafile written into RTF is played in where it says nothing.</summary>
        public const int Anisotropic = 8;

        /// <summary>How much of an <c>ENHMETAHEADER</c> is read, and where in it the frame is.</summary>
        public const int HeaderSize = 108;

        public const int FrameAt = 24;

        [StructLayout(LayoutKind.Sequential)]
        public struct MetafilePicture
        {
            public int Mapping;
            public int Width;
            public int Height;
            public IntPtr Handle;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BitmapInfo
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
        public struct Rectangle
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("gdi32.dll")] public static extern IntPtr SetEnhMetaFileBits(uint size, byte[] bytes);
        [DllImport("gdi32.dll")] public static extern IntPtr SetWinMetaFileBits(uint size, byte[] bytes, IntPtr reference, ref MetafilePicture picture);
        [DllImport("gdi32.dll")] public static extern uint GetEnhMetaFileHeader(IntPtr metafile, uint size, byte[] header);
        [DllImport("gdi32.dll")] public static extern bool DeleteEnhMetaFile(IntPtr metafile);
        [DllImport("gdi32.dll")] public static extern bool PlayEnhMetaFile(IntPtr dc, IntPtr metafile, ref Rectangle area);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] public static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] public static extern bool GdiFlush();

        /// <summary>What an enhanced metafile's header says it is, at its fortieth byte: " EMF".</summary>
        public const uint EnhancedSignature = 0x464D4520;

        /// <summary>What a placeable Windows metafile opens with, and how long its header is.</summary>
        public const uint PlaceableKey = 0x9AC6CDD7;

        public const int PlaceableSize = 22;
    }
}
