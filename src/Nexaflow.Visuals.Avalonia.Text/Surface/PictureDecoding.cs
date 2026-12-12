using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.StarView;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// A picture's bytes decoded into a bitmap: by Avalonia's own decoders — PNG, JPEG, GIF, BMP, WebP, icons — and, for what they do not
/// read, by Windows' imaging component, which is what WPF decodes everything with: a TIFF, an HD Photo, whatever codec the machine has.
/// So a picture the WPF surface draws, this one draws too. Null where neither reads it.
/// </summary>
internal static class PictureDecoding
{
    public static Bitmap? Decode(byte[] bytes)
    {
        // A metafile no decoder reads is played, as one written into a document's own source is.
        if (EmbeddedPictures.Metafile(bytes) is { } played) return played;

        // LibreOffice's own metafile, standing for a chart or a formula it embeds: laid as the marks it draws, and painted from them.
        if (StarViewPictures.Names(bytes)) return StarViewPainted(bytes);

        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            return new Bitmap(stream);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException or NullReferenceException)
        {
            return Imaging.Decode(bytes);
        }
    }

    /// <summary>How many pixels a StarView metafile is painted at for each of the page's: as fine again, so it stays sharp at the size it is shown.</summary>
    private const double StarViewFineness = 2;

    /// <summary>The widest or tallest a StarView metafile is painted, in pixels, whatever size it says it is.</summary>
    private const double StarViewLargest = 4096;

    /// <summary>A StarView metafile laid and painted, at the size it says it is; null where it is not one this reads.</summary>
    private static Bitmap? StarViewPainted(byte[] bytes)
    {
        if (StarViewPictures.Laid(AvaloniaMedium.OnThisThread, bytes) is not { } laid) return null;

        var fineness = Math.Min(StarViewFineness, StarViewLargest / Math.Max(laid.Width, laid.Height));
    // Painted as many times larger as it is fine, then said to be that much denser: as large as it says it is, as sharp as that.
    using var painted = AvaloniaPainter.Painted(laid.Tree.Root, new LayoutRect(0, 0, laid.Width, laid.Height), fineness, Brushes.Black, null);
    if (painted is null) return null;

    var size = painted.PixelSize;
    var stride = size.Width * 4;
    var pixels = new byte[stride * size.Height];
    var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
    try
    {
        painted.CopyPixels(new PixelRect(size), held.AddrOfPinnedObject(), pixels.Length, stride);
        return new Bitmap(painted.Format ?? PixelFormats.Bgra8888, painted.AlphaFormat ?? AlphaFormat.Premul, held.AddrOfPinnedObject(), size,
                          new Vector(96 * fineness, 96 * fineness), stride);
    }
    finally
    {
        held.Free();
    }
    }

    /// <summary>Windows' imaging component, asked for the first frame of a picture as premultiplied blue, green, red and alpha.</summary>
    private static class Imaging
    {
        private static readonly Guid FactoryClass = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
        private static readonly Guid Premultiplied = new("6fddc324-4e03-4bfe-b185-3d77768dc910");

        public static Bitmap? Decode(byte[] bytes)
        {
            IWICImagingFactory? factory = null;
            IStream? stream = null;
            IWICBitmapDecoder? decoder = null;
            IWICBitmapFrameDecode? frame = null;
            IWICBitmapSource? converted = null;

            try
            {
                var made = CoCreateInstance(FactoryClass, IntPtr.Zero, 1, typeof(IWICImagingFactory).GUID, out var created);
                if (made < 0) return null;
                factory = (IWICImagingFactory)created;

                stream = SHCreateMemStream(bytes, (uint)bytes.Length);
                if (stream is null) return null;

                // Ignore the colour profile, as the WPF surface's decoders are told to: a document's pictures are drawn as their pixels say.
                if (factory.CreateDecoderFromStream(stream, IntPtr.Zero, 0, out decoder) < 0 || decoder is null) return null;
                if (decoder.GetFrame(0, out frame) < 0 || frame is null) return null;
                if (WICConvertBitmapSource(Premultiplied, frame, out converted) < 0 || converted is null) return null;
                if (converted.GetSize(out var width, out var height) < 0 || width == 0 || height == 0) return null;

                var stride = (int)width * 4;
                var pixels = new byte[stride * (int)height];
                var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                try
                {
                    if (converted.CopyPixels(IntPtr.Zero, (uint)stride, (uint)pixels.Length, held.AddrOfPinnedObject()) < 0) return null;

                    return new Bitmap(PixelFormats.Bgra8888, AlphaFormat.Premul, held.AddrOfPinnedObject(), new PixelSize((int)width, (int)height),
                                      new Vector(96, 96), stride);
                }
                finally
                {
                    held.Free();
                }
            }
            catch (COMException)
            {
                return null;
            }
            finally
            {
                foreach (var held in new object?[] { converted, frame, decoder, stream, factory })
                    if (held is not null) Marshal.ReleaseComObject(held);
            }
        }

        [DllImport("ole32.dll")]
        private static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint context, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out object made);

        [DllImport("shlwapi.dll")]
        private static extern IStream? SHCreateMemStream(byte[] bytes, uint length);

        [DllImport("windowscodecs.dll")]
        private static extern int WICConvertBitmapSource(in Guid format, IWICBitmapSource source, out IWICBitmapSource converted);

        [ComImport, Guid("0000000c-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IStream
        {
        }

        [ComImport, Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWICImagingFactory
        {
            [PreserveSig] int CreateDecoderFromFilename();
            [PreserveSig] int CreateDecoderFromStream(IStream stream, IntPtr vendor, int options, out IWICBitmapDecoder decoder);
        }

        [ComImport, Guid("9edde9e7-8dee-47ea-99df-e6faf2ed44bf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWICBitmapDecoder
        {
            [PreserveSig] int QueryCapability();
            [PreserveSig] int Initialize();
            [PreserveSig] int GetContainerFormat();
            [PreserveSig] int GetDecoderInfo();
            [PreserveSig] int CopyPalette();
            [PreserveSig] int GetMetadataQueryReader();
            [PreserveSig] int GetPreview();
            [PreserveSig] int GetColorContexts();
            [PreserveSig] int GetThumbnail();
            [PreserveSig] int GetFrameCount();
            [PreserveSig] int GetFrame(uint index, out IWICBitmapFrameDecode frame);
        }

        [ComImport, Guid("00000120-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWICBitmapSource
        {
            [PreserveSig] int GetSize(out uint width, out uint height);
            [PreserveSig] int GetPixelFormat();
            [PreserveSig] int GetResolution();
            [PreserveSig] int CopyPalette();
            [PreserveSig] int CopyPixels(IntPtr rectangle, uint stride, uint size, IntPtr into);
        }

        [ComImport, Guid("3b16811b-6a43-4ec9-a813-3d930c13b940"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IWICBitmapFrameDecode : IWICBitmapSource
        {
        }
    }
}
