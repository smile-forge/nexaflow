using System;
using System.Threading;
using System.Threading.Tasks;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Pdf;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Pdf;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Features.Pdf.Rendering;

/// <summary>
/// A document's pages to print: each laid alone by the engine, as the reader lays it, in the printer's own medium, and set centred on
/// its sheet as large as fits without changing its proportions.
/// </summary>
/// <param name="title">What the print job is called.</param>
/// <param name="pages">The version of the document printed: later edits move none of its pages.</param>
internal sealed class PdfPrint(string title, PdfDrawnPages pages) : IPrintable
{
    public string Title => title;

    /// <summary>Each page is fitted to its sheet whichever way up it is, so the printer's own setting stands.</summary>
    public bool? Landscape => null;

    public Task<IPrintedSheets?> LayAsync(PrintSheet sheet, ILayoutMedium medium, CancellationToken ct) =>
        Task.FromResult<IPrintedSheets?>(new PdfSheets(pages, sheet.Area, medium));
}

/// <summary>
/// A document's printed sheets, a page to each, laid one at a time as the printer asks for them, so printing a long document holds one
/// page's layout at a time.
/// </summary>
internal sealed class PdfSheets(PdfDrawnPages pages, LayoutSize area, ILayoutMedium medium) : IPrintedSheets
{
    public int Count => pages.Count;

    public LayoutInk Ink { get; } = medium.Ink(LayoutColors.Black);

    public async ValueTask<LayoutPiece> SheetAsync(int index, CancellationToken ct)
    {
        // Drawn with every picture it draws without this thread, which the printer may be waiting on, then laid on it, in the medium it
        // prints in.
        await Task.Run(() => pages.DrawnAsync(index, ct), ct).ConfigureAwait(true);
        var laid = PdfLaidPage.Of(pages, index, medium, WpfStyles.Light);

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

    /// <summary>Each sheet is laid as it is asked for and held by the printer, not here.</summary>
    public void Dispose()
    {
    }
}
