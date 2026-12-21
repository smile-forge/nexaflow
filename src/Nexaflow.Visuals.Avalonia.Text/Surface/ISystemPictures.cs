using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Markdown.Prose;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Surface;

/// <summary>
/// What the text surface asks of the operating system beyond Avalonia's own decoders: a picture in a format only the system reads — a TIFF,
/// an HD Photo, whatever codecs the machine has — and a Windows metafile, which no decoder reads, played. The app installs its system's
/// answer (<see cref="SystemPictures.Use"/>); where none is, such a picture is not drawn.
/// </summary>
public interface ISystemPictures
{
    /// <summary><paramref name="bytes"/>' first frame, as the system reads it, its colour profile not applied; null where it reads none.</summary>
    SystemPicture? Decode(byte[] bytes);

    /// <summary>An enhanced metafile (EMF) played onto white at its own size, no wider or taller than <paramref name="largest"/> pixels; null where none is read.</summary>
    SystemPicture? PlayEnhanced(byte[] emf, int largest);

    /// <summary>
    /// A Windows metafile of the older kind (WMF) played onto white, its mapping and extent as <paramref name="played"/> says — what one written
    /// into RTF carries beside it — at its own size, no wider or taller than <paramref name="largest"/> pixels; null where none is read.
    /// </summary>
    SystemPicture? PlayWindows(byte[] wmf, PictureMetafile? played, int largest);
}

/// <summary>A picture the system made: its pixels top-down as premultiplied BGRA, four bytes each with no padding.</summary>
public sealed record SystemPicture(int Width, int Height, byte[] Bgra);

/// <summary>The system's answer the surface reads, installed by the app before anything is drawn.</summary>
public static class SystemPictures
{
    /// <summary>The answer installed; null where the app has none from its system.</summary>
    public static ISystemPictures? Current { get; private set; }

    /// <summary>Installs <paramref name="system"/>'s answer.</summary>
    public static void Use(ISystemPictures system)
    {
        ArgumentNullException.ThrowIfNull(system);
        Current = system;
    }

    /// <summary><paramref name="picture"/> as a picture drawn at the reader's 96 to the inch: a pixel of it to a device-independent pixel.</summary>
    internal static AvaloniaPicture Picture(SystemPicture picture) =>
        new(SKImage.FromPixelCopy(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Premul), picture.Bgra, picture.Width * 4)
            ?? throw new InvalidOperationException($"Skia makes no picture of {picture.Width} by {picture.Height} pixels"));
}
