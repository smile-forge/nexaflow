using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Odt;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// An OpenDocument's tables laid as LibreOffice's Writer lays them: a cell holding nothing a line tall, a row written to repeat laid once, a
/// covered cell taking no column of its own, a row as tall as it says cutting off what its cells hold past it, a word wider than its cell
/// going on a letter at a time, and a row taller than what is left of its page going on in parts.
/// </summary>
[TestClass]
[CoversNode("odt-drawing")]
public class OdtTablesTests
{
    private const string Head =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" "
        + "xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" "
        + "xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\" "
        + "xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" office:version=\"1.3\">";

    /// <summary>A document of the sample's styles and a content part of <paramref name="automatic"/> styles and <paramref name="body"/>.</summary>
    private static string Document(string automatic, string body, string? styles = null) =>
        (styles ?? OdtTexts.Styles) + "\n" + Head + "<office:automatic-styles>" + automatic + "</office:automatic-styles><office:body><office:text>"
        + body + "</office:text></office:body></office:document-content>";

    private static List<LayoutPiece> Pieces(string source) =>
        [.. Laying.Lay(OdtParser.Language, source, 900, AvaloniaStyles.Light).Root.SelfAndDescendants()];

    private static List<LayoutPiece> Rows(string source) => [.. Pieces(source).Where(piece => piece.Kind == OdtPieceKinds.Row)];

    /// <summary>Each piece's words as drawn, in the order laid.</summary>
    private static List<string> Words(IEnumerable<LayoutPiece> pieces) =>
        [.. pieces.SelectMany(piece => piece.Marks.ToArray()).OfType<TextMark>().Select(mark => mark.Glyphs.Text.Trim()).Where(text => text.Length > 0)];

    [TestMethod]
    public void ACellHoldingNothing_IsALineTall_AsTheUsualParagraph()
    {
        var rows = Rows(Document(string.Empty,
            "<table:table><table:table-column table:number-columns-repeated=\"2\"/>"
            + "<table:table-row><table:table-cell><text:p>Words</text:p></table:table-cell><table:table-cell><text:p>More</text:p></table:table-cell></table:table-row>"
            + "<table:table-row><table:table-cell/><table:table-cell/></table:table-row></table:table>"));

        Assert.AreEqual(2, rows.Count);
        Assert.AreEqual(rows[0].Bounds.Height, rows[1].Bounds.Height, 0.5, "a row of empty cells as tall as one of a line each");
    }

    [TestMethod]
    public void ARowWrittenToRepeat_IsLaidOnce()
    {
        var rows = Rows(Document(string.Empty,
            "<table:table><table:table-column/>"
            + "<table:table-row table:number-rows-repeated=\"3\"><table:table-cell><text:p>Once</text:p></table:table-cell></table:table-row>"
            + "<table:table-row><table:table-cell><text:p>After</text:p></table:table-cell></table:table-row></table:table>"));

        CollectionAssert.AreEqual(new[] { "Once", "After" }, Words(rows.SelectMany(row => row.SelfAndDescendants())), "as LibreOffice's Writer reads it");
    }

    [TestMethod]
    public void ACoveredCell_TakesNoColumnOfItsOwn()
    {
        var pieces = Pieces(Document(string.Empty,
            "<table:table><table:table-column table:number-columns-repeated=\"3\"/>"
            + "<table:table-row><table:table-cell table:number-rows-spanned=\"2\"><text:p>Tall</text:p></table:table-cell>"
            + "<table:table-cell><text:p>B1</text:p></table:table-cell><table:table-cell><text:p>C1</text:p></table:table-cell></table:table-row>"
            + "<table:table-row><table:covered-table-cell/><table:table-cell><text:p>B2</text:p></table:table-cell><table:table-cell><text:p>C2</text:p></table:table-cell></table:table-row>"
            + "</table:table>"));

        var cells = pieces.Where(piece => piece.Kind == OdtPieceKinds.Cell).ToList();
        LayoutPiece Holding(string word) => cells.Single(cell => Words(cell.SelfAndDescendants()).Contains(word));

        Assert.AreEqual(Holding("B1").Bounds.Left, Holding("B2").Bounds.Left, 0.5, "the second row's first cell under the first row's second");
        Assert.AreEqual(Holding("C1").Bounds.Left, Holding("C2").Bounds.Left, 0.5, "and its last under the last, none pushed out of the table");
    }

