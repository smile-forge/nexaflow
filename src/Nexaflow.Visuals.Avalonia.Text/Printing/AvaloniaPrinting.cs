using Avalonia.Controls;
using Nexaflow.Localization;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Visuals.Avalonia.Text.Printing;

/// <summary>
/// Printing through Avalonia and Windows' spooler, with none of the system's dialogs: the app's own panel asks which printer, on which paper,
/// which way up — turned the way what is printed asks, where it asks — and how many copies (<see cref="PrintPanel"/>); what is printed is laid
/// out with the Avalonia medium for the area of the sheet that printer prints on, painted a sheet at a time into an XPS document as vectors
/// (<see cref="XpsSheets"/>), and handed to the spooler with the ticket the choices came to (<see cref="XpsSpooling"/>). The page is the whole
/// sheet and what is printed stands in its printable area, so nothing laid is clipped by a margin the printer cannot reach.
/// </summary>
/// <param name="window">The window the panel is asked over.</param>
public sealed class AvaloniaPrinting(TopLevel window) : IPrinting
{
    public async Task<PrintOutcome> PrintAsync(IPrintable work, CancellationToken ct)
    {
        var printers = await Task.Run(InstalledPrinters.All, ct);
        if (printers.Count == 0) return PrintOutcome.Failed(Str.Get("Text.Print.NoPrinter"));

        if (await PrintPanel.AskAsync(window, work.Title, printers, work.Landscape, ct) is not { } choice) return PrintOutcome.Cancelled;

        try
        {
            var ticketed = choice.Ticket;
            var sheet = new PrintSheet(ticketed.Page.Printable.Size, ticketed.Dpi);

            using var sheets = await work.LayAsync(sheet, AvaloniaMedium.OnThisThread, ct);
            if (sheets is null || sheets.Count == 0) return PrintOutcome.NothingToPrint;

            // Written straight into the spooler as it is painted, so a long document's pages, fonts and pictures are never all held here.
            using var job = XpsSpooling.Start(choice.Printer, work.Title, ticketed.Ticket);
            await XpsSheets.WriteAsync(sheets, ticketed.Page, ticketed.Dpi, job.Document, ct);
            await job.FinishAsync(ct);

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
