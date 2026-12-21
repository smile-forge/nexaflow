using System.Globalization;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Printing;
using Nexaflow.Markdown.Layout.Prose;

namespace Nexaflow.Markdown.Engine.Printing;

/// <summary>
/// Content on paper — whatever a surface shows, in whatever language: the one way anything the engine lays out is printed. Nothing is laid
/// when it is made; it is laid when the printer says what sheet it prints on, by an engine of its own made for paper (read-only, nothing
/// slid) and kept for as long as this is, so a second sheet of another size reads and works over nothing again and only lays it again.
/// What is laid is cut into sheets where nothing is cut through (<see cref="PaperPages"/>): each page the content has of its own is a sheet
/// of its own, and what flows is shown on a sheet a stretch at a time with its number under it — so what is printed is what is shown, a
/// diagram as much as a word.
/// </summary>
/// <param name="title">What the print job is called.</param>
/// <param name="document">The version of the content printed: later writing changes nothing printed.</param>
/// <param name="style">The palette and faces it is printed in.</param>
/// <param name="language">
/// The name of the language it is written in — <see cref="ContentLanguages.MarkdownLanguage"/> for a markdown document — which its paper's
/// engine is made to read.
/// </param>
/// <param name="inputs">Where its pictures, links, data and whatever else its host says about it come from.</param>
public sealed class ContentPrint(string title, ContentDocument document, LayoutStyle style, string language, ContentInputs? inputs = null)
    : IPrintable
{
    /// <summary>The margin round what a sheet shows of content that flows, inside the area the printer can print on: half an inch.</summary>
    public const double Margin = 48;

    /// <summary>The engine laying it for paper, and the medium it lays in — made the first time a sheet is asked for.</summary>
    private (ILayoutMedium Medium, ContentEngine Engine)? _paper;

    /// <summary>
    /// How many pages of content whose reading is pages its paper keeps laid, the last asked for: one, for a printer taking its sheets in order;
    /// more where the same pages are asked for again — pictures of them at several sizes, and what they draw.
    /// </summary>
    public int PagesKept { get; init; } = 1;

    public string Title => title;

    /// <summary>Content reads either way up, so the printer's own setting stands.</summary>
    public bool? Landscape => null;

    public Task<IPrintedSheets?> LayAsync(PrintSheet sheet, ILayoutMedium medium, CancellationToken ct) =>
        Task.FromResult<IPrintedSheets?>(this.Lay(sheet.Area, medium));

    /// <summary>
    /// The content laid out with <paramref name="medium"/> for sheets whose printable area is <paramref name="area"/>: content whose reading is
    /// pages a page at a time, as the printer asks for each sheet, and content that flows laid whole and cut into them.
    /// </summary>
    public IPrintedSheets Lay(LayoutSize area, ILayoutMedium medium)
    {
        var engine = this.Paper(medium);

        if (engine.LanguageRead.Paging is not null) return new PagedSheets(engine, document, style, area, medium);

        var room = Room(area);
        var laid = engine.Lay(document, style, room.Width, readOnly: true);

        return new ContentSheets(laid, PaperPages.Cut(laid, room), area, style, medium);
    }

    /// <summary>
    /// Page <paramref name="page"/>, counted from nought, of content whose reading is pages, as the engine works it over for paper in
    /// <paramref name="medium"/> — whatever it draws arrived first — and lays nowhere: for what wants what a page draws rather than a picture of it.
    /// </summary>
    public ContentReading WorkedOver(int page, ILayoutMedium medium, CancellationToken ct) => this.Paper(medium).PageWorkedOver(document, page, ct);

    /// <summary>
    /// Page <paramref name="page"/>, counted from nought, of content whose reading is pages, laid alone for paper in <paramref name="medium"/> at
    /// <paramref name="room"/> — whatever it draws arrived first — as the engine lays the sheet it is printed on: for what reads a page's layout
    /// rather than a picture of it, where its words and links stand. The page stands in it where its builder put it (<see cref="LayoutPiece.PageOn"/>).
    /// </summary>
    public Laid LaidPage(int page, double room, ILayoutMedium medium, CancellationToken ct) =>
        this.Paper(medium).PageLaid(document, page, style, room, ct);

    /// <summary>What a sheet whose printable area is <paramref name="area"/> holds flowing content in: the area, less its margins.</summary>
    public static LayoutSize Room(LayoutSize area) =>
        new(Math.Max(1, area.Width - (2 * Margin)), Math.Max(1, area.Height - (2 * Margin)));

    /// <summary>The engine laying the content for paper in <paramref name="medium"/>: the one made for it before, where it was.</summary>
    private ContentEngine Paper(ILayoutMedium medium)
    {
        if (_paper is { } paper && ReferenceEquals(paper.Medium, medium)) return paper.Engine;

        var engine = OffScreen.ForPaper(medium, style, language, inputs, this.PagesKept);
        _paper = (medium, engine);

        return engine;
    }
}
