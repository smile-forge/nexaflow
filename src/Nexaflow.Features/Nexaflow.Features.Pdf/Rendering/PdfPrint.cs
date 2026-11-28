using System;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;

namespace Nexaflow.Features.Pdf.Rendering;

/// <summary>
/// A document's pages to print: each laid as the reader lays it and set centred on its sheet, as large as fits without changing its
/// proportions. The pages are the reader's own, laid in the reader's medium, so the printer's medium sets only the sheet round them.
/// </summary>
/// <param name="title">What the print job is called.</param>
/// <param name="source">The document's pages, in the order arranged.</param>
internal sealed class PdfPrint(string title, PdfPageSource source) : IPrintable
{
    public string Title => title;

    /// <summary>Each page is fitted to its sheet whichever way up it is, so the printer's own setting stands.</summary>
    public bool? Landscape => null;

    public Task<IPrintedSheets?> LayAsync(PrintSheet sheet, ILayoutMedium medium, CancellationToken ct) =>
        Task.FromResult<IPrintedSheets?>(new PdfSheets(source, sheet.Area, medium));
}

/// <summary>
/// A document's printed sheets, a page to each, laid one at a time as the printer asks for them, so printing a long document holds one
/// page's layout at a time beyond the few the reader keeps.
/// </summary>
internal sealed class PdfSheets(PdfPageSource source, LayoutSize area, ILayoutMedium medium) : IPrintedSheets
{
    public int Count => source.PageCount;

    public LayoutInk Ink { get; } = medium.Ink(LayoutColors.Black);

    public async ValueTask<LayoutPiece> SheetAsync(int index, CancellationToken ct)
    {
        // Laid without this thread: the printer may be waiting on it for the sheet.
        var laid = await source.LayAsync(index, ct).ConfigureAwait(false);
        var scale = Math.Min(area.Width / laid.Size.Width, area.Height / laid.Size.Height);
        var at = new LayoutPoint((area.Width - (laid.Size.Width * scale)) / 2, (area.Height - (laid.Size.Height * scale)) / 2);

        var build = new LayoutBuilder(medium);
        build.Open(PrintPieces.Sheet, stops: LayoutStops.None);
        build.Open(PrintPieces.Page, at: at, stops: LayoutStops.None, paints: new LayoutPaint(Scale: scale));
        build.Mount(new LayoutMount(laid.Tree));
        build.Close();
        build.Close();

        return build.Seal().Root;
    }

    /// <summary>The pages are the reader's, which keeps them.</summary>
    public void Dispose()
    {
    }
}
