using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// A picture, as the Skia image the painter draws and the size it is drawn at where nothing sizes it. Made either from a Skia image — what a
/// picture's bytes or pixels are decoded to — or from a bitmap a host already holds; each makes the other the first time it is asked for it.
/// </summary>
public sealed class AvaloniaPicture : LayoutPicture
{
    private SKImage? _image;
    private Bitmap? _source;
    private readonly Lock _making = new();

    /// <summary>A bitmap a host holds, drawn its own size.</summary>
    public AvaloniaPicture(Bitmap source)
    {
        _source = source;
        Width = source.Size.Width;
        Height = source.Size.Height;
    }

    /// <summary><paramref name="image"/>, drawn <paramref name="width"/> by <paramref name="height"/> device-independent pixels where nothing sizes it.</summary>
    public AvaloniaPicture(SKImage image, double width, double height)
    {
        _image = image;
        Width = width;
        Height = height;
    }

    /// <summary><paramref name="image"/>, a pixel of it to a device-independent pixel.</summary>
    public AvaloniaPicture(SKImage image) : this(image, image.Width, image.Height)
    {
    }

    public override double Width { get; }

    public override double Height { get; }

    /// <summary>The picture as Skia draws it — a host's bitmap read into one the first time it is drawn.</summary>
    public SKImage Image
    {
        get
        {
            if (Volatile.Read(ref _image) is { } image) return image;

            lock (_making) return _image ??= Read(_source!);
        }
    }

    /// <summary>The picture as an Avalonia bitmap, as dense as it is drawn — the host's own, or made from the image the first time it is asked for.</summary>
    public Bitmap Source
    {
        get
        {
            if (Volatile.Read(ref _source) is { } source) return source;

            lock (_making) return _source ??= Made(_image!, Width, Height);
        }
    }

    public override LayoutPixels? Pixels(double widest)
    {
        var image = Image;
        var (across, down) = (image.Width, image.Height);
        if (across > widest && widest >= 1)
            (across, down) = ((int)Math.Max(1, Math.Round(widest)), Math.Max(1, (int)Math.Round(down * widest / across)));

        var info = new SKImageInfo(across, down, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var pixels = new byte[info.BytesSize];
        var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using var into = new SKPixmap(info, held.AddrOfPinnedObject(), info.RowBytes);
            var read = across == image.Width && down == image.Height
                ? image.ReadPixels(into)
                : image.ScalePixels(into, new SKSamplingOptions(SKCubicResampler.Mitchell));
            return read ? new LayoutPixels(pixels, across, down) : null;
        }
        finally
        {
            held.Free();
        }
    }

    /// <summary>
    /// <paramref name="picture"/> as the engine holds a picture — the one handle for it, whichever thread asks, so what was laid out with it
    /// is known to be laid out with the same picture again.
    /// </summary>
    public static AvaloniaPicture Of(Bitmap picture) => Held.GetValue(picture, static source => new AvaloniaPicture(source));

    private static readonly ConditionalWeakTable<Bitmap, AvaloniaPicture> Held = [];

    /// <summary>
    /// <paramref name="pixels"/> as a Skia image, held in the fewest bytes Skia draws from — a grey a byte, two colours that are black and
    /// white a byte of grey, and four bytes for anything else.
    /// </summary>
    public static SKImage Skia(LayoutPixels pixels)
    {
        var (across, down) = (Math.Max(1, pixels.Across), Math.Max(1, pixels.Down));

        var (bytes, colour, alpha, stride) = pixels.Format switch
        {
            LayoutPixelFormat.Pbgra32 => (pixels.Bytes, SKColorType.Bgra8888, SKAlphaType.Premul, pixels.Stride),
            LayoutPixelFormat.Rgb24 => (Widened(pixels), SKColorType.Bgra8888, SKAlphaType.Opaque, across * 4),
            LayoutPixelFormat.Gray8 => (pixels.Bytes, SKColorType.Gray8, SKAlphaType.Opaque, pixels.Stride),
            LayoutPixelFormat.Indexed1 when BlackOnWhite(pixels.Palette) => (Greyed(pixels), SKColorType.Gray8, SKAlphaType.Opaque, across),
            LayoutPixelFormat.Indexed1 => (Expanded(pixels), SKColorType.Bgra8888, SKAlphaType.Unpremul, across * 4),
            _ => (pixels.Bytes, SKColorType.Bgra8888, SKAlphaType.Unpremul, pixels.Stride),
        };

        return SKImage.FromPixelCopy(new SKImageInfo(across, down, colour, alpha), bytes, stride)
               ?? throw new InvalidOperationException($"Skia makes no picture of {across} by {down} pixels");
    }

