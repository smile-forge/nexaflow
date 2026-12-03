using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Graphics.Colors;
using UglyToad.PdfPig.Images;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.XObjects;

namespace Nexaflow.IO.Documents.Pdf.Resources;

/// <summary>
/// A document's picture decoded into the pixels the engine draws (<see cref="PdfRaster"/>): its samples through its filters
/// (<see cref="PdfFilterProvider"/>), its <c>/Decode</c> array and its colour space, and its <c>/SMask</c>, <c>/Mask</c> or colour
/// key made its alpha.
/// <para>
/// An ordinary picture is opaque <see cref="LayoutPixelFormat.Gray8"/> or <see cref="LayoutPixelFormat.Rgb24"/>, or
/// <see cref="LayoutPixelFormat.Bgra32"/> where a mask gives it alpha. An image mask — a stencil — is
/// <see cref="LayoutPixelFormat.Indexed1"/> over a palette of clear and opaque black: a bit a sample, which is all it ever holds,
/// its alpha saying where it paints and the paint it is drawn with saying what.
/// </para>
/// </summary>
internal static class PdfPictureDecoding
{
    /// <summary>A stencil's two colours: where it lets nothing through, and where its paint shows.</summary>
    private static readonly LayoutColor[] StencilPalette = [new LayoutColor(0, 0, 0, 0), new LayoutColor(255, 0, 0, 0)];

    /// <summary>
    /// <paramref name="image"/> decoded, or null where it cannot be — a colour space or filter there is no way through, or samples
    /// that end before the image does.
    /// </summary>
    public static PdfRaster? Decode(IPdfImage image)
    {
        var width = image.WidthInSamples;
        var height = image.HeightInSamples;
        if (width <= 0 || height <= 0) return null;

        if (image.IsImageMask)
            return image.TryGetBytesAsMemory(out var bits)
                ? new PdfRaster(Stencil(bits.Span, width, height, Inverted(image.Decode)), stencil: true, image.Interpolate)
                : null;

        var details = image.ColorSpaceDetails;
        if (details is null or UnsupportedColorSpaceDetails || details.BaseType == ColorSpace.Pattern) return null;
        if (!TryReadSamples(image, details, out var memory, out var embedded)) return null;

        // The soft mask is read before the samples: an image preblended with its matte colour has the matte taken back out of it by
        // its opacity, after its Decode array and before its colour space (ISO 32000-2, 11.6.5.3).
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
        if (components is not (1 or 3 or 4) || samples.Length < width * height * components) return null;

        var alpha = Alpha(image, width, height, components, samples, softMask, embedded);

        // CMYK goes through Windows' colour management a whole image at a time, once its colour key has been read from the inks
        // it was keyed in.
        byte[] colours;
        if (components == 4)
        {
            colours = PdfPressCmyk.Convert(samples, width, height, image.RenderingIntent);
            components = 3;
        }
        else
        {
            colours = samples[..(width * height * components)].ToArray();
        }

        // A soft mask may be finer than the image it masks — a word set as one flat colour with its letters in the mask — and both
        // are stretched over the same square: the picture is as fine as the finer of the two.
        byte[]? levels = null;
        if (alpha is { } mask)
        {
            levels = mask.Levels;
            if (mask.Width != width || mask.Height != height)
            {
                var toWidth = Math.Max(width, mask.Width);
                var toHeight = Math.Max(height, mask.Height);
                colours = Resampled(colours, width, height, components, toWidth, toHeight);
                levels = Resampled(mask.Levels, mask.Width, mask.Height, 1, toWidth, toHeight);
                width = toWidth;
                height = toHeight;
            }
        }

        return new PdfRaster(Pixels(colours, width, height, components, levels), stencil: false, image.Interpolate);
    }

    /// <summary>Whether a mask's <c>Decode</c> array turns its samples over, so a set bit means "show".</summary>
    private static bool Inverted(IReadOnlyList<double>? decode) => decode is { Count: >= 2 } && decode[0] > decode[1];

    /// <summary>
    /// One bit a sample, set where the paint shows. A PDF image mask paints where a sample is 0 (or 1, with an inverted
    /// <c>Decode</c>); the palette puts that on entry 1, opaque, and the rest on entry 0, clear.
    /// </summary>
    private static LayoutPixels Stencil(ReadOnlySpan<byte> bits, int width, int height, bool inverted)
    {
        var stride = (width + 7) / 8;
        var pixels = new byte[stride * height];
        var length = Math.Min(bits.Length, pixels.Length);
        for (var i = 0; i < length; i++)
            pixels[i] = inverted ? bits[i] : (byte)~bits[i];

        return new LayoutPixels(pixels, width, height, LayoutPixelFormat.Indexed1, StencilPalette);
    }

