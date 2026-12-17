using Nexaflow.Media.Tiff;
using SkiaSharp;
using System.IO;

namespace Nexaflow.Features.Images.Editing.Codecs;

/// <summary>
/// TIFF, which Skia has no codec for, by Media's own decoder (<see cref="TiffDecoder"/>). Pixels are handed to Skia as 8-bit BGRA, or 16-bit
/// RGBA widened to half-float when the file holds more than 8 bits a channel, the alpha multiplied in either way.
/// </summary>
public sealed class TiffImageDecoder : IImageDecoder
{
    public bool Decodes(ImageContainer container) => container == ImageContainer.Tiff;

    public DecodedImage Decode(byte[] data, ImageContainer container, int? maxLongEdge)
    {
        TiffPicture picture;
        try
        {
            picture = TiffDecoder.Decode(data);
        }
        catch (InvalidDataException ex)
        {
            throw new ImageDecodeException($"Not a readable {container} image: {ex.Message}");
        }
        var stored = new SKSizeI(picture.Width, picture.Height);
        var colorSpace = ColourSpaceOf(picture.Profile);

        var bitmap = Premultiplied(picture, colorSpace);
        if (maxLongEdge is { } edge) bitmap = ImageDecoders.Reduce(bitmap, edge);

        var origin = picture.Orientation is >= 1 and <= 8 ? (SKEncodedOrigin)picture.Orientation : SKEncodedOrigin.TopLeft;
        return new DecodedImage(ImageDecoders.Seal(bitmap), origin, stored, container, isAnimated: false, isHighBitDepth: picture.IsDeep);
    }

    /// <summary>The colour space a profile describes; none — so sRGB — where there is no profile, or Skia cannot read the one there is, as its own codecs pass one over.</summary>
    private static SKColorSpace? ColourSpaceOf(byte[]? profile) =>
        profile is not null && SKColorSpaceIccProfile.Create(profile) is { } icc ? SKColorSpace.CreateIcc(icc) : null;

    /// <summary>The picture as Skia draws it: its rows read into a bitmap of their own kind, then into one with the alpha multiplied in.</summary>
    private static SKBitmap Premultiplied(TiffPicture picture, SKColorSpace? colorSpace)
    {
        var (stored, drawn) = picture.IsDeep ? (SKColorType.Rgba16161616, SKColorType.RgbaF16) : (SKColorType.Bgra8888, SKColorType.Bgra8888);
        using var straight = new SKBitmap(new SKImageInfo(picture.Width, picture.Height, stored, SKAlphaType.Unpremul, colorSpace));
        var into = straight.GetPixelSpan();
        for (int y = 0; y < picture.Height; y++)
            picture.Pixels.AsSpan(y * picture.RowBytes, picture.RowBytes).CopyTo(into[(y * straight.RowBytes)..]);

        var bitmap = new SKBitmap(new SKImageInfo(picture.Width, picture.Height, drawn, SKAlphaType.Premul, colorSpace));
        straight.PeekPixels().ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes);
        return bitmap;
    }
}
