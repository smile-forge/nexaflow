using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Printing;

/// <summary>
/// What printing asks of the operating system: the printers it prints on, what one of them prints on and how it is asked to, and a job
/// handed to it. The print panel and <see cref="AvaloniaPrinting"/> ask nothing of the system but this; the app supplies its system's.
/// </summary>
public interface IPrintSpooler
{
    /// <summary>Every printer the system prints on, the reader's default first, then by name. Asked each time a print is, so a printer added since is offered.</summary>
    IReadOnlyList<string> Printers();

    /// <summary><paramref name="printer"/>'s papers and the tickets that ask for them, open while the reader looks at it.</summary>
    IPrinterTickets Open(string printer);

    /// <summary>A job on <paramref name="printer"/> called <paramref name="title"/>, printing as <paramref name="ticket"/> asks, waiting for its XPS document.</summary>
    IPrintJob Start(string printer, string title, PrintTicketed ticket);
}

/// <summary>
/// One printer as its driver describes it: the papers it prints on, and — for a paper, a way up and a number of copies — the ticket that asks
/// for them, over the printer's own settings and checked by its driver, with the area of the sheet it prints on and how finely.
/// </summary>
public interface IPrinterTickets : IDisposable
{
    /// <summary>The printer described.</summary>
    string Printer { get; }

    /// <summary>The papers the printer prints on, as its driver names them, the one it is set to first.</summary>
    IReadOnlyList<PrintPaper> Papers();

    /// <summary>The ticket that prints on <paramref name="paper"/>, turned as <paramref name="landscape"/> says, <paramref name="copies"/> times.</summary>
    PrintTicketed Ticket(PrintPaper paper, bool landscape, int copies);
}

/// <summary>
/// One print job: its XPS document written into <see cref="Document"/> as it is painted, so nothing of a long document is held on its way, then
/// finished. Disposed unfinished, the job is abandoned.
/// </summary>
public interface IPrintJob : IDisposable
{
    /// <summary>Where the job's document is written; closed by <see cref="FinishAsync"/>.</summary>
    Stream Document { get; }

    /// <summary>The document closed and the job waited for until the system has it — cancelled where the print is abandoned meanwhile. Throws where the system failed it.</summary>
    Task FinishAsync(CancellationToken ct);
}

/// <summary>A paper a printer prints on: what its spooler calls it, what its driver shows it as, and how large it is in device-independent pixels.</summary>
public sealed record PrintPaper(string Id, string Shown, LayoutSize Size)
{
    public override string ToString() => Shown;
}

/// <summary>A page as the printer prints it: the whole sheet, and the area on it the printer can print on, both in device-independent pixels.</summary>
public sealed record PrintedPage(LayoutSize Sheet, LayoutRect Printable);

/// <summary>A print ticket checked by the printer's driver, as the spooler reads it, the page it prints, and how many dots an inch it prints at.</summary>
public sealed record PrintTicketed(byte[] Ticket, PrintedPage Page, double Dpi);
