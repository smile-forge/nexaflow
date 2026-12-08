using System.IO;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Features.Model3D.Rendering;

namespace Nexaflow.Features.Model3D.Controls;

/// <summary>
/// Decodes a mesh's picture for the GPU with the image codec Avalonia draws with (PNG, JPEG, WebP, BMP, GIF). The result is RGBA, top row
/// first, no wider or taller than <see cref="MaxEdge"/>. A picture it cannot read gives null, and the mesh keeps its material's colour.
/// </summary>
internal static class TexturePictures
{
    /// <summary>The longest edge a texture keeps on the GPU: every driver takes it, and a model on screen never shows more.</summary>
    public const int MaxEdge = 4096;

    public static unsafe DecodedPicture? Decode(SceneTexture texture)
    {
        try
        {
            using var stream = new MemoryStream(texture.Encoded.ToArray(), writable: false);
            using var whole = new Bitmap(stream);
            var bitmap = whole.PixelSize.Width > MaxEdge || whole.PixelSize.Height > MaxEdge
                ? whole.CreateScaledBitmap(Fit(whole.PixelSize), BitmapInterpolationMode.HighQuality)
                : whole;

            try
            {
                var (width, height) = (bitmap.PixelSize.Width, bitmap.PixelSize.Height);
                var pixels = new byte[width * height * 4];
                fixed (byte* p = pixels) bitmap.CopyPixels(new PixelRect(0, 0, width, height), (nint)p, pixels.Length, width * 4);

                // Avalonia keeps pictures as BGRA unless they say otherwise; the GPU is handed RGBA.
                if (bitmap.Format is not { } format || format == PixelFormats.Bgra8888)
                    for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 2]) = (pixels[i + 2], pixels[i]);

                return new DecodedPicture(width, height, pixels);
            }
            finally
            {
                if (!ReferenceEquals(bitmap, whole)) bitmap.Dispose();
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException or IOException or InvalidDataException)
        {
            return null;
        }
    }

    private static PixelSize Fit(PixelSize size)
    {
        var scale = (double)MaxEdge / Math.Max(size.Width, size.Height);
        return new PixelSize(Math.Max(1, (int)(size.Width * scale)), Math.Max(1, (int)(size.Height * scale)));
    }
}
