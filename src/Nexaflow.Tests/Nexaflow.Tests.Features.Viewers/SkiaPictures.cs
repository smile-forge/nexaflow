using System.IO;
using System.Runtime.InteropServices;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;

namespace Nexaflow.Tests.Features;

/// <summary>
/// Pictures as Skia holds them — premultiplied BGRA, belonging to no thread — for a test that reads a page's pixels, scales a picture,
/// or holds what Avalonia painted against a picture another renderer drew.
/// </summary>
internal static class SkiaPictures
{
    /// <summary><paramref name="picture"/>, as Avalonia painted it.</summary>
    public static SKBitmap Of(global::Avalonia.Media.Imaging.Bitmap picture) => Decoded(AvaloniaPainter.Png(picture));

    /// <summary>A PNG's pixels, its colours taken as they are written: no profile is applied.</summary>
    public static SKBitmap Decoded(byte[] png)
    {
        using var codec = SKCodec.Create(new MemoryStream(png)) ?? throw new InvalidDataException("not a picture Skia reads");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        return SKBitmap.Decode(codec, info) ?? throw new InvalidDataException("a picture Skia could not decode");
    }

    /// <summary>A picture of <paramref name="bgra"/>, premultiplied, its rows <paramref name="stride"/> bytes apart.</summary>
    public static SKBitmap Of(byte[] bgra, int width, int height, int stride)
    {
        var picture = new SKBitmap(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        for (var y = 0; y < height; y++) Marshal.Copy(bgra, y * stride, picture.GetPixels() + y * picture.RowBytes, width * 4);
        return picture;
    }

    /// <summary>The top left <paramref name="width"/> by <paramref name="height"/> of <paramref name="picture"/>, as premultiplied BGRA rows with nothing between them.</summary>
    public static byte[] Bgra(SKBitmap picture, int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (var y = 0; y < height; y++) Marshal.Copy(picture.GetPixels() + y * picture.RowBytes, pixels, y * width * 4, width * 4);
        return pixels;
    }

    /// <summary><paramref name="picture"/> as a PNG.</summary>
    public static byte[] Png(SKBitmap picture)
    {
        using var png = picture.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }
}
