using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Markdown.Engine.Printing;

/// <summary>
/// The sheets of content whose reading is pages (<see cref="ContentLanguage.Paging"/>): a page to a sheet, drawn whole and as large as the
/// sheet holds it, each laid by the engine only when the printer asks for its sheet — so printing a long document holds one page at a time.
/// Each is cut from what was laid as every sheet is (<see cref="PaperPages"/>) and drawn as every sheet is (<see cref="ContentSheets"/>).
/// </summary>
internal sealed class PagedSheets(ContentEngine engine, string? language, ContentDocument document, LayoutStyle style, LayoutSize area,
                                  ILayoutMedium medium) : IPrintedSheets
{
    public int Count { get; } = engine.PageCount(language, document);

    public LayoutInk Ink => style.Text;

    /// <summary>
    /// Sheet <paramref name="index"/>, laid here, on the thread the printer lays in, as the print system asks for it: whatever the page waits
    /// for arrives without this thread.
    /// </summary>
    public ValueTask<LayoutPiece> SheetAsync(int index, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);

        var laid = engine.PageLaid(language, document, index, style, area.Width, ct);
        var sheets = new ContentSheets(laid, PaperPages.Cut(laid, ContentPrint.Room(area)), area, style, medium);

        return new(sheets.Sheet(Enumerable.Range(0, sheets.Count).First(at => sheets.Pages[at].Page is not null)));
    }

    /// <summary>Nothing is held: each page is let go of by the engine once the next is laid.</summary>
    public void Dispose()
    {
    }
}
