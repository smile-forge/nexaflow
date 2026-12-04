using System.Globalization;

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
/// <param name="inputs">Where its pictures, links, data and whatever else its host says about it come from.</param>
/// <param name="language">The one language it is written in, where it is content in one language rather than a document.</param>
public sealed class ContentPrint(string title, ContentDocument document, LayoutStyle style, ContentInputs? inputs = null, string? language = null)
    : IPrintable
{
    /// <summary>The margin round what a sheet shows of content that flows, inside the area the printer can print on: half an inch.</summary>
    public const double Margin = 48;

    /// <summary>The engine laying it for paper, and the medium it lays in — made the first time a sheet is asked for.</summary>
    private (ILayoutMedium Medium, ContentEngine Engine)? _paper;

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

        if (ContentEngine.Language(language).Paging is not null) return new PagedSheets(engine, language, document, style, area, medium);

        var room = Room(area);
        var laid = engine.Lay(language, EditState.For(document), style, room.Width, readOnly: true);

        return new ContentSheets(laid, PaperPages.Cut(laid, room), area, style, medium);
    }

    /// <summary>What a sheet whose printable area is <paramref name="area"/> holds flowing content in: the area, less its margins.</summary>
    public static LayoutSize Room(LayoutSize area) =>
        new(Math.Max(1, area.Width - (2 * Margin)), Math.Max(1, area.Height - (2 * Margin)));

    /// <summary>The engine laying the content for paper in <paramref name="medium"/>: the one made for it before, where it was.</summary>
    private ContentEngine Paper(ILayoutMedium medium)
    {
        if (_paper is { } paper && ReferenceEquals(paper.Medium, medium)) return paper.Engine;

        var engine = new ContentEngine(medium, style, inputs ?? ContentInputs.None) { Slides = false };
        _paper = (medium, engine);

        return engine;
    }
}
