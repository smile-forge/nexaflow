using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

using Nexaflow.Providers.Common;

namespace Nexaflow.Shell.Services;

/// <summary><see cref="IPictureFitting"/> done with Avalonia's imaging — cut to the frame's shape about its centre, then scaled —
/// and a thumbnail with Skia's, beneath it, which writes WebP.</summary>
internal sealed class AvaloniaPictureFitting : IPictureFitting
{
    public MediaBytes FitToFrame(MediaBytes picture, int width, int height)
    {
        using var input  = new MemoryStream(picture.Bytes, writable: false);
        using var source = new Bitmap(input);

        double aspect = (double)width / height;
        int cutWidth  = source.PixelSize.Width, cutHeight = source.PixelSize.Height;
        if ((double)cutWidth / cutHeight > aspect) cutWidth  = Math.Max(1, (int)Math.Round(cutHeight * aspect));
        else                                       cutHeight = Math.Max(1, (int)Math.Round(cutWidth / aspect));

        var cut = new Rect((source.PixelSize.Width - cutWidth) / 2.0, (source.PixelSize.Height - cutHeight) / 2.0, cutWidth, cutHeight);

        using var fitted = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        using (var context = fitted.CreateDrawingContext())
        {
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.HighQuality }))
                context.DrawImage(source, cut, new Rect(0, 0, width, height));
        }

        using var output = new MemoryStream();
        fitted.Save(output, PngBitmapEncoderOptions.Default);
        return new MediaBytes(output.ToArray(), "image/png");
    }

    public MediaBytes ShrunkToWebp(MediaBytes picture, int longEdge)
    {
        using var source = SkiaSharp.SKBitmap.Decode(picture.Bytes) ?? throw new InvalidDataException("The picture could not be read.");
        double scale = Math.Min(1.0, (double)longEdge / Math.Max(source.Width, source.Height));
        var size = new SkiaSharp.SKImageInfo(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)));
        using var shrunk = source.Resize(size, new SkiaSharp.SKSamplingOptions(SkiaSharp.SKCubicResampler.Mitchell))
                           ?? throw new InvalidDataException("The picture could not be scaled.");
        using var image = SkiaSharp.SKImage.FromBitmap(shrunk);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Webp, 80);
        return new MediaBytes(data.ToArray(), "image/webp");
    }

    public MediaBytes? AsPng(byte[] file)
    {
        using var read = SkiaSharp.SKBitmap.Decode(file);
        if (read is null) return null;
        using var image = SkiaSharp.SKImage.FromBitmap(read);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        return new MediaBytes(data.ToArray(), "image/png");
    }
}
