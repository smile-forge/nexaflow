using Nexaflow.Media.Pictures;
using SkiaSharp;
using System.IO;


namespace Nexaflow.Features.Images.Editing.Codecs;

/// <summary>
/// TIFF, which Skia has no codec for, through Windows Imaging Component (<see cref="WindowsPictures"/>). Pixels are handed to Skia as
/// 8-bit premultiplied BGRA, or 16-bit RGBA widened to half-float when the file holds more than 8 bits a channel.
/// </summary>
public sealed class WicImageDecoder : IImageDecoder
{
    public bool Decodes(ImageContainer container) => container == ImageContainer.Tiff;

    public DecodedImage Decode(byte[] data, ImageContainer container, int? maxLongEdge)
    {
        var frame = WindowsPictures.Frame(data) ?? throw new ImageDecodeException($"Not a readable {container} image.");
        var stored = new SKSizeI(frame.Width, frame.Height);
        var colorSpace = frame.Profile is { } profile ? SKColorSpace.CreateIcc(profile) : null;

        var bitmap = frame.IsDeep ? CopyWide(frame, colorSpace) : CopyNarrow(frame, colorSpace);
        if (maxLongEdge is { } edge) bitmap = ImageDecoders.Reduce(bitmap, edge);

        var origin = frame.Orientation is >= 1 and <= 8 ? (SKEncodedOrigin)frame.Orientation : SKEncodedOrigin.TopLeft;
        return new DecodedImage(ImageDecoders.Seal(bitmap), origin, stored, container, isAnimated: false, isHighBitDepth: frame.IsDeep);
    }

    private static SKBitmap CopyNarrow(WindowsFrame frame, SKColorSpace? colorSpace)
    {
        var bitmap = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Bgra8888, SKAlphaType.Premul, colorSpace));
        Copy(frame, bitmap);
        return bitmap;
    }

    private static SKBitmap CopyWide(WindowsFrame frame, SKColorSpace? colorSpace)
    {
        using var wide = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.Rgba16161616, SKAlphaType.Unpremul, colorSpace));
        Copy(frame, wide);

        var half = new SKBitmap(new SKImageInfo(frame.Width, frame.Height, SKColorType.RgbaF16, SKAlphaType.Premul, colorSpace));
        wide.PeekPixels().ReadPixels(half.Info, half.GetPixels(), half.RowBytes);
        return half;
    }

    /// <summary>The frame's rows into the bitmap's, which may be padded.</summary>
    private static void Copy(WindowsFrame frame, SKBitmap bitmap)
    {
        var into = bitmap.GetPixelSpan();
        for (int y = 0; y < frame.Height; y++)
            frame.Pixels.AsSpan(y * frame.RowBytes, frame.RowBytes).CopyTo(into[(y * bitmap.RowBytes)..]);
    }
}
