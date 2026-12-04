using System.Globalization;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// A picture as a PDF draws one (8.9.5): an image <paramref name="Width"/> by <paramref name="Height"/> samples, each colour of
/// <paramref name="ColorSpace"/> — a device space by its name, <c>DeviceRGB</c> — in <paramref name="BitsPerComponent"/> bits, packed as
/// <paramref name="Filter"/> says; its data held as <paramref name="Held"/> by whatever holds the document's streams, so the text says
/// the image without its bytes; and, where it is not opaque throughout, <paramref name="SoftMask"/>, the image of how opaque it is.
/// </summary>
public sealed record PdfHeldImage(int Width, int Height, string ColorSpace, int BitsPerComponent, string Filter, int Held, PdfHeldImage? SoftMask = null)
{
    /// <summary>The image's dictionary as the text says it, its mask added to what the pages share by <paramref name="edit"/>.</summary>
    internal string Written(PdfTextEdit edit)
    {
        var entries = new List<(string Key, string Value)>
        {
            ("Type", "/XObject"),
            ("Subtype", "/Image"),
            ("Width", Width.ToString(CultureInfo.InvariantCulture)),
            ("Height", Height.ToString(CultureInfo.InvariantCulture)),
            ("ColorSpace", PdfWritten.Name(ColorSpace)),
            ("BitsPerComponent", BitsPerComponent.ToString(CultureInfo.InvariantCulture)),
            ("Filter", PdfWritten.Name(Filter)),
            (PdfTextEdit.Held, Held.ToString(CultureInfo.InvariantCulture)),
        };

        if (SoftMask is { } mask) entries.Add(("SMask", PdfWritten.Reference(edit.Add(mask.Written(edit)))));
        return PdfWritten.Dictionary(entries);
    }
}
