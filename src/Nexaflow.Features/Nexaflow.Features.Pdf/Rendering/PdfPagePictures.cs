using System.IO;
using Nexaflow.Features.Pdf.Editing;
using Nexaflow.Features.Pdf.Reading;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Pdf;

namespace Nexaflow.Features.Pdf.Rendering;

/// <summary>
/// A document's pages as page reading reads them: drawn from <paramref name="pages"/> as the reader draws them — their colours through
/// their profiles, their scans however they are encoded, masked and turned as the page is shown — at <see cref="ReadingResolution"/>, or
/// a scanned page (one of <paramref name="scans"/>) at its own resolution where that is finer, the longest side held to
/// <see cref="ReadingSide"/>, each written to a PNG of its own in the temp folder for the reader to delete.
/// </summary>
/// <param name="session">The document the pages are of, whose paper they are pictured on.</param>
/// <param name="pages">The version of the document read: later edits move none of its pages.</param>
/// <param name="document">The document the pages are read from, for a scan's own resolution.</param>
internal sealed class PdfPagePictures(PdfDocumentSession session, PdfPageFacts pages, IPdfDocumentAccess document, IReadOnlyList<int> scans)
{
    /// <summary>How many pixels a page is drawn at for page reading, per point: 200 dots an inch.</summary>
    private const double ReadingResolution = 200.0 / 72;

    /// <summary>The longest side, in pixels, a page is drawn at for page reading, however large the page.</summary>
    private const int ReadingSide = 2400;

    /// <summary>Page <paramref name="number"/>, 1-based, as a picture file; null where the page cannot be drawn.</summary>
    [LocalDiskOnly("page pictures written to the temp folder for the page reader")]
    public async Task<string?> PictureAsync(int number, CancellationToken ct)
    {
        if (number < 1 || number > pages.Count) return null;

        var points = pages.Size(number - 1);
        if (points.Width <= 0 || points.Height <= 0) return null;

        var perPoint = ReadingResolution;
        if (scans.Contains(number) && await document.ReadAsync(scope => PdfScans.ScanResolution(scope.Document, number), ct) is { } scanned)
            perPoint = Math.Max(perPoint, scanned);
        perPoint = Math.Min(perPoint, ReadingSide / Math.Max(points.Width, points.Height));

        var png = await PdfPagePainter.PngAsync(session, pages, number - 1, Math.Max(1, (int)Math.Round(points.Width * perPoint)), ct);
        if (png is not { Length: > 0 }) return null;

        string picture = Path.Combine(Path.GetTempPath(), $"nexaflow-page-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(picture, png, ct);
        return picture;
    }
}
