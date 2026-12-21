using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Metafiles;
using Nexaflow.Markdown.Layout.StarView;
using Nexaflow.Markdown.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// A picture's bytes decoded into a picture to draw: a Windows or a StarView metafile laid as the marks it draws and painted from them; by
/// Skia's own decoders, which Avalonia's are — PNG, JPEG, GIF, BMP, WebP, icons — and, for what they do not read, by the system's
/// (<see cref="ISystemPictures"/>): a TIFF, an HD Photo, whatever codec the machine has. Null where none reads it.
/// </summary>
internal static class PictureDecoding
{
    public static AvaloniaPicture? Decode(byte[] bytes)
    {
        // A Windows metafile — enhanced, or of the older kind — which no decoder reads: played here, laid as the marks it draws.
        if (MetafilePictures.Names(bytes)) return MetafilePainted(bytes, null);

        // LibreOffice's own metafile, standing for a chart or a formula it embeds: laid as the marks it draws, and painted from them.
        if (StarViewPictures.Names(bytes)) return StarViewPainted(bytes);

        // Decoded whole, as it is held: its pixels as the codec gives them, never turned by what its tags say.
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);
        using var decoded = codec is null ? null : SKBitmap.Decode(codec);
        if (decoded is not null)
        {
            decoded.SetImmutable();
            if (SKImage.FromBitmap(decoded) is { } image) return new AvaloniaPicture(image);
        }

        return SystemPictures.Current?.Decode(bytes) is { } system ? SystemPictures.Picture(system) : null;
    }

    /// <summary>How many pixels a picture laid as marks is painted at for each of the page's: as fine again, so it stays sharp at the size it is shown.</summary>
    private const double Fineness = 2;

    /// <summary>The widest or tallest a picture laid as marks is painted, in pixels, whatever size it says it is.</summary>
    private const double Largest = 4096;

    /// <summary>A StarView metafile laid and painted, at the size it says it is; null where it is not one this reads.</summary>
    private static AvaloniaPicture? StarViewPainted(byte[] bytes) =>
        StarViewPictures.Laid(AvaloniaMedium.OnThisThread, bytes) is { } laid ? Painted(laid) : null;

    /// <summary>
    /// A Windows metafile laid and painted, at the size it says it is — or, one written with no header of its own, the size
    /// <paramref name="played"/> says; null where it is not one this reads.
    /// </summary>
    internal static AvaloniaPicture? MetafilePainted(byte[] bytes, PictureMetafile? played) =>
        MetafilePictures.Laid(AvaloniaMedium.OnThisThread, bytes, played) is { } laid ? Painted(laid) : null;

    /// <summary>What a picture was laid as, painted as many times larger as it is fine, and drawn as large as it says it is: as sharp as that.</summary>
    private static AvaloniaPicture? Painted((LayoutTree Tree, double Width, double Height) laid)
    {
        var fineness = Math.Min(Fineness, Largest / Math.Max(laid.Width, laid.Height));
        using var painted = AvaloniaPainter.Painted(laid.Tree.Root, new LayoutRect(0, 0, laid.Width, laid.Height), fineness, Brushes.Black, null);
        if (painted is null) return null;

        var image = AvaloniaPicture.Of(painted).Image;
        return new AvaloniaPicture(image, laid.Width, laid.Height);
    }
}
