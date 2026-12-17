using System.Runtime.InteropServices;
using Nexaflow.Media.Jpeg;
using Nexaflow.Media.Pictures;
using Nexaflow.Media.Tiff;
using SkiaSharp;

namespace Nexaflow.Features.Pdf.Editing;

/// <summary>A picture file read: what it says of itself, and its pixels, decoded when asked for.</summary>
internal sealed record PictureFile(PictureFacts Facts, Func<BgraPicture> Pixels);

/// <summary>
/// The picture files a document is given as images (<see cref="Nexaflow.Media.DecodablePictures"/>) read with no codec of the system's, so
/// they read alike everywhere: a JPEG's facts from its own markers and EXIF (<see cref="JpegDecoder.Identify"/>,
/// <see cref="ExifOrientation"/>); a TIFF whole by Media's own decoder (<see cref="TiffDecoder"/>); and the pixels of a JPEG, and everything
/// of a PNG, GIF, BMP, icon or WebP, by Skia's codecs, which the app carries. Only a JPEG and a TIFF say which way up they stand.
/// </summary>
internal static class PictureFileReading
{
    /// <summary>The picture <paramref name="bytes"/> hold; null where they hold none this reads.</summary>
    public static PictureFile? Read(byte[] bytes)
    {
        if (TiffDecoder.IsTiff(bytes)) return Tiff(bytes);
        if (bytes is [0xFF, 0xD8, 0xFF, ..] && JpegFacts(bytes) is { } jpeg) return new PictureFile(jpeg, () => Decoded(bytes));

        using var codec = Codec(bytes);
        if (codec is null) return null;
        var colours = codec.Info.ColorType == SKColorType.Gray8 ? PictureColours.Grey : PictureColours.Other;
        return new PictureFile(new PictureFacts(codec.Info.Width, codec.Info.Height, IsJpeg: false, colours, Orientation: 1), () => Decoded(bytes));
    }

    private static PictureFile? Tiff(byte[] bytes)
    {
        TiffPicture picture;
        try
        {
            picture = TiffDecoder.Decode(bytes);
        }
        catch (InvalidDataException)
        {
            return null;
        }

        var facts = new PictureFacts(picture.Width, picture.Height, IsJpeg: false,
                                     picture.IsGrey ? PictureColours.Grey : PictureColours.Other, picture.Orientation);
        return new PictureFile(facts, () => new BgraPicture(picture.Width, picture.Height, picture.IsDeep ? Narrowed(picture) : picture.Pixels));
    }

    /// <summary>A JPEG's size, samples and orientation, as its markers say; null where they cannot be read.</summary>
    private static PictureFacts? JpegFacts(byte[] bytes)
    {
        JpegHeader header;
        try
        {
            header = JpegDecoder.Identify(bytes);
        }
        catch (JpegException)
        {
            return null;
        }

        var colours = header.Precision != 8 ? PictureColours.Other
            : header.Components == 1 ? PictureColours.Grey
            : header.Components == 3 && header.SourceColourSpace is JpegColourSpace.YCbCr or JpegColourSpace.Rgb ? PictureColours.Rgb
            : PictureColours.Other;
        return new PictureFacts(header.Width, header.Height, IsJpeg: true, colours, ExifOrientation.OfJpeg(bytes));
    }

    /// <summary>A picture's pixels as Skia decodes them, eight-bit BGRA, the alpha not multiplied in, as the file stores them.</summary>
    /// <exception cref="InvalidDataException">Skia reads no picture from them.</exception>
    private static BgraPicture Decoded(byte[] bytes)
    {
        using var codec = Codec(bytes) ?? throw new InvalidDataException("The picture cannot be decoded.");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var bgra = new byte[info.BytesSize];
        var pinned = GCHandle.Alloc(bgra, GCHandleType.Pinned);
        try
        {
            if (codec.GetPixels(info, pinned.AddrOfPinnedObject()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
                throw new InvalidDataException("The picture cannot be decoded.");
        }
        finally
        {
            pinned.Free();
        }
        return new BgraPicture(info.Width, info.Height, bgra);
    }

    private static SKCodec? Codec(byte[] bytes)
    {
        using var data = SKData.CreateCopy(bytes);
        return SKCodec.Create(data);
    }

    /// <summary>A deep TIFF's sixteen-bit RGBA as eight-bit BGRA, each level rounded.</summary>
    private static byte[] Narrowed(TiffPicture picture)
    {
        var rgba = MemoryMarshal.Cast<byte, ushort>(picture.Pixels);
        var bgra = new byte[picture.Width * picture.Height * 4];
        for (var p = 0; p < picture.Width * picture.Height; p++)
        {
            bgra[p * 4] = Narrow(rgba[(p * 4) + 2]);
            bgra[(p * 4) + 1] = Narrow(rgba[(p * 4) + 1]);
            bgra[(p * 4) + 2] = Narrow(rgba[p * 4]);
            bgra[(p * 4) + 3] = Narrow(rgba[(p * 4) + 3]);
        }
        return bgra;
    }

    private static byte Narrow(ushort level) => (byte)(((level * 255) + 32767) / 65535);
}
