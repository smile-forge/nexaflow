using System.Globalization;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Markdown.Pdf.Editing;

/// <summary>
/// A picture made a page of its own: <paramref name="Image"/> drawn as large as it fits on a page <paramref name="Page"/> points large,
/// centred, turned or mirrored the way its EXIF <paramref name="Orientation"/> (1 to 8; 1 upright) says it was taken — and, in a tagged
/// document, a figure described as <paramref name="Description"/>.
/// </summary>
public sealed record PdfPicturePage(PdfHeldImage Image, LayoutSize Page, int Orientation = 1, string? Description = null);

/// <summary>Pictures made pages of their own (<see cref="PdfPicturePage"/>), written as the pages they are.</summary>
internal static class PdfPictures
{
    /// <summary>The role a picture's content is marked with, and its element given, in a tagged document.</summary>
    public const string Role = "Figure";

    /// <summary>
    /// Writes picture page <paramref name="page"/>: its image among what the pages share, and the page drawing it into the box it fits —
    /// marked as the figure it is where the document is <paramref name="tagged"/>.
    /// </summary>
    /// <exception cref="ArgumentException">The page is not a picture's.</exception>
    public static void Write(PdfTextEdit edit, PdfNewPage page, bool tagged)
    {
        var picture = page.Picture ?? throw new ArgumentException("Only a picture made a page is written as one.", nameof(page));
        var image = edit.Add(picture.Image.Written(edit));

        var shown = picture.Orientation >= 5 ? new LayoutSize(picture.Image.Height, picture.Image.Width) : new LayoutSize(picture.Image.Width, picture.Image.Height);
        var m = Placement(picture.Orientation, Fit(shown, picture.Page));
        var drawn = "q " + string.Join(' ', new[] { m.M11, m.M12, m.M21, m.M22, m.OffsetX, m.OffsetY }.Select(PdfWritten.Number)) + " cm /Im0 Do Q";
        var stream = tagged ? PdfWritten.Name(Role) + " << /MCID 0 >> BDC " + drawn + " EMC" : drawn;

        var content = edit.Number();
        page.Entries["Type"] = "/Page";
        page.Entries["MediaBox"] = PdfImpositions.Rectangle(new LayoutRect(picture.Page));
        page.Entries["Resources"] = PdfWritten.Dictionary([("XObject", PdfWritten.Dictionary([("Im0", PdfWritten.Reference(image))]))]);
        page.Entries["Contents"] = PdfWritten.Reference(content);
        page.Objects = PdfWritten.Object(content, PdfWritten.Dictionary([("Length", stream.Length.ToString(CultureInfo.InvariantCulture))]), stream);
    }

    /// <summary>
    /// The largest box of <paramref name="picture"/>'s proportions that fits <paramref name="page"/>, centred on it — a picture smaller
    /// than the page scaled up to it too. In the page's user space: <see cref="LayoutRect.Y"/> is its lower edge.
    /// </summary>
    public static LayoutRect Fit(LayoutSize picture, LayoutSize page)
    {
        var scale = Math.Min(page.Width / picture.Width, page.Height / picture.Height);
        var (width, height) = (picture.Width * scale, picture.Height * scale);
        return new LayoutRect((page.Width - width) / 2, (page.Height - height) / 2, width, height);
    }

    /// <summary>
    /// What draws an image's unit square, stored as it was taken, into <paramref name="box"/> as it is to be seen: turned or mirrored by
    /// its EXIF <paramref name="orientation"/> (1 to 8), then scaled and placed.
    /// </summary>
    public static LayoutMatrix Placement(int orientation, LayoutRect box)
    {
        // Each orientation as where it takes the unit square: x' = a·u + c·v + e, y' = b·u + d·v + f.
        var (a, b, c, d, e, f) = orientation switch
        {
            2 => (-1.0, 0.0, 0.0, 1.0, 1.0, 0.0),
            3 => (-1.0, 0.0, 0.0, -1.0, 1.0, 1.0),
            4 => (1.0, 0.0, 0.0, -1.0, 0.0, 1.0),
            5 => (0.0, -1.0, -1.0, 0.0, 1.0, 1.0),
            6 => (0.0, -1.0, 1.0, 0.0, 0.0, 1.0),
            7 => (0.0, 1.0, 1.0, 0.0, 0.0, 0.0),
            8 => (0.0, 1.0, -1.0, 0.0, 1.0, 0.0),
            _ => (1.0, 0.0, 0.0, 1.0, 0.0, 0.0),
        };

        return PdfImposition.Rounded(new LayoutMatrix(
            box.Width * a, box.Height * b,
            box.Width * c, box.Height * d,
            (box.Width * e) + box.X, (box.Height * f) + box.Y));
    }
}
