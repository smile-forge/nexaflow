using Nexaflow.Features.Images.Editing.Metadata;
using Nexaflow.Media.Pictures;
using SkiaSharp;
using System.IO;


namespace Nexaflow.Features.Images.Editing.Codecs;

/// <summary>
/// BMP and GIF through Windows Imaging Component (<see cref="WindowsPictures"/>), from 8-bit sRGB pixels. Neither format has a place
/// for EXIF or XMP, so nothing but the pixels is written; GIF's palette is chosen by WIC.
/// </summary>
public sealed class WicImageEncoder : IImageEncoder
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
        return WindowsPictures.Encode(new BgraPicture(srgb.Width, srgb.Height, srgb.GetPixelSpan().ToArray()),
                                      container == ImageContainer.Gif ? WindowsContainer.Gif : WindowsContainer.Bmp);
    }
}
