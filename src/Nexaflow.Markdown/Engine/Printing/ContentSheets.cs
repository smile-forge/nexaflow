using System.Globalization;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Markdown.Engine.Printing;

/// <summary>
/// Content's sheets. A sheet the content flows onto holds its bands of the one laid page, one under the other inside the margins, each
/// showing its own stretch of the page and no more, at the size it is drawn on paper, and the sheet's number under the middle of what it
/// shows; a sheet that is a page the content has of its own holds that page, whole and as large as it fits. The laid page is put down
/// whole on every sheet and never copied, so a sheet costs a few pieces however long the content is.
/// </summary>
public sealed class ContentSheets : IPrintedSheets
{
    private readonly Laid _laid;
    private readonly LayoutSize _area;
    private readonly LayoutStyle _style;
    private readonly ILayoutMedium _medium;

    internal ContentSheets(Laid laid, IReadOnlyList<PaperPage> pages, LayoutSize area, LayoutStyle style, ILayoutMedium medium)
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
    public LayoutSize Room => ContentPrint.Room(_area);

    public int Count => Pages.Count;

    public LayoutInk Ink => _style.Text;

    public ValueTask<LayoutPiece> SheetAsync(int index, CancellationToken ct) => new(Sheet(index));

    /// <summary>Sheet <paramref name="index"/>, counted from nought.</summary>
    public LayoutPiece Sheet(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);

        var build = new LayoutBuilder(_medium);
        build.Open(PrintPieces.Sheet, stops: LayoutStops.None);

        if (Pages[index].Page is { } page)
        {
            Paged(build, page);
            build.Close();

            return build.Seal().Root;
        }

        var room = Room;
        var down = ContentPrint.Margin;

        foreach (var band in Pages[index].Bands)
        {
            // Its own stretch of the page and no more, inside the margins: nothing is printed in them but the sheet's number.
            var showing = _medium.Rectangle(new LayoutRect(0, 0, room.Width / band.Scale, band.Height));

            build.Open(PrintPieces.Band, at: new LayoutPoint(ContentPrint.Margin, down), stops: LayoutStops.None,
                       paints: new LayoutPaint(Scale: band.Scale, Clip: showing));
            build.Mount(new LayoutMount(_laid.Tree), new LayoutPoint(0, -band.Top));
            build.Close();

            down += band.Drawn;
        }

        Numbered(build, index);
        build.Close();

        return build.Seal().Root;
    }

    /// <summary>
    /// A page the content has of its own, standing at <paramref name="page"/> on the laid page: as large as the sheet's area holds it without
    /// changing its proportions, centred on it, and nothing else — its margins and its number are the page's own.
    /// </summary>
    private void Paged(LayoutBuilder build, LayoutRect page)
    {
        var scale = Math.Min(_area.Width / page.Width, _area.Height / page.Height);
        var at = new LayoutPoint((_area.Width - (page.Width * scale)) / 2, (_area.Height - (page.Height * scale)) / 2);

        build.Open(PrintPieces.Page, at: at, stops: LayoutStops.None,
                   paints: new LayoutPaint(Scale: scale, Clip: _medium.Rectangle(new LayoutRect(0, 0, page.Width, page.Height))));
        build.Mount(new LayoutMount(_laid.Tree), new LayoutPoint(-page.X, -page.Y));
        build.Close();
    }

    /// <summary>The sheet's number, and how many there are, under the middle of what it shows.</summary>
    private void Numbered(LayoutBuilder build, int index)
    {
        var number = _medium.Shape(string.Create(CultureInfo.CurrentCulture, $"{index + 1} / {Count}"),
                                   _style.Face(_style.TextFont), _style.TextSize * 0.75, _style.TextMuted);

        build.Open(PrintPieces.Number, at: new LayoutPoint((_area.Width - number.Width) / 2, _area.Height - ((ContentPrint.Margin + number.Height) / 2)),
                   stops: LayoutStops.None);
        build.Draw(new TextMark(number, default, _style.TextMuted));
        build.Close();
    }

    /// <summary>Nothing is held but the laid page, which goes with the sheets.</summary>
    public void Dispose()
    {
    }
}
