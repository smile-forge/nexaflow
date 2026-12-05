using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.TextFormatting;
using Nexaflow.Markdown.Layout;
using Nexaflow.Visuals.Text.Surface;
using Nexaflow.Visuals.Text.Fonts;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Visuals.Icons;

namespace Nexaflow.Visuals.Text.Painting;

/// <summary>A picture a host handed over, as the image WPF draws.</summary>
public sealed class WpfPicture(ImageSource picture) : LayoutPicture
{
    public ImageSource Source { get; } = picture;

    public override double Width => Source.Width;

    public override double Height => Source.Height;

    public override LayoutPixels? Pixels(double widest)
    {
        if (Source is not BitmapSource picture) return null;

        if (picture.PixelWidth > widest)
            picture = new TransformedBitmap(picture, new ScaleTransform(widest / picture.PixelWidth, widest / picture.PixelWidth));

        var square = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var stride = square.PixelWidth * 4;
        var pixels = new byte[stride * square.PixelHeight];
        square.CopyPixels(pixels, stride, 0);

        return new LayoutPixels(pixels, square.PixelWidth, square.PixelHeight);
    }

    /// <summary>
    /// <paramref name="picture"/> as the engine holds a picture — the one handle for it, whichever thread asks, so what was laid out with it
    /// is known to be laid out with the same picture again.
    /// </summary>
    public static WpfPicture Of(ImageSource picture) => Held.GetValue(picture, static source => new WpfPicture(source));

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ImageSource, WpfPicture> Held = [];

    /// <summary><paramref name="pixels"/> as a frozen bitmap, a pixel of it to a device-independent pixel.</summary>
    public static BitmapSource Bitmap(LayoutPixels pixels)
    {
        var (format, palette) = pixels.Format switch
        {
            LayoutPixelFormat.Pbgra32 => (PixelFormats.Pbgra32, (BitmapPalette?)null),
            LayoutPixelFormat.Rgb24 => (PixelFormats.Rgb24, null),
            LayoutPixelFormat.Gray8 => (PixelFormats.Gray8, null),
            LayoutPixelFormat.Indexed1 => (PixelFormats.Indexed1, new BitmapPalette(
                [.. (pixels.Palette ?? [LayoutColor.Of(0, 0, 0), LayoutColor.Of(255, 255, 255)]).Select(colour => Color.FromArgb(colour.A, colour.R, colour.G, colour.B))])),
            _ => (PixelFormats.Bgra32, null),
        };

        var picture = BitmapSource.Create(pixels.Across, pixels.Down, 96, 96, format, palette, pixels.Bytes, pixels.Stride);
        picture.Freeze();

        return picture;
    }
}