    [TestMethod]
    public void ARowAsTallAsItSays_CutsOffWhatItsCellsHoldPastIt()
    {
        var rows = Rows(Document(
            "<style:style style:name=\"R1\" style:family=\"table-row\"><style:table-row-properties style:row-height=\"0.5cm\"/></style:style>",
            "<table:table><table:table-column/><table:table-row table:style-name=\"R1\"><table:table-cell>"
            + "<text:p>One</text:p><text:p>Two</text:p><text:p>Three</text:p></table:table-cell></table:table-row></table:table>"));

        Assert.AreEqual(0.5 / 2.54 * 96, rows[0].Bounds.Height, 0.5, "as tall as it says");
        Assert.IsTrue(rows[0].SelfAndDescendants().Any(piece => piece.Painting?.Clip is not null), "what its cell holds past it cut off");
    }

    [TestMethod]
    public void AWordWiderThanItsCell_GoesOnALetterAtATime()
    {
        var pieces = Pieces(Document(
            "<style:style style:name=\"A\" style:family=\"table-column\"><style:table-column-properties style:column-width=\"0.3cm\"/></style:style>"
            + "<style:style style:name=\"T\" style:family=\"table\"><style:table-properties style:width=\"0.3cm\" table:align=\"left\"/></style:style>",
            "<table:table table:style-name=\"T\"><table:table-column table:style-name=\"A\"/>"
            + "<table:table-row><table:table-cell><text:p>AB</text:p></table:table-cell></table:table-row></table:table>"));

        var lines = pieces.Single(piece => piece.Kind == OdtPieceKinds.Cell).SelfAndDescendants().Where(piece => piece.Kind == OdtPieceKinds.Line).ToList();
        Assert.AreEqual(2, lines.Count, "a letter to a line where no more fit, however narrow: " + string.Join(" | ", lines.Select(line => string.Concat(Words(line.SelfAndDescendants())))));
    }

    [TestMethod]
    public void ARowTallerThanWhatIsLeftOfItsPage_GoesOnInParts_FromWhereItStands()
    {
        var styles = OdtTexts.Styles.Replace("fo:page-width=\"21.001cm\" fo:page-height=\"29.7cm\"", "fo:page-width=\"10.5cm\" fo:page-height=\"14.8cm\"", StringComparison.Ordinal);
        var tall = string.Concat(Enumerable.Range(0, 30).Select(at => $"<text:p>Line {at}</text:p>"));
        var pieces = Pieces(Document(string.Empty,
            $"<text:p>Before.</text:p><table:table><table:table-column/><table:table-row><table:table-cell>{tall}</table:table-cell></table:table-row></table:table>",
            styles));

        var pages = pieces.Where(piece => piece.Kind == OdtPieceKinds.Page).ToList();
        var said = pages.ConvertAll(page => string.Join(' ', Words(page.SelfAndDescendants())));

        Assert.IsTrue(pages.Count >= 2, "the row runs onto another page");
        StringAssert.Contains(said[0], "Line 0", "it starts on the page it comes to, under what came before it: " + said[0]);
        Assert.IsTrue(pages.Skip(1).Any(page => page.SelfAndDescendants().Any(piece => piece.Kind == OdtPieceKinds.Row)), "and goes on in a row on the next");
        Assert.AreEqual(30, said.Sum(page => System.Text.RegularExpressions.Regex.Matches(page, @"Line \d+").Count), "every line once, none lost at the parting");
    }
}
