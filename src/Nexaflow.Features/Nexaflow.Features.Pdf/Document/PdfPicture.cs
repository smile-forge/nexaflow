using System;
using System.Collections.Generic;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nexaflow.Features.Pdf.Reading;
using Nexaflow.IO.Documents.Pdf;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Images;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.XObjects;

namespace Nexaflow.Features.Pdf.Document;

/// <summary>
/// An image from a document, decoded into a frozen bitmap that any thread can draw.
/// <para>
/// An ordinary image is opaque <see cref="PixelFormats.Gray8"/> or <see cref="PixelFormats.Rgb24"/>, or
/// <see cref="PixelFormats.Bgra32"/> when a mask gives it alpha. An image mask (a stencil) is
/// <see cref="PixelFormats.Indexed1"/> over a palette of transparent and black — one bit a sample, which is all it
/// ever holds — and is drawn in whatever paint the page sets it with.
/// </para>
/// </summary>
internal sealed class PdfPicture
{
    private PdfPicture(BitmapSource bitmap, bool isStencil)
    {
        Bitmap    = bitmap;
        IsStencil = isStencil;
    }

    /// <summary>A picture decoded elsewhere — one put in place of an image — as a page draws it; frozen.</summary>
    public static PdfPicture Of(BitmapSource bitmap) => new(bitmap.IsFrozen ? bitmap : (BitmapSource)bitmap.GetCurrentValueAsFrozen(), isStencil: false);

    /// <summary>The decoded image.</summary>
    public BitmapSource Bitmap { get; }

    /// <summary>Whether this is an image mask: its set samples show the paint it is drawn with, the rest nothing.</summary>
    public bool IsStencil { get; }

