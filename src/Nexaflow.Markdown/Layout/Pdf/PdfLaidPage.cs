using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Pdf;

namespace Nexaflow.Markdown.Layout.Pdf;

/// <summary>
/// One page of a PDF laid by itself, as the document laid whole lays it (<see cref="PdfPagesBuilder"/>) but with no room round it: what a
/// page's picture, or a printed sheet, is drawn from.
/// </summary>
public static class PdfLaidPage
{
    /// <summary>
    /// Page <paramref name="index"/> of <paramref name="pages"/>, laid with its paper's corner at the origin, at its own size in
    /// device-independent pixels, for where the page is written in the text.
    /// </summary>
    public static Laid Of(PdfDrawnPages pages, int index, ILayoutMedium medium, LayoutStyle style)
    {
        var drawn = pages.Drawn(index);

        var build = new LayoutBuilder(medium);
        build.Open(PdfPieceKinds.Pages);
        PdfPageLaying.Page(build, medium, style, ContentPart.Of(drawn, pages.Start(index)), drawn.Drawing, new LayoutPoint(0, 0));
        build.Close();

        var size = drawn.Drawing.Size;
        return new Laid(build.Seal(), size.Width * PdfPageMeasure.DipsPerPoint, size.Height * PdfPageMeasure.DipsPerPoint, []);
    }
}