    /// <summary>Whether the image's mask is an <c>/SMask</c>, rather than a <c>/Mask</c> image.</summary>
    private static bool HasSoftMask(IPdfImage image) =>
        image.MaskImage is not null && image.ImageDictionary.ContainsKey(NameToken.Smask);

    /// <summary>The levels of the image's <c>/SMask</c>, at its own resolution; null where it has none.</summary>
    private static (byte[] Levels, int Width, int Height)? SoftMaskAlpha(IPdfImage image) =>
        HasSoftMask(image) ? MaskAlpha(image.MaskImage!) : null;

    /// <summary>
    /// A soft mask's levels on the image's own grid, which is where a matte is taken out of its samples. A <c>/Matte</c> asks for a
    /// mask the image's size; one that is not is resampled for the unmixing, and drawn at its own resolution.
    /// </summary>
    private static byte[] OnImageGrid((byte[] Levels, int Width, int Height) mask, int width, int height) =>
        mask.Width == width && mask.Height == height
            ? mask.Levels
            : Resampled(mask.Levels, mask.Width, mask.Height, 1, width, height);

    /// <summary>
    /// How much of each sample shows, at the resolution it was given in: a soft mask's own, which need not be the image's, or the
    /// image's for a colour key. Null where every sample shows. An <c>/SMask</c> takes the place of the opacity in the image's own
    /// data, and either takes the place of a <c>/Mask</c> (ISO 32000-2, 8.9.5, table 87).
    /// </summary>
    private static (byte[] Levels, int Width, int Height)? Alpha(IPdfImage image, int width, int height, int components,
        ReadOnlySpan<byte> samples, (byte[] Levels, int Width, int Height)? softMask, (byte[] Levels, int Width, int Height)? embedded)
    {
        if (HasSoftMask(image)) return softMask;
        if (embedded is { } own) return own;
        if (image.MaskImage is { } mask) return MaskAlpha(mask);

        if (image.ImageDictionary.TryGet(NameToken.Mask, out ArrayToken range) && range is not null &&
            KeyedAlpha(image, range, width, height, components, samples) is { } keyed)
            return (keyed, width, height);

        return null;
    }

    /// <summary>
    /// The image's samples, and the opacity its own data carries as its soft mask. A JPEG 2000 image is decoded here rather than
    /// through its filter, so its colour and its opacity come from the one decode, and its colour space says how many of its
    /// components are colour (<see cref="PdfJpxSamples"/>).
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

    /// <summary>A mask image's levels, at its own resolution.</summary>
    private static (byte[] Levels, int Width, int Height)? MaskAlpha(IPdfImage mask)
    {
        var maskWidth = mask.WidthInSamples;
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
    /// Samples of <paramref name="components"/> bytes each, <paramref name="width"/> by <paramref name="height"/>, over a grid of
    /// <paramref name="toWidth"/> by <paramref name="toHeight"/> covering the same square: each cell takes the sample it falls in,
    /// as the image's own grid would place it.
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
    /// A colour-key mask: samples whose every component falls within the given ranges are clear. The ranges are in the image's
    /// sample values, so they are taken through the same conversion as the samples.
    /// </summary>
    private static byte[]? KeyedAlpha(IPdfImage image, ArrayToken range, int width, int height, int components, ReadOnlySpan<byte> samples)
    {
        var details = image.ColorSpaceDetails!;
        var count = details.NumberOfColorComponents;
        if (range.Length < count * 2) return null;

        var low = new byte[count];
        var high = new byte[count];
        for (var c = 0; c < count; c++)
        {
            if (range[c * 2] is not NumericToken min || range[c * 2 + 1] is not NumericToken max) return null;
            low[c] = (byte)Math.Clamp(min.Int, 0, 255);
            high[c] = (byte)Math.Clamp(max.Int, 0, 255);
        }

        var lowConverted = ColorSpaceDetailsByteConverter.Convert(details, low, 8, 1, 1).ToArray();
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
    /// The samples as pixels, in the smallest format that holds them: grey and RGB samples are taken as they are, and only a picture
    /// with alpha is spread out to four bytes a pixel.
    /// </summary>
    private static LayoutPixels Pixels(byte[] samples, int width, int height, int components, byte[]? alpha)
    {
        if (alpha is null) return new LayoutPixels(samples, width, height, components == 1 ? LayoutPixelFormat.Gray8 : LayoutPixelFormat.Rgb24);

        var count = width * height;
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

        return new LayoutPixels(pixels, width, height);
    }
}
