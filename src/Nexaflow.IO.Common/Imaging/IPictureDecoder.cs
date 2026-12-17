
namespace Nexaflow.IO.Common.Imaging;

/// <summary>Pictures decoded to pixels by the OS's own codecs, whatever format it reads.</summary>
public interface IPictureDecoder
{
    /// <summary>The picture in <paramref name="encoded"/> as 8-bit RGB. Throws <see cref="InvalidDataException"/> when it cannot be read.</summary>
    RgbPicture DecodeRgb(byte[] encoded);

    /// <summary>The picture's alpha alone, one byte a pixel. Throws <see cref="InvalidDataException"/> when it cannot be read.</summary>
    AlphaPicture DecodeAlpha(byte[] encoded);

    /// <summary>
    /// The picture in <paramref name="encoded"/> — its first frame — as premultiplied BGRA, its colour profile not applied: drawn as its pixels
    /// say. Throws <see cref="InvalidDataException"/> when it cannot be read.
    /// </summary>
    PremultipliedBgraPicture DecodePremultipliedBgra(byte[] encoded);
}
