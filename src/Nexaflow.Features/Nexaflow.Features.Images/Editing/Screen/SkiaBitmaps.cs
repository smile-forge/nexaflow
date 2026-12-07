using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace Nexaflow.Features.Images.Editing.Screen;

/// <summary>Skia pictures as Avalonia bitmaps.</summary>
public static class SkiaBitmaps
{
    /// <summary>
    /// An sRGB copy of <paramref name="picture"/> — safe to make on any thread and hand to the UI thread, for pictures made once
    /// (thumbnails) rather than a stream of frames.
    /// </summary>
    public static Bitmap ToBitmap(SKImage picture)
    {
        using var srgb = new SKBitmap(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        if (!picture.ReadPixels(srgb.Info, srgb.GetPixels(), srgb.RowBytes, 0, 0))
            throw new InvalidOperationException("The rendered picture could not be read back.");
        return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, srgb.GetPixels(), new PixelSize(srgb.Width, srgb.Height), new Vector(96, 96), srgb.RowBytes);
    }
}
