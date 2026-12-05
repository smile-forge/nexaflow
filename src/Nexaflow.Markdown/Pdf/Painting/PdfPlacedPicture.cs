using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pdf.Drawing;

namespace Nexaflow.Markdown.Pdf;

/// <summary>A picture a page draws that is an object of its document (<see cref="On"/>).</summary>
/// <param name="Image">The image object it is.</param>
/// <param name="Bounds">Where the page draws it, in points on the page as shown.</param>
/// <param name="Picture">The picture, decoded as the page draws it.</param>
public readonly record struct PdfPlacedPicture(long Image, LayoutRect Bounds, PdfRaster Picture)
{
    /// <summary>
    /// The pictures <paramref name="page"/> draws that are objects of its document — not those written inline in its content, nor those only
    /// used as masks — in the order it draws them, each where it draws it, in points on the page as shown. <paramref name="page"/> is a page as
    /// the engine worked it over: the part laid as the page, or a reading holding it — none, for anything else, or a page its stages have not
    /// worked over.
    /// </summary>
    public static IReadOnlyList<PdfPlacedPicture> On(ContentPart page)
    {
        var drawn = page.Node as PdfDrawnPage ?? page.Children.Select(static part => part.Node).OfType<PdfDrawnPage>().FirstOrDefault();
        if (drawn is null) return [];

        var placed = new List<PdfPlacedPicture>();
        Gather(drawn.Drawing.Content, placed);
        return placed;

        static void Gather(PdfDrawing drawing, List<PdfPlacedPicture> into)
        {
            foreach (var each in drawing.Children)
            {
                if (each is PdfDrawing inner) Gather(inner, into);
                else if (each is PdfDrawnPicture { Named: { } image, Stencil: null } picture) into.Add(new PdfPlacedPicture(image, picture.Bounds, picture.Picture));
            }
        }
    }
}
