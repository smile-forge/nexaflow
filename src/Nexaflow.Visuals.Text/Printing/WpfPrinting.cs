using System.Printing;
using System.Windows.Controls;

using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Visuals.Text.Printing;

/// <summary>
/// Printing through WPF: the print dialog asks which printer and how — turned the way what is printed asks, where it asks — and what is
/// printed is laid out with WPF's medium for the printable area that leaves, then painted a sheet at a time as the print system asks for
/// them (<see cref="SheetPaginator"/>).
/// </summary>
public sealed class WpfPrinting : IPrinting
{
    /// <summary>What a printer is taken to lay down where it does not say.</summary>
    private const double UnsaidDpi = 600;

    public async Task<PrintOutcome> PrintAsync(IPrintable work, CancellationToken ct)
    {
        var dialog = new PrintDialog { UserPageRangeEnabled = false };
        if (work.Landscape is { } landscape)
            dialog.PrintTicket.PageOrientation = landscape ? PageOrientation.Landscape : PageOrientation.Portrait;

        if (dialog.ShowDialog() != true) return PrintOutcome.Cancelled;

        try
        {
            var sheet = new PrintSheet(new LayoutSize(dialog.PrintableAreaWidth, dialog.PrintableAreaHeight),
                                       dialog.PrintTicket.PageResolution?.X ?? UnsaidDpi);

            using var sheets = await work.LayAsync(sheet, WpfMedium.OnThisThread, ct);
            if (sheets is null) return PrintOutcome.NothingToPrint;

            dialog.PrintDocument(new SheetPaginator(sheets, sheet.Area, ct), work.Title);
            return PrintOutcome.Printed;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return PrintOutcome.Cancelled;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return PrintOutcome.Failed(ex.Message);
        }
    }
}