    /// <summary>
    /// Decodes <paramref name="image"/>, or returns null with why when it cannot be — a colour space or filter this
    /// reading has no way through, or samples that end before the image does.
    /// </summary>
    public static PdfPicture? TryDecode(IPdfImage image, out string? failure)
    {
        failure = null;
        var width  = image.WidthInSamples;
        var height = image.HeightInSamples;
        if (width <= 0 || height <= 0)
        {
            failure = $"{width}x{height} samples";
            return null;
        }

        try
        {
            if (image.IsImageMask)
            {
                if (!image.TryGetBytesAsMemory(out var bits))
                {
                    failure = "image mask samples could not be read";
                    return null;
                }

                return new PdfPicture(Stencil(bits.Span, width, height, Inverted(image.Decode)), isStencil: true);
            }

            var details = image.ColorSpaceDetails;
            if (details is null || details is UnsupportedColorSpaceDetails || details.BaseType == ColorSpace.Pattern)
            {
                failure = $"colour space {details?.Type.ToString() ?? "none"}";
                return null;
            }

            if (!TryReadSamples(image, details, out var memory, out var embedded))
            {
                failure = "samples could not be decoded";
                return null;
            }

            // The soft mask is read before the samples: an image preblended with its matte colour has the matte taken back out
            // of it by its opacity, after its Decode array and before its colour space (ISO 32000-2, 11.6.5.3).
            var softMask = SoftMaskAlpha(image);
            IReadOnlyList<double>? matte = null;
            ReadOnlySpan<byte> opacity = default;
            if (softMask is { } soft && image.MaskImage!.GetMatte() is { } colour)
            {
                matte = colour;
                opacity = OnImageGrid(soft, width, height);
            }

            var samples = ColorSpaceDetailsByteConverter.Convert(
                details, memory.Span, image.BitsPerComponent, width, height, image.Decode, image.RenderingIntent, matte, opacity);
            var components = details.BaseNumberOfColorComponents;
            if (components is not (1 or 3 or 4))
            {
                failure = $"{components} colour components";
                return null;
            }

            if (samples.Length < width * height * components)
            {
                failure = $"{samples.Length} bytes for {width}x{height}x{components}";
                return null;
            }

            var alpha = Alpha(image, width, height, components, samples, softMask, embedded);

            // CMYK goes through Windows' colour management a whole image at a time, once its colour key has been read
            // from the inks it was keyed in.
            if (components == 4)
            {
                samples = PdfCmyk.Convert(samples, width, height, image.RenderingIntent);
                components = 3;
            }

            // A soft mask may be finer than the image it masks — a word set as one flat colour with its letters in the
            // mask — and both are stretched over the same square: the picture is as fine as the finer of the two.
            byte[]? levels = null;
            if (alpha is { } mask)
            {
                levels = mask.Levels;
                if (mask.Width != width || mask.Height != height)
                {
                    var toWidth  = Math.Max(width, mask.Width);
                    var toHeight = Math.Max(height, mask.Height);
                    samples = Resampled(samples, width, height, components, toWidth, toHeight);
                    levels  = Resampled(mask.Levels, mask.Width, mask.Height, 1, toWidth, toHeight);
                    width   = toWidth;
                    height  = toHeight;
                }
            }

            return new PdfPicture(Colour(samples, width, height, components, levels), isStencil: false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure = ex.Message;
            return null;
        }
    }

    /// <summary>Whether a mask's <c>Decode</c> array turns its samples over, so a set bit means "show".</summary>
    private static bool Inverted(IReadOnlyList<double>? decode) => decode is { Count: >= 2 } && decode[0] > decode[1];

    /// <summary>
    /// One bit a sample, set where the paint shows. A PDF image mask paints where a sample is 0 (or 1, with an
    /// inverted <c>Decode</c>); the palette puts that on entry 1, black, and the rest on entry 0, transparent.
    /// </summary>
    private static BitmapSource Stencil(ReadOnlySpan<byte> bits, int width, int height, bool inverted)
    {
        var stride = (width + 7) / 8;
        var pixels = new byte[stride * height];
        var length = Math.Min(bits.Length, pixels.Length);
        for (var i = 0; i < length; i++)
            pixels[i] = inverted ? bits[i] : (byte)~bits[i];

        var palette = new BitmapPalette([Colors.Transparent, Colors.Black]);
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Indexed1, palette, pixels, stride);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Whether the image's mask is an <c>/SMask</c>, rather than a <c>/Mask</c> image.</summary>
    private static bool HasSoftMask(IPdfImage image) =>
        image.MaskImage is not null && image.ImageDictionary.ContainsKey(NameToken.Smask);

    /// <summary>The levels of the image's <c>/SMask</c>, at its own resolution; null where it has none.</summary>
    private static (byte[] Levels, int Width, int Height)? SoftMaskAlpha(IPdfImage image) =>
        HasSoftMask(image) ? MaskAlpha(image.MaskImage!) : null;

    /// <summary>
    /// A soft mask's levels on the image's own grid, which is where a matte is taken out of its samples. A <c>/Matte</c> asks
    /// for a mask the image's size; one that is not is resampled for the unmixing, and drawn at its own resolution.
    /// </summary>
    private static byte[] OnImageGrid((byte[] Levels, int Width, int Height) mask, int width, int height) =>
        mask.Width == width && mask.Height == height
            ? mask.Levels
            : Resampled(mask.Levels, mask.Width, mask.Height, 1, width, height);

    /// <summary>
    /// How much of each sample shows, at the resolution it was given in: a soft mask's own, which need not be the image's,
    /// or the image's for a colour key. Null where every sample shows. An <c>/SMask</c> takes the place of the opacity in the
    /// image's own data, and either takes the place of a <c>/Mask</c> (ISO 32000-2, 8.9.5, table 87).
    /// </summary>
    private static (byte[] Levels, int Width, int Height)? Alpha(IPdfImage image, int width, int height, int components,
        ReadOnlySpan<byte> samples, (byte[] Levels, int Width, int Height)? softMask, (byte[] Levels, int Width, int Height)? embedded)
    {
        if (HasSoftMask(image))
            return softMask;

        if (embedded is { } own)
            return own;

        if (image.MaskImage is { } mask)
            return MaskAlpha(mask);

        if (image.ImageDictionary.TryGet(NameToken.Mask, out ArrayToken range) && range is not null &&
            KeyedAlpha(image, range, width, height, components, samples) is { } keyed)
            return (keyed, width, height);

        return null;
    }

    /// <summary>
    /// The image's samples, and the opacity its own data carries as its soft mask. A JPEG 2000 image is decoded here rather
    /// than through its filter, so its colour and its opacity come from the one decode, and its colour space says how many of
    /// its components are colour (<see cref="PdfJpxSamples"/>).
    /// </summary>
    private static bool TryReadSamples(IPdfImage image, ColorSpaceDetails details, out Memory<byte> samples,
        out (byte[] Levels, int Width, int Height)? embedded)
    {
        if (image is XObjectImage { IsJpxEncoded: true })
        {
            var jpx = PdfJpxSamples.Read(image.RawMemory, image.ImageDictionary, details.NumberOfColorComponents);
            samples = jpx.Colour;
            embedded = jpx.Opacity is { } levels ? (levels, jpx.Width, jpx.Height) : null;
            return true;
        }

        embedded = null;
        return image.TryGetBytesAsMemory(out samples);
    }

    /// <summary>A mask image's levels, resampled to the image it masks by nearest sample.</summary>
    private static (byte[] Levels, int Width, int Height)? MaskAlpha(IPdfImage mask)
    {
        var maskWidth  = mask.WidthInSamples;
        var maskHeight = mask.HeightInSamples;
        if (maskWidth <= 0 || maskHeight <= 0 || !mask.TryGetBytesAsMemory(out var memory)) return null;

        byte[] levels;
        if (mask.IsImageMask)
        {
            // A stencil used as a mask: show where the sample would paint.
            var stride = (maskWidth + 7) / 8;
            var bits = memory.Span;
            var inverted = Inverted(mask.Decode);
            levels = new byte[maskWidth * maskHeight];
            for (var y = 0; y < maskHeight; y++)
            for (var x = 0; x < maskWidth; x++)
            {
                var at = y * stride + x / 8;
                if (at >= bits.Length) break;
                var set = (bits[at] & (0x80 >> (x % 8))) != 0;
                levels[y * maskWidth + x] = set == inverted ? (byte)255 : (byte)0;
            }
        }
        else
        {
            var details = mask.ColorSpaceDetails ?? DeviceGrayColorSpaceDetails.Instance;
            var grey = ColorSpaceDetailsByteConverter.Convert(
                details, memory.Span, mask.BitsPerComponent, maskWidth, maskHeight, mask.Decode, mask.RenderingIntent);
            if (grey.Length < maskWidth * maskHeight) return null;
            levels = grey[..(maskWidth * maskHeight)].ToArray();
        }

        return (levels, maskWidth, maskHeight);
    }

    /// <summary>
    /// Samples of <paramref name="components"/> bytes each, <paramref name="width"/> by <paramref name="height"/>, over a
    /// grid of <paramref name="toWidth"/> by <paramref name="toHeight"/> covering the same square: each cell takes the sample
    /// it falls in, as the image's own grid would place it.
    /// </summary>
    private static byte[] Resampled(ReadOnlySpan<byte> samples, int width, int height, int components, int toWidth, int toHeight)
    {
        var resampled = new byte[toWidth * toHeight * components];
        for (var y = 0; y < toHeight; y++)
        {
            var from = (int)((long)y * height / toHeight) * width;
            for (var x = 0; x < toWidth; x++)
                samples.Slice((from + (int)((long)x * width / toWidth)) * components, components)
                    .CopyTo(resampled.AsSpan((y * toWidth + x) * components, components));
        }

        return resampled;
    }

    /// <summary>
    /// A colour-key mask: samples whose every component falls within the given ranges are transparent. The ranges
    /// are in the image's sample values, so they are taken through the same conversion as the samples.
    /// </summary>
    private static byte[]? KeyedAlpha(
        IPdfImage image, ArrayToken range, int width, int height, int components, ReadOnlySpan<byte> samples)
    {
        var details = image.ColorSpaceDetails!;
        var count = details.NumberOfColorComponents;
        if (range.Length < count * 2) return null;

        var low  = new byte[count];
        var high = new byte[count];
        for (var c = 0; c < count; c++)
        {
            if (range[c * 2] is not NumericToken min || range[c * 2 + 1] is not NumericToken max) return null;
            low[c]  = (byte)Math.Clamp(min.Int, 0, 255);
            high[c] = (byte)Math.Clamp(max.Int, 0, 255);
        }

        var lowConverted  = ColorSpaceDetailsByteConverter.Convert(details, low, 8, 1, 1).ToArray();
        var highConverted = ColorSpaceDetailsByteConverter.Convert(details, high, 8, 1, 1).ToArray();
        if (lowConverted.Length < components || highConverted.Length < components) return null;

        var alpha = new byte[width * height];
        for (var p = 0; p < alpha.Length; p++)
        {
            var keyed = true;
            for (var c = 0; c < components && keyed; c++)
            {
                var v = samples[p * components + c];
                var lo = Math.Min(lowConverted[c], highConverted[c]);
                var hi = Math.Max(lowConverted[c], highConverted[c]);
                keyed = v >= lo && v <= hi;
            }

            alpha[p] = keyed ? (byte)0 : (byte)255;
        }

        return alpha;
    }

    /// <summary>
    /// The samples as a bitmap, in the smallest format that holds them: grey and RGB samples are taken as they are, and only
    /// an image with alpha is spread out to four bytes a pixel.
    /// </summary>
    private static BitmapSource Colour(ReadOnlySpan<byte> samples, int width, int height, int components, byte[]? alpha)
    {
        var count = width * height;
        BitmapSource bitmap;
        if (alpha is null)
        {
            var format = components == 1 ? PixelFormats.Gray8 : PixelFormats.Rgb24;
            bitmap = BitmapSource.Create(width, height, 96, 96, format, null, samples[..(count * components)].ToArray(), width * components);
        }
        else
        {
            var pixels = new byte[count * 4];
            if (components == 1)
            {
                for (int p = 0, at = 0; p < count; p++, at += 4)
                {
                    var grey = samples[p];
                    pixels[at] = grey;
                    pixels[at + 1] = grey;
                    pixels[at + 2] = grey;
                    pixels[at + 3] = alpha[p];
                }
            }
            else
            {
                for (int p = 0, from = 0, at = 0; p < count; p++, from += 3, at += 4)
                {
                    pixels[at] = samples[from + 2];
                    pixels[at + 1] = samples[from + 1];
                    pixels[at + 2] = samples[from];
                    pixels[at + 3] = alpha[p];
                }
            }

            bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        }

        bitmap.Freeze();
        return bitmap;
    }
}
