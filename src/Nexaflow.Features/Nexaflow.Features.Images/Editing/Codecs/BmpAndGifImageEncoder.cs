using Nexaflow.Features.Images.Editing.Metadata;
using Nexaflow.Media.Bmp;
using Nexaflow.Media.Gif;
using Nexaflow.Media.Pictures.Metadata;
using SkiaSharp;
using System.IO;

namespace Nexaflow.Features.Images.Editing.Codecs;

/// <summary>
/// BMP and GIF by Media's own encoders (<see cref="BmpEncoder"/>, <see cref="GifEncoder"/>), from 8-bit sRGB pixels. Neither format has a
/// place for EXIF or XMP, so nothing but the pixels is written; GIF's palette is chosen from the picture by median cut.
/// </summary>
public sealed class BmpAndGifImageEncoder : IImageEncoder
{
    public bool Encodes(ImageContainer container) => container is ImageContainer.Bmp or ImageContainer.Gif;

    public bool CarriesMetadata(ImageContainer container) => false;

    /// <summary>BMP readers ignore its alpha, and GIF's one transparent palette entry is not chosen here.</summary>
    public bool CarriesTransparency(ImageContainer container) => false;

    public byte[] Encode(SKImage picture, ImageContainer container, EncodeOptions options, MetadataBlocks metadata)
    {
        using var srgb = new SKBitmap(new SKImageInfo(picture.Width, picture.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul, SKColorSpace.CreateSrgb()));
        if (!picture.ReadPixels(srgb.Info, srgb.GetPixels(), srgb.RowBytes, 0, 0))
            throw new InvalidOperationException("The rendered picture could not be read back.");
        var bgra = srgb.GetPixelSpan();
        return container == ImageContainer.Gif ? GifEncoder.EncodeBgra(bgra, srgb.Width, srgb.Height) : BmpEncoder.EncodeBgra(bgra, srgb.Width, srgb.Height);
    }
}
