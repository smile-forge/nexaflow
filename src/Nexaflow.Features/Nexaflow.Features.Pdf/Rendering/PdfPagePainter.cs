using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nexaflow.Markdown.Layout.Pdf;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Features.Pdf.Rendering;

/// <summary>
/// A page of a PDF as a picture: drawn alone by the engine with every picture it draws (<see cref="PdfDrawnPages.DrawnAsync"/>) and laid
/// as the reader shows it (<see cref="PdfLaidPage"/>), then painted —
/// off the thread it is asked on, in a medium of the thread that paints it. What the page thumbnails, the cut lines and content found
/// on a page, the assistant's look at a page and page reading are all made from.
/// </summary>
internal static class PdfPagePainter
{
    /// <summary>Page <paramref name="index"/> of <paramref name="pages"/> painted <paramref name="width"/> pixels wide; null where it draws nothing at all.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The version has no page <paramref name="index"/>.</exception>
    public static Task<BitmapSource?> PaintedAsync(PdfDrawnPages pages, int index, int width, CancellationToken ct) => Task.Run(async () =>
    {
        // Drawn with every picture it draws, then laid from that drawing.
        await pages.DrawnAsync(index, ct).ConfigureAwait(false);
        var laid = PdfLaidPage.Of(pages, index, WpfMedium.OnThisThread, WpfStyles.Light);
        if (laid.Size.Width <= 0 || laid.Size.Height <= 0) return null;

        ct.ThrowIfCancellationRequested();
        return WpfPainter.Painted(laid.Root, new Rect(0, 0, laid.Size.Width, laid.Size.Height), width / laid.Size.Width, Brushes.Black, Brushes.White);
    }, ct);

    /// <summary>Page <paramref name="index"/> painted <paramref name="width"/> pixels wide, as a PNG file's bytes; null where it draws nothing.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The version has no page <paramref name="index"/>.</exception>
    public static async Task<byte[]?> PngAsync(PdfDrawnPages pages, int index, int width, CancellationToken ct) =>
        await PaintedAsync(pages, index, width, ct).ConfigureAwait(false) is { } picture
            ? await Task.Run(() => WpfPainter.Png(picture), ct).ConfigureAwait(false)
            : null;
}
