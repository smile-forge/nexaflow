using Nexaflow.Markdown.Pdf.Editing;

namespace Nexaflow.IO.Documents.Pdf;

/// <summary>
/// Pictures as the images a PDF's text says without their bytes (<see cref="PdfHeldImage"/>): each image's data packed as PDF unpacks
/// it and held by the document's streams (<see cref="PdfHeldStreams"/>), so a page or an edit can draw it and the file written holds it.
/// </summary>
public static class PdfHeldImages
{
    /// <summary>
    /// A JPEG <paramref name="width"/> by <paramref name="height"/> pixels of <paramref name="components"/> colours — 1 grey, 3 RGB — as the
    /// image it is: its bytes held as they are, which PDF unpacks as <c>/DCTDecode</c>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The JPEG is of other than grey or RGB.</exception>
    public static PdfHeldImage Jpeg(PdfHeldStreams held, byte[] jpeg, int width, int height, int components) =>
        new(width, height, Space(components), 8, "DCTDecode", held.Add(jpeg));

    /// <summary>
    /// Samples <paramref name="width"/> by <paramref name="height"/>, row after row from the top, each pixel <paramref name="components"/>
    /// bytes of <paramref name="colour"/> — 1 grey, 3 RGB — and one of <paramref name="alpha"/>, where it is given, saying how opaque: as
    /// the image they are, packed as <c>/FlateDecode</c>, drawn through their opacity where any pixel is less than opaque.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The samples are of other than grey or RGB.</exception>
    /// <exception cref="ArgumentException">The samples, or their opacity, are not as many as the pixels say.</exception>
    public static PdfHeldImage Samples(PdfHeldStreams held, int width, int height, int components, ReadOnlySpan<byte> colour, ReadOnlySpan<byte> alpha)
    {
        var space = Space(components);
        if (colour.Length != width * height * components) throw new ArgumentException($"{width} by {height} pixels of {components} colours are {width * height * components} bytes, not {colour.Length}.", nameof(colour));
        if (!alpha.IsEmpty && alpha.Length != width * height) throw new ArgumentException($"{width} by {height} pixels are {width * height} opacities, not {alpha.Length}.", nameof(alpha));

        var mask = alpha.IsEmpty || !alpha.ContainsAnyExcept((byte)0xFF)
            ? null
            : new PdfHeldImage(width, height, "DeviceGray", 8, "FlateDecode", held.Add(PdfFromText.Packed(alpha.ToArray())));

        return new PdfHeldImage(width, height, space, 8, "FlateDecode", held.Add(PdfFromText.Packed(colour.ToArray())), mask);
    }

    /// <summary>The device space of samples <paramref name="components"/> colours to a pixel.</summary>
    private static string Space(int components) => components switch
    {
        1 => "DeviceGray",
        3 => "DeviceRGB",
        _ => throw new ArgumentOutOfRangeException(nameof(components), components, "A picture is held as grey or RGB."),
    };
}
