using Avalonia.Controls;
using Nexaflow.Localization;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Printing;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Printing;

/// <summary>
/// Printing asks the system nothing but its spooler, so what it answers where the system cannot print is the print's own outcome: no
/// spooler at all, or a spooler with no printer, each fails the print with a sentence saying which, before any panel is asked.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("vtext-printing")]
public class AvaloniaPrintingTests
{
    [TestMethod]
    public void WhereTheSystemHasNoSpooler_APrintFailsSayingSo()
    {
        var outcome = AvaloniaSession.Run(() => new AvaloniaPrinting(new Window(), spooler: null).PrintAsync(new Unlaid(), CancellationToken.None));

        Assert.AreEqual(PrintEnd.Failed, outcome.End);
        Assert.AreEqual(Str.Get("Text.Print.NoSpooler"), outcome.Why);
    }

    [TestMethod]
    public void WhereTheSpoolerHasNoPrinter_APrintFailsSayingSo()
    {
        var outcome = AvaloniaSession.Run(() => new AvaloniaPrinting(new Window(), new NoPrinters()).PrintAsync(new Unlaid(), CancellationToken.None));

        Assert.AreEqual(PrintEnd.Failed, outcome.End);
        Assert.AreEqual(Str.Get("Text.Print.NoPrinter"), outcome.Why);
    }

    /// <summary>Something to print that is never laid: each print here ends before it is.</summary>
    private sealed class Unlaid : IPrintable
    {
        public string Title => "Unlaid";
        public bool? Landscape => null;

        public Task<IPrintedSheets?> LayAsync(PrintSheet sheet, ILayoutMedium medium, CancellationToken ct)
            => throw new AssertFailedException("a print that cannot reach a printer lays nothing");
    }

    /// <summary>A spooler that knows no printer, as a system with none installed answers.</summary>
    private sealed class NoPrinters : IPrintSpooler
    {
        public IReadOnlyList<string> Printers() => [];

        public IPrinterTickets Open(string printer) => throw new AssertFailedException("no printer is offered, so none is opened");

        public IPrintJob Start(string printer, string title, PrintTicketed ticket) => throw new AssertFailedException("no printer is offered, so no job starts");
    }
}
