using System.IO;
using Nexaflow.IO.Documents.Pdf;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Editing;
using Nexaflow.Media.Pictures;

namespace Nexaflow.Features.Pdf.Editing;

/// <summary>
/// Picture files held beside a document as images of it (<see cref="PdfHeldImages"/>): one made a page of its own, or put in the place
/// of one of the document's images. A JPEG of grey or colour samples is held as it is; any other picture is decoded and held as its
/// samples, its transparency kept, and a picture in colours a PDF image does not carry here — CMYK — is held as their RGB. They are read
/// alike on every system (<see cref="PictureFileReading"/>).
/// </summary>
internal static class PdfHeldPictures
{
    /// <summary>
    /// The picture <paramref name="bytes"/> made a page <paramref name="page"/> points large, scaled to fit it and centred, standing as
    /// its EXIF orientation says; <paramref name="description"/> is what it shows, for a tagged document's figure.
    /// </summary>
    /// <exception cref="NotSupportedException">The file is not a picture that can be read.</exception>
    public static PdfPicturePage Page(PdfHeldStreams held, byte[] bytes, LayoutSize page, string description)
    {
        var file = PictureFileReading.Read(bytes) ?? throw new NotSupportedException("The file is not a picture that can be read.");
        var facts = file.Facts;

        // A JPEG held as it is is turned as it is drawn; any other is turned before it is held, and drawn as it stands.
        if (IsPlainJpeg(facts)) return new PdfPicturePage(Jpeg(held, bytes, facts), page, facts.Orientation, description);

        BgraPicture pixels;
        try
        {
            pixels = file.Pixels();
        }
        catch (InvalidDataException damaged)
        {
            throw new NotSupportedException("The file is not a picture that can be read.", damaged);
        }
        return new PdfPicturePage(Samples(held, pixels.Upright(facts.Orientation), facts.Colours), page, 1, description);
    }

    /// <summary>The picture <paramref name="bytes"/>, a JPEG or PNG file, as an image to put in the place of one of the document's.</summary>
    /// <exception cref="InvalidDataException">The bytes are no JPEG or PNG file that can be read.</exception>
    public static PdfHeldImage Replacement(PdfHeldStreams held, byte[] bytes)
    {
        if (!IsJpeg(bytes) && !IsPng(bytes))
            throw new InvalidDataException("Only a JPEG or PNG picture can be put in the place of a document's image.");

        var file = PictureFileReading.Read(bytes) ?? throw new InvalidDataException("The picture cannot be decoded.");
        if (IsPlainJpeg(file.Facts)) return Jpeg(held, bytes, file.Facts);

        return Samples(held, file.Pixels(), file.Facts.Colours);
    }

    /// <summary>Whether the picture is a JPEG a PDF draws as it is: of grey, or of RGB, samples.</summary>
    private static bool IsPlainJpeg(PictureFacts facts) => facts.IsJpeg && facts.Colours is PictureColours.Grey or PictureColours.Rgb;

    private static PdfHeldImage Jpeg(PdfHeldStreams held, byte[] bytes, PictureFacts facts) =>
        PdfHeldImages.Jpeg(held, bytes, facts.Width, facts.Height, facts.Colours == PictureColours.Grey ? 1 : 3);

    /// <summary>
    /// <paramref name="picture"/>'s samples held: grey where the file's are, else RGB, and how opaque each pixel is, where any is less
    /// than wholly.
    /// </summary>
    private static PdfHeldImage Samples(PdfHeldStreams held, BgraPicture picture, PictureColours colours)
    {
        var grey = colours == PictureColours.Grey;
        var (width, height, bgra) = (picture.Width, picture.Height, picture.Bgra);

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

    private static bool IsJpeg(ReadOnlySpan<byte> b) => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;

    private static bool IsPng(ReadOnlySpan<byte> b) =>
        b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A;
}
