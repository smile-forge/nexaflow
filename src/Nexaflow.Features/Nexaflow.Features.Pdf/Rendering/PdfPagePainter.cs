using Avalonia.Media.Imaging;
using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Pdf;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Features.Pdf.Rendering;

/// <summary>
/// A page of a PDF as a picture: laid for paper by the engine, through the pdf language's own builder, as large as the page so the page is the
/// whole sheet, and painted at the width asked — on the document's paper thread (<see cref="PdfDocumentSession.Paper"/>), whatever the page
/// draws arrived first. What the page thumbnails, the cut lines and content found on a page, the assistant's look at a page and page reading
/// are all made from.
/// </summary>
internal static class PdfPagePainter
{
    /// <summary>
    /// Page <paramref name="index"/> of <paramref name="pages"/> — a version of <paramref name="session"/>'s document — painted
    /// <paramref name="width"/> pixels wide; null where it has no size to paint.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The version has no page <paramref name="index"/>.</exception>
    public static Task<Bitmap?> PaintedAsync(PdfDocumentSession session, PdfPageFacts pages, int index, int width, CancellationToken ct)
    {
        var points = pages.Size(index);
        var area = new LayoutSize(points.Width * PdfPageMeasure.DipsPerPoint, points.Height * PdfPageMeasure.DipsPerPoint);
        if (!(area.Width > 0) || !(area.Height > 0)) return Task.FromResult<Bitmap?>(null);

        return session.Paper.PictureAsync(session.PrintableOf(pages.Document), index, area, width / area.Width, ct);
    }

    /// <summary>Page <paramref name="index"/> painted <paramref name="width"/> pixels wide, as a PNG file's bytes; null where it draws nothing.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The version has no page <paramref name="index"/>.</exception>
    public static async Task<byte[]?> PngAsync(PdfDocumentSession session, PdfPageFacts pages, int index, int width, CancellationToken ct) =>
        await PaintedAsync(session, pages, index, width, ct).ConfigureAwait(false) is { } picture
            ? await Task.Run(() =>
            {
                using (picture) return AvaloniaPainter.Png(picture);
            }, ct).ConfigureAwait(false)
            : null;
}
