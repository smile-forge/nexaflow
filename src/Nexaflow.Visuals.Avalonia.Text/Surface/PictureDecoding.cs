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
/// read, by the system's (<see cref="ISystemPictures"/>): a TIFF, an HD Photo, whatever codec the machine has. Null where neither reads it.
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
            return SystemPictures.Current?.Decode(bytes) is { } decoded ? SystemPictures.Bitmap(decoded) : null;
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
}
