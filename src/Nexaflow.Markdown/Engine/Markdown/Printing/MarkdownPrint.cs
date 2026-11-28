using System.Globalization;

using Nexaflow.Markdown.Editing;
using Nexaflow.Visuals.Text.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Visuals.Text.Markdown.Printing;

/// <summary>
/// A markdown document on paper. It is laid out as the app draws it, the whole of it at the width a sheet leaves inside its margins,
/// and cut into sheets where nothing is cut through (<see cref="PaperPages"/>); each sheet shows its stretches of that one laid page,
/// with its number under it, so what is printed is what is shown, a diagram as much as a word.
/// </summary>
/// <param name="title">What the print job is called.</param>
/// <param name="markdown">What is printed.</param>
/// <param name="style">The palette and faces it is printed in, made by the medium it is laid with.</param>
/// <param name="inputs">Where its pictures, links and data come from.</param>
/// <param name="language">The one language it is written in, where it is content in one language rather than a document.</param>
public sealed class MarkdownPrint(string title, string markdown, LayoutStyle style, ContentInputs? inputs = null, string? language = null)
    : IPrintable
{
    /// <summary>The margin round what a sheet shows, inside the area the printer can print on: half an inch.</summary>
    public const double Margin = 48;

    public string Title => title;

    /// <summary>A document reads either way up, so the printer's own setting stands.</summary>
    public bool? Landscape => null;

    public Task<IPrintedSheets?> LayAsync(PrintSheet sheet, ILayoutMedium medium, CancellationToken ct) =>
        Task.FromResult<IPrintedSheets?>(Lay(sheet.Area, medium));

    /// <summary>The document laid out with <paramref name="medium"/> for sheets whose printable area is <paramref name="area"/>, and cut into them.</summary>
    public MarkdownSheets Lay(LayoutSize area, ILayoutMedium medium)
    {
        var room = Room(area);
        var laid = new ContentEngine(medium, style, inputs ?? ContentInputs.None) { Slides = false }
            .Lay(language, EditState.For(markdown), style, room.Width, readOnly: true);

        return new MarkdownSheets(laid, PaperPages.Cut(laid, room), area, style, medium);
    }

    /// <summary>What a sheet whose printable area is <paramref name="area"/> holds the document in: the area, less its margins.</summary>
    public static LayoutSize Room(LayoutSize area) =>
        new(Math.Max(1, area.Width - (2 * Margin)), Math.Max(1, area.Height - (2 * Margin)));
}

/// <summary>
/// A markdown document's sheets: each holds its bands of the one laid page, one under the other inside the margins, each showing its own
/// stretch of the page and no more, at the size it is drawn on paper; and the sheet's number, under the middle of what it shows. The laid
/// page is put down whole in every band and never copied, so a sheet costs a few pieces however long the document is.
/// </summary>
public sealed class MarkdownSheets : IPrintedSheets
{
    private readonly Laid _laid;
    private readonly LayoutSize _area;
    private readonly LayoutStyle _style;
    private readonly ILayoutMedium _medium;

    internal MarkdownSheets(Laid laid, IReadOnlyList<PaperPage> pages, LayoutSize area, LayoutStyle style, ILayoutMedium medium)
    {
        _laid = laid;
        Pages = pages;
        _area = area;
        _style = style;
        _medium = medium;
    }

    /// <summary>The sheets, as stretches of the document laid out as one long page.</summary>
    public IReadOnlyList<PaperPage> Pages { get; }

    /// <summary>What a sheet holds the document in: its printable area, less its margins.</summary>
    public LayoutSize Room => MarkdownPrint.Room(_area);

    public int Count => Pages.Count;

    public LayoutInk Ink => _style.Text;

    public ValueTask<LayoutPiece> SheetAsync(int index, CancellationToken ct) => new(Sheet(index));

    /// <summary>Sheet <paramref name="index"/>, counted from nought.</summary>
    public LayoutPiece Sheet(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);

        var room = Room;
        var build = new LayoutBuilder(_medium);
        build.Open(PrintPieces.Sheet, stops: LayoutStops.None);

        var down = MarkdownPrint.Margin;

        foreach (var band in Pages[index].Bands)
        {
            // Its own stretch of the page and no more, inside the margins: nothing is printed in them but the sheet's number.
            var showing = _medium.Rectangle(new LayoutRect(0, 0, room.Width / band.Scale, band.Height));

            build.Open(PrintPieces.Band, at: new LayoutPoint(MarkdownPrint.Margin, down), stops: LayoutStops.None,
                       paints: new LayoutPaint(Scale: band.Scale, Clip: showing));
            build.Mount(new LayoutMount(_laid.Tree), new LayoutPoint(0, -band.Top));
            build.Close();

            down += band.Drawn;
        }

        Numbered(build, index);
        build.Close();

        return build.Seal().Root;
    }

    /// <summary>The sheet's number, and how many there are, under the middle of what it shows.</summary>
    private void Numbered(LayoutBuilder build, int index)
    {
        var number = _medium.Shape(string.Create(CultureInfo.CurrentCulture, $"{index + 1} / {Count}"),
                                   _style.Face(_style.TextFont), _style.TextSize * 0.75, _style.TextMuted);

        build.Open(PrintPieces.Number, at: new LayoutPoint((_area.Width - number.Width) / 2, _area.Height - ((MarkdownPrint.Margin + number.Height) / 2)),
                   stops: LayoutStops.None);
        build.Draw(new TextMark(number, default, _style.TextMuted));
        build.Close();
    }

    /// <summary>Nothing is held but the laid page, which goes with the sheets.</summary>
    public void Dispose()
    {
    }
}
