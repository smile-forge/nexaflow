using System.Runtime.Versioning;

using Nexaflow.Visuals.Avalonia.Text.Printing;

namespace Nexaflow.Shell.Platform.Windows.Printing;

/// <summary>Windows' spooler: its printers, each one's Print Ticket service, and jobs through the XPS Print API.</summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsPrintSpooler : IPrintSpooler
{
    public IReadOnlyList<string> Printers() => InstalledPrinters.All();

    public IPrinterTickets Open(string printer) => PrinterTickets.Open(printer);

    public IPrintJob Start(string printer, string title, PrintTicketed ticket) => XpsSpooling.Start(printer, title, ticket.Ticket);
}
