using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nexaflow.IO.Documents.Pdf;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Editing;

namespace Nexaflow.Features.Pdf.Editing;

/// <summary>
/// Picture files held beside a document as images of it (<see cref="PdfHeldImages"/>): one made a page of its own, or put in the place
/// of one of the document's images. A JPEG of grey or colour samples is held as it is; any other picture is decoded and held as its
/// samples, its transparency kept, and a picture in colours a PDF image does not carry here — CMYK — is held as their RGB.
/// </summary>
internal static class PdfHeldPictures
{
    /// <summary>
    /// The picture <paramref name="bytes"/> made a page <paramref name="page"/> points large, scaled to fit it and centred, standing as
    /// its EXIF orientation says; <paramref name="description"/> is what it shows, for a tagged document's figure.
    /// </summary>
    /// <exception cref="NotSupportedException">The file is not a picture this machine can decode.</exception>
    public static PdfPicturePage Page(PdfHeldStreams held, byte[] bytes, LayoutSize page, string description)
    {
        var frame = Decoded(bytes) ?? throw new NotSupportedException("The file is not a picture this machine can decode.");
        var orientation = Orientation(frame);

        // A JPEG held as it is is turned as it is drawn; any other is turned before it is held, and drawn as it stands.
        return IsPlainJpeg(frame)
            ? new PdfPicturePage(Jpeg(held, bytes, frame), page, orientation, description)
            : new PdfPicturePage(Samples(held, Upright(frame, orientation)), page, 1, description);
    }

    /// <summary>The picture <paramref name="bytes"/>, a JPEG or PNG file, as an image to put in the place of one of the document's.</summary>
    /// <exception cref="InvalidDataException">The bytes are no JPEG or PNG file this machine can decode.</exception>
    public static PdfHeldImage Replacement(PdfHeldStreams held, byte[] bytes)
    {
        if (!IsJpeg(bytes) && !IsPng(bytes))
            throw new InvalidDataException("Only a JPEG or PNG picture can be put in the place of a document's image.");

        var frame = Decoded(bytes) ?? throw new InvalidDataException("The picture cannot be decoded.");
        return IsPlainJpeg(frame) ? Jpeg(held, bytes, frame) : Samples(held, frame);
    }

    /// <summary>The first frame of the picture <paramref name="bytes"/> hold, decoded; null where this machine cannot decode it.</summary>
    private static BitmapFrame? Decoded(byte[] bytes)
    {
        try
        {
            return BitmapDecoder.Create(new MemoryStream(bytes, writable: false), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="frame"/> is a JPEG a PDF draws as it is: of grey, or of RGB, samples.</summary>
    private static bool IsPlainJpeg(BitmapFrame frame) =>
        frame.Decoder is JpegBitmapDecoder && (frame.Format == PixelFormats.Gray8 || frame.Format == PixelFormats.Bgr24);

    private static PdfHeldImage Jpeg(PdfHeldStreams held, byte[] bytes, BitmapFrame frame) =>
        PdfHeldImages.Jpeg(held, bytes, frame.PixelWidth, frame.PixelHeight, frame.Format == PixelFormats.Gray8 ? 1 : 3);

    /// <summary><paramref name="picture"/>'s samples held: grey or RGB as it is, and how opaque each pixel is, where any is less than wholly.</summary>
    private static PdfHeldImage Samples(PdfHeldStreams held, BitmapSource picture)
    {
        var grey = IsGrey(picture.Format);
        var pixels = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        var (width, height) = (pixels.PixelWidth, pixels.PixelHeight);
        var bgra = new byte[width * height * 4];
        pixels.CopyPixels(bgra, width * 4, 0);

        var components = grey ? 1 : 3;
        var colour = new byte[width * height * components];
        var alpha = new byte[width * height];
        for (var at = 0; at < width * height; at++)
        {
            var from = at * 4;
            if (grey)
            {
                colour[at] = bgra[from + 2];
            }
            else
            {
                colour[at * 3] = bgra[from + 2];
                colour[(at * 3) + 1] = bgra[from + 1];
                colour[(at * 3) + 2] = bgra[from];
            }

            alpha[at] = bgra[from + 3];
        }

        return PdfHeldImages.Samples(held, width, height, components, colour, alpha);
    }

    private static bool IsGrey(PixelFormat format) =>
        format == PixelFormats.Gray8 || format == PixelFormats.Gray16 || format == PixelFormats.Gray32Float
        || format == PixelFormats.Gray4 || format == PixelFormats.Gray2 || format == PixelFormats.BlackWhite;

    /// <summary>The picture's EXIF orientation, 1 to 8; 1 where it states none.</summary>
    private static int Orientation(BitmapFrame frame)
    {
        if (frame.Metadata is not BitmapMetadata metadata) return 1;
        foreach (var query in new[] { "/app1/ifd/{ushort=274}", "/ifd/{ushort=274}" })
        {
            try
            {
                if (metadata.ContainsQuery(query) && metadata.GetQuery(query) is ushort value && value is >= 1 and <= 8)
                    return value;
            }
            catch (NotSupportedException) { }
        }

        return 1;
    }

    /// <summary>The picture as it is to be seen: turned or mirrored by its <paramref name="orientation"/>.</summary>
    private static BitmapSource Upright(BitmapSource picture, int orientation)
    {
        Transform? transform = orientation switch
        {
            2 => new ScaleTransform(-1, 1),
            3 => new RotateTransform(180),
            4 => new ScaleTransform(1, -1),
            5 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(270) } },
            6 => new RotateTransform(90),
            7 => new TransformGroup { Children = { new ScaleTransform(-1, 1), new RotateTransform(90) } },
            8 => new RotateTransform(270),
            _ => null,
        };

        return transform is null ? picture : new TransformedBitmap(picture, transform);
    }

    private static bool IsJpeg(ReadOnlySpan<byte> b) => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    private static bool IsPng(ReadOnlySpan<byte> b) =>
        b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A;
}
