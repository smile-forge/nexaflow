namespace Nexaflow.Markdown.Layout.Printing;

/// <summary>
/// What a printer was set to print on: the area of a sheet it can print on, in device-independent pixels — every sheet is drawn from
/// that area's corner — and how many dots an inch it lays down.
/// </summary>
public sealed record PrintSheet(LayoutSize Area, double Dpi);

/// <summary>
/// Something a page offers to print: what the print job is called, which way up its sheets are best turned, and its sheets laid out for
/// the sheet a printer was set to. It never chooses how the sheets are drawn: it lays them with whatever medium the printer hands it,
/// so the same printable prints through any printer.
/// </summary>
public interface IPrintable
{
    /// <summary>What the print job is called.</summary>
    string Title { get; }

    /// <summary>Whether its sheets are best turned landscape: true or false where it says, null where the printer's own setting stands.</summary>
    bool? Landscape { get; }

    /// <summary>
    /// Its sheets for <paramref name="sheet"/>, laid out with <paramref name="medium"/>, what the printer paints with; null where there is
    /// nothing it can print yet.
    /// </summary>
    Task<IPrintedSheets?> LayAsync(PrintSheet sheet, ILayoutMedium medium, CancellationToken ct);
}

/// <summary>
/// The sheets of something printed, each a laid tree in the frame of the area a sheet is printed on, asked for one at a time as the printer
/// takes them, so a long document holds one sheet's tree at a time. Let go of once printed.
/// </summary>
public interface IPrintedSheets : IDisposable
{
    /// <summary>How many sheets there are.</summary>
    int Count { get; }

    /// <summary>What a mark with no ink of its own is drawn in.</summary>
    LayoutInk Ink { get; }

    /// <summary>Sheet <paramref name="index"/>, counted from nought.</summary>
    ValueTask<LayoutPiece> SheetAsync(int index, CancellationToken ct);
}

/// <summary>
/// The platform's printer: it asks which printer and how, lays what is printed out for the sheet that leaves, and paints each sheet
/// for the printer. The one way anything is printed.
/// </summary>
public interface IPrinting
{
    Task<PrintOutcome> PrintAsync(IPrintable work, CancellationToken ct);
}

/// <summary>How a print ended.</summary>
public enum PrintEnd
{
    /// <summary>Every sheet went to the printer.</summary>
    Printed,

    /// <summary>The reader put the printer's questions away, or the print was abandoned.</summary>
    Cancelled,

    /// <summary>What was asked for had nothing it could print yet.</summary>
    NothingToPrint,

    /// <summary>The printer would not take it; <see cref="PrintOutcome.Why"/> says why.</summary>
    Failed,
}

/// <summary>How a print ended, and why where it failed.</summary>
public sealed record PrintOutcome(PrintEnd End, string? Why = null)
{
    public static PrintOutcome Printed { get; } = new(PrintEnd.Printed);

    public static PrintOutcome Cancelled { get; } = new(PrintEnd.Cancelled);

    public static PrintOutcome NothingToPrint { get; } = new(PrintEnd.NothingToPrint);

    public static PrintOutcome Failed(string why) => new(PrintEnd.Failed, why);
}

/// <summary>What the pieces of a printed sheet are called.</summary>
public static class PrintPieces
{
    /// <summary>A whole sheet: the top of every sheet's tree.</summary>
    public const string Sheet = "PrintSheet";

    /// <summary>A stretch of a document laid as one long page, as a sheet shows it.</summary>
    public const string Band = "PrintBand";

    /// <summary>A sheet's number.</summary>
    public const string Number = "PrintNumber";

    /// <summary>A page laid on its own, set on the sheet.</summary>
    public const string Page = "PrintPage";

    /// <summary>A picture, or the part of one, a sheet shows.</summary>
    public const string Picture = "PrintPicture";
}