    /// <summary>
    /// <paramref name="pixels"/> as a bitmap, a pixel of it to a device-independent pixel — what a picture is written to a file as.
    /// </summary>
    public static Bitmap Bitmap(LayoutPixels pixels)
    {
        using var image = Skia(pixels);
        return Made(image, image.Width, image.Height);
    }

    /// <summary>
    /// A host's bitmap as a Skia image: its pixels read once, premultiplied — whatever it holds them as, Avalonia reads them out so.
    /// </summary>
    private static SKImage Read(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var info = new SKImageInfo(Math.Max(1, size.Width), Math.Max(1, size.Height), SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixels = new byte[info.BytesSize];
        var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            if (bitmap.Format == PixelFormats.Bgra8888)
            {
                bitmap.CopyPixels(new PixelRect(size), held.AddrOfPinnedObject(), pixels.Length, info.RowBytes);
                if (bitmap.AlphaFormat != AlphaFormat.Premul) info = info.WithAlphaType(SKAlphaType.Unpremul);
            }
            else
            {
                using var drawn = new RenderTargetBitmap(size, new Vector(96, 96));
                using (var dc = drawn.CreateDrawingContext()) dc.DrawImage(bitmap, new Rect(0, 0, size.Width, size.Height));
                drawn.CopyPixels(new PixelRect(size), held.AddrOfPinnedObject(), pixels.Length, info.RowBytes);
            }
        }
        finally
        {
            held.Free();
        }

        return SKImage.FromPixelCopy(info, pixels, info.RowBytes) ?? throw new InvalidOperationException("Skia makes no picture of a bitmap's pixels");
    }

    /// <summary><paramref name="image"/> as a bitmap <paramref name="width"/> by <paramref name="height"/> device-independent pixels: as dense as that makes it.</summary>
    private static Bitmap Made(SKImage image, double width, double height)
    {
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
        var pixels = new byte[info.BytesSize];
        var held = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            using (var into = new SKPixmap(info, held.AddrOfPinnedObject(), info.RowBytes))
                if (!image.ReadPixels(into)) throw new InvalidOperationException("Skia reads no pixels out of a picture");

            var dpi = new Vector(width > 0 ? 96 * image.Width / width : 96, height > 0 ? 96 * image.Height / height : 96);
            return new Bitmap(PixelFormats.Bgra8888, AlphaFormat.Premul, held.AddrOfPinnedObject(), new PixelSize(image.Width, image.Height), dpi, info.RowBytes);
        }
        finally
        {
            held.Free();
        }
    }

    /// <summary>Whether a two-colour picture's bits stand for black and then white.</summary>
    private static bool BlackOnWhite(IReadOnlyList<LayoutColor>? palette) =>
        palette is null || (palette.Count == 2 && palette[0] == LayoutColor.Of(0, 0, 0) && palette[1] == LayoutColor.Of(255, 255, 255));

    /// <summary>A black and white picture, a pixel to a byte of grey.</summary>
    private static byte[] Greyed(LayoutPixels pixels)
    {
        var greys = new byte[pixels.Across * pixels.Down];
        for (var y = 0; y < pixels.Down; y++)
            for (var x = 0; x < pixels.Across; x++)
                greys[(y * pixels.Across) + x] = ((pixels.Bytes[(y * pixels.Stride) + (x >> 3)] >> (7 - (x & 7))) & 1) == 0 ? (byte)0 : (byte)255;

        return greys;
    }

    /// <summary>A picture three bytes a pixel, red first, as four, blue first.</summary>
    private static byte[] Widened(LayoutPixels pixels)
    {
        var wide = new byte[pixels.Across * pixels.Down * 4];
        for (var y = 0; y < pixels.Down; y++)
            for (var x = 0; x < pixels.Across; x++)
            {
                var (from, to) = ((y * pixels.Stride) + (x * 3), ((y * pixels.Across) + x) * 4);
                (wide[to], wide[to + 1], wide[to + 2], wide[to + 3]) = (pixels.Bytes[from + 2], pixels.Bytes[from + 1], pixels.Bytes[from], 255);
            }

        return wide;
    }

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
