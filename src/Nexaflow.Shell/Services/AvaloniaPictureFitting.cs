using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;

using Nexaflow.Providers.Common;

namespace Nexaflow.Shell.Services;

/// <summary><see cref="IPictureFitting"/> done with Avalonia's imaging: cut to the frame's shape about its centre, then scaled.</summary>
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
}
