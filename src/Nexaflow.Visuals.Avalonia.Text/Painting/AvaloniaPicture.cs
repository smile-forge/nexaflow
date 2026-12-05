using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>A picture a host handed over, as the image Avalonia draws: a bitmap, or a drawing sized to what its writer asked for.</summary>
public sealed class AvaloniaPicture(IImage picture) : LayoutPicture
{
    public IImage Source { get; } = picture;

    public override double Width => Source.Size.Width;

    public override double Height => Source.Size.Height;

    public override LayoutPixels? Pixels(double widest)
    {
        if (Source is not Bitmap bitmap) return null;

        var size = bitmap.PixelSize;
        Bitmap? scaled = null;
        if (size.Width > widest && widest >= 1)
        {
            var down = widest / size.Width;
            scaled = bitmap.CreateScaledBitmap(new PixelSize((int)Math.Max(1, Math.Round(widest)), Math.Max(1, (int)Math.Round(size.Height * down))),
                                               BitmapInterpolationMode.HighQuality);
            bitmap = scaled;
            size = bitmap.PixelSize;
        }

        try
        {
            return new LayoutPixels(Straight(bitmap), size.Width, size.Height);
        }
        finally
        {
            scaled?.Dispose();
        }
    }

    /// <summary>
    /// <paramref name="bitmap"/>'s pixels as blue, green, red and alpha, the colour as it is however much of it shows: read as they are
    /// where it holds them so, and otherwise drawn into a picture that does and read from that.
    /// </summary>
    private static byte[] Straight(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var stride = size.Width * 4;
        var pixels = new byte[stride * size.Height];
        var premultiplied = true;

        var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            if (bitmap.Format == PixelFormats.Bgra8888)
            {
                bitmap.CopyPixels(new PixelRect(size), held.AddrOfPinnedObject(), pixels.Length, stride);
                premultiplied = bitmap.AlphaFormat == AlphaFormat.Premul;
            }
            else
            {
                using var drawn = new RenderTargetBitmap(size, new Vector(96, 96));
                using (var dc = drawn.CreateDrawingContext()) dc.DrawImage(bitmap, new Rect(0, 0, size.Width, size.Height));
                drawn.CopyPixels(new PixelRect(size), held.AddrOfPinnedObject(), pixels.Length, stride);
            }
        }
        finally
        {
            held.Free();
        }

        if (premultiplied)
            for (var at = 0; at < pixels.Length; at += 4)
            {
                var alpha = pixels[at + 3];
                if (alpha is 0 or 255) continue;

                for (var channel = 0; channel < 3; channel++) pixels[at + channel] = (byte)Math.Min(255, (pixels[at + channel] * 255 + (alpha / 2)) / alpha);
            }

        return pixels;
    }

    /// <summary>
    /// <paramref name="picture"/> as the engine holds a picture — the one handle for it, whichever thread asks, so what was laid out with it
    /// is known to be laid out with the same picture again.
    /// </summary>
    public static AvaloniaPicture Of(IImage picture) => Held.GetValue(picture, static source => new AvaloniaPicture(source));

    private static readonly ConditionalWeakTable<IImage, AvaloniaPicture> Held = [];

    /// <summary>
    /// <paramref name="pixels"/> as a bitmap, a pixel of it to a device-independent pixel, held in the fewest bytes Avalonia keeps it
    /// in — a grey a byte, two colours a bit where they are black and white — so a scan is not held four times over.
    /// </summary>
    public static Bitmap Bitmap(LayoutPixels pixels)
    {
        var (bytes, format, alpha, stride) = pixels.Format switch
        {
            LayoutPixelFormat.Pbgra32 => (pixels.Bytes, PixelFormats.Bgra8888, AlphaFormat.Premul, pixels.Stride),
            LayoutPixelFormat.Rgb24 => (pixels.Bytes, PixelFormats.Rgb24, AlphaFormat.Opaque, pixels.Stride),
            LayoutPixelFormat.Gray8 => (pixels.Bytes, PixelFormats.Gray8, AlphaFormat.Opaque, pixels.Stride),
            LayoutPixelFormat.Indexed1 when BlackOnWhite(pixels.Palette) => (pixels.Bytes, PixelFormats.BlackWhite, AlphaFormat.Opaque, pixels.Stride),
            LayoutPixelFormat.Indexed1 => (Expanded(pixels), PixelFormats.Bgra8888, AlphaFormat.Unpremul, pixels.Across * 4),
            _ => (pixels.Bytes, PixelFormats.Bgra8888, AlphaFormat.Unpremul, pixels.Stride),
        };

        var held = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            return new Bitmap(format, alpha, held.AddrOfPinnedObject(), new PixelSize(Math.Max(1, pixels.Across), Math.Max(1, pixels.Down)),
                              new Vector(96, 96), stride);
        }
        finally
        {
            held.Free();
        }
    }

    /// <summary>Whether a two-colour picture's bits stand for black and then white, as Avalonia's one-bit pictures read them.</summary>
    private static bool BlackOnWhite(IReadOnlyList<LayoutColor>? palette) =>
        palette is null || (palette.Count == 2 && palette[0] == LayoutColor.Of(0, 0, 0) && palette[1] == LayoutColor.Of(255, 255, 255));

    /// <summary>A two-colour picture of some other two colours, a pixel to four bytes.</summary>
    private static byte[] Expanded(LayoutPixels pixels)
    {
        var palette = pixels.Palette ?? [LayoutColor.Of(0, 0, 0), LayoutColor.Of(255, 255, 255)];
        var expanded = new byte[pixels.Across * pixels.Down * 4];

        for (var y = 0; y < pixels.Down; y++)
            for (var x = 0; x < pixels.Across; x++)
            {
                var bit = (pixels.Bytes[(y * pixels.Stride) + (x >> 3)] >> (7 - (x & 7))) & 1;
                var colour = palette[Math.Min(bit, palette.Count - 1)];
                var at = ((y * pixels.Across) + x) * 4;
                (expanded[at], expanded[at + 1], expanded[at + 2], expanded[at + 3]) = (colour.B, colour.G, colour.R, colour.A);
            }

        return expanded;
    }
}
