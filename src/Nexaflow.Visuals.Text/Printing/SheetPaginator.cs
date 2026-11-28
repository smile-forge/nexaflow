using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Visuals.Text.Printing;

/// <summary>
/// Printed sheets as the WPF print system takes them: each painted by <see cref="WpfPainter"/>, the painter the screen is painted by, when
/// it is asked for and not before — so printing a long document holds one sheet at a time.
/// </summary>
/// <param name="sheets">The sheets, laid out for <paramref name="area"/>.</param>
/// <param name="area">The area of a sheet the printer can print on, in device-independent pixels.</param>
/// <param name="ct">What abandons the print.</param>
public sealed class SheetPaginator(IPrintedSheets sheets, LayoutSize area, CancellationToken ct) : DocumentPaginator
{
    public override bool IsPageCountValid => true;

    public override int PageCount => sheets.Count;

    /// <summary>The area the sheets were laid out for; the print system may name another, but the sheets stay as they were laid.</summary>
    public override Size PageSize { get; set; } = new(area.Width, area.Height);

    public override IDocumentPaginatorSource? Source => null;

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber < 0 || pageNumber >= sheets.Count) return DocumentPage.Missing;

        // The print system asks synchronously. A sheet that is not laid yet is laid without needing this thread back, so waiting here
        // never holds up what it waits for.
        var asked = sheets.SheetAsync(pageNumber, ct);
        var sheet = asked.IsCompletedSuccessfully ? asked.Result : asked.AsTask().GetAwaiter().GetResult();

        var page = new Rect(0, 0, area.Width, area.Height);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) WpfPainter.Paint(dc, sheet, sheets.Ink.Brush(), page);

        return new DocumentPage(visual, page.Size, page, page);
    }
}
