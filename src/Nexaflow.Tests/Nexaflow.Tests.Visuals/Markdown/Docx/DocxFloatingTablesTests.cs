using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A table floating among the text (<c>w:tblpPr</c>) stands where it says, as Word sets it: against the page, its margins or where the text has come to,
/// the text after it kept off it — set in line where there is no paragraph after it to be anchored to, stacked under the one before where its paragraph
/// starts below it, moved down past another where it may not overlap it, and run on onto the next page where it reaches past its page's foot, the text
/// after it going with it. A drawing laid out in one of its cells is placed against the cell.
/// </summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxFloatingTablesTests
{
    private const string Spaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" "
        + "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" "
        + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
        + "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"";

    /// <summary>An inch, in twentieths of a point.</summary>
    private const int Inch = 1440;

    /// <summary>An inch, in the EMUs a drawing is measured in.</summary>
    private const long InchEmu = 914400;

    /// <summary>An inch, in device-independent pixels.</summary>
    private const double InchDip = 96;

    /// <summary>Words enough to run past a table two inches tall in a few lines.</summary>
    private static readonly string Long = string.Join(' ', Enumerable.Range(1, 260).Select(word => $"w{word}"));

    /// <summary>
    /// A table of one column <paramref name="width"/> twentieths of a point wide floating as <paramref name="placing"/> says, a row a cell, each holding
    /// the content given — with <paramref name="more"/> among its properties.
    /// </summary>
    private static string Floating(string placing, int width, string more, params string[] cells) =>
        $"<w:tbl><w:tblPr><w:tblpPr {placing}/>{more}<w:tblW w:w=\"{width}\" w:type=\"dxa\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"{width}\"/></w:tblGrid>"
        + string.Concat(cells.Select(cell => $"<w:tr><w:tc><w:tcPr><w:tcW w:w=\"{width}\" w:type=\"dxa\"/></w:tcPr><w:p>{cell}</w:p></w:tc></w:tr>"))
        + "</w:tbl>";

    private static string Words(string words) => $"<w:r><w:t xml:space=\"preserve\">{words}</w:t></w:r>";

    private static string Paragraph(string words) => $"<w:p>{Words(words)}</w:p>";

    private static string Body(string body) =>
        DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true) + $"<w:document {Spaces}><w:body>{body}</w:body></w:document>";

    /// <summary>The document laid: each page, each table cell, each drawing placed on a page, and every stretch of words — each where it stands.</summary>
    private static (List<LayoutRect> Pages, List<LayoutRect> Cells, List<LayoutRect> Drawings, List<(string Words, LayoutRect Box)> Words) Laid(string package)
    {
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 900, true);
        var pieces = laid.Tree.Root.SelfAndDescendants().ToList();
        var pages = pieces.Where(piece => piece.Kind == DocxPieceKinds.Page).Select(piece => piece.Bounds).OrderBy(page => page.Y).ToList();
        var cells = pieces.Where(piece => piece.Kind == DocxPieceKinds.Cell).Select(piece => piece.Bounds).ToList();
        var drawings = pieces.Where(piece => piece.Kind == DocxPieceKinds.Drawing && piece.Ancestors().All(up => up.Kind != DocxPieceKinds.Drawing)).Select(piece => piece.Bounds).ToList();
        var words = pieces.Where(piece => piece.Words is { } words && words.Glyphs.Text.Trim().Length > 0).Select(piece => (piece.Words!.Glyphs.Text.Trim(), piece.Bounds)).ToList();
        return (pages, cells, drawings, words);
    }

    /// <summary>Which of <paramref name="pages"/> <paramref name="box"/> stands on.</summary>
    private static int PageOf(List<LayoutRect> pages, LayoutRect box) => pages.FindIndex(page => box.Y >= page.Y - 0.5 && box.Y < page.Bottom);

    /// <summary>Whether <paramref name="box"/> stands across <paramref name="other"/>, beyond a hair either way.</summary>
    private static bool Over(LayoutRect box, LayoutRect other) =>
        box.Right > other.X + 0.5 && box.X < other.Right - 0.5 && box.Bottom > other.Y + 0.5 && box.Y < other.Bottom - 0.5;

    [TestMethod]
    public void AFloatingTable_StandsWhereItSaysOnThePage_AndTheTextAfterItGoesRoundIt() => UiThread.Run(() =>
    {
        var rows = Enumerable.Range(1, 6).Select(row => Words($"floated{row}")).ToArray();
        var table = Floating($"w:horzAnchor=\"page\" w:vertAnchor=\"page\" w:tblpX=\"{2 * Inch}\" w:tblpY=\"{2 * Inch}\"", 2 * Inch, string.Empty, rows);
        var (pages, cells, _, words) = Laid(Body(table + Paragraph(Long)));

        var cell = cells.Aggregate(LayoutRect.Union);
        Assert.AreEqual((2 * InchDip) - 7.2, cell.X - pages[0].X, 0.5, "its words two inches in from the page's edge, and the margin beside them hanging before that");
        Assert.AreEqual(2 * InchDip, cell.Y - pages[0].Y, 1, "and two down from its top");

        var round = words.Where(word => !word.Words.StartsWith("floated", StringComparison.Ordinal)).ToList();
        Assert.IsFalse(round.Any(word => Over(word.Box, cell)), "no word of the text after it stands over it");
        Assert.IsTrue(round.Any(word => word.Box.Y > cell.Y && word.Box.Bottom < cell.Bottom), "the text goes on beside it, not only under it");
    });

    [TestMethod]
    public void AFloatingTablesIndent_IsCountedFromWhereItIsOffsetTo() => UiThread.Run(() =>
    {
        double Across(string more) =>
            Laid(Body(Floating($"w:horzAnchor=\"margin\" w:vertAnchor=\"text\" w:tblpX=\"0\" w:tblpY=\"200\"", 2 * Inch, more, Words("floated")) + Paragraph("after"))).Cells.Single().X;

        Assert.AreEqual(InchDip / 2, Across($"<w:tblInd w:w=\"{Inch / 2}\" w:type=\"dxa\"/>") - Across(string.Empty), 0.5);
    });

    [TestMethod]
    public void AFloatingTable_WithNoParagraphAfterItToBeAnchoredTo_IsSetInLine() => UiThread.Run(() =>
    {
        var table = Floating($"w:horzAnchor=\"page\" w:vertAnchor=\"page\" w:tblpX=\"{2 * Inch}\" w:tblpY=\"{5 * Inch}\"", 2 * Inch, string.Empty, Words("last"));
        var (pages, cells, _, words) = Laid(Body(Paragraph("before") + table));

        var before = words.First(word => word.Words == "before").Box;
        Assert.IsTrue(cells.Single().Y - before.Bottom < 8, $"it follows the paragraph before it: {cells.Single().Y} under {before.Bottom}");
        Assert.IsTrue(cells.Single().Y - pages[0].Y < 3 * InchDip, "nowhere near five inches down");
    });

    [TestMethod]
    public void TablesFloatingOneAfterAnother_AgainstTheText_StandEachUnderTheOneBefore() => UiThread.Run(() =>
    {
        var placing = "w:horzAnchor=\"margin\" w:vertAnchor=\"text\" w:tblpY=\"0\"";
        // As wide as the column, so no line of the paragraph each is anchored to can stand beside the one before.
        var tables = string.Concat(new[] { "one", "two", "three" }.Select(name => Floating(placing, (13 * Inch) / 2, string.Empty, Words(name))));
        var (_, cells, _, words) = Laid(Body(tables + Paragraph("after")));

        // The cells come as the tables are put down, one a table.
        Assert.AreEqual(3, cells.Count);
        var ordered = cells;
        Assert.IsTrue(ordered[1].Y >= ordered[0].Bottom - 0.5, $"the second under the first: {ordered[1].Y} against {ordered[0].Bottom}");
        Assert.IsTrue(ordered[2].Y >= ordered[1].Bottom - 0.5, $"the third under the second: {ordered[2].Y} against {ordered[1].Bottom}");
        Assert.IsTrue(words.First(word => word.Words == "after").Box.Y >= ordered[2].Bottom - 0.5, "and the text after them under the last");
    });

    [DataTestMethod]
    [DataRow(false, DisplayName = "may not overlap")]
    [DataRow(true, DisplayName = "may overlap")]
    public void AFloatingTableThatMayNotOverlapAnother_IsMovedDownPastIt_OneThatMayStaysWhereItSays(bool mayOverlap) => UiThread.Run(() =>
    {
        var placing = $"w:horzAnchor=\"page\" w:vertAnchor=\"page\" w:tblpX=\"{2 * Inch}\" w:tblpY=\"{2 * Inch}\"";
        var overlap = mayOverlap ? string.Empty : "<w:tblOverlap w:val=\"never\"/>";
        var (_, cells, _, _) = Laid(Body(Floating(placing, 2 * Inch, string.Empty, Words("first")) + Floating(placing, 2 * Inch, overlap, Words("second")) + Paragraph("after")));

        // The cells come as the tables are put down: the first's, then the second's.
        Assert.AreEqual(2, cells.Count);
        var (first, second) = (cells[0], cells[1]);
        if (mayOverlap) Assert.AreEqual(first.Y, second.Y, 0.5, "the two stand one over the other, as they say they may");
        else Assert.IsTrue(second.Y >= first.Bottom - 0.5, $"the second stands under the first: {second.Y} against {first.Bottom}");
    });

    [TestMethod]
    public void AFloatingTableReachingPastItsPagesFoot_RunsOnOntoTheNext_FromTheTopOfItsBody_AndTheTextAfterItGoesWithIt() => UiThread.Run(() =>
    {
        var rows = Enumerable.Range(1, 80).Select(row => Words($"r{row}")).ToArray();
        var (pages, cells, _, words) = Laid(Body(Floating("w:horzAnchor=\"margin\" w:vertAnchor=\"text\" w:tblpY=\"0\"", 3 * Inch, string.Empty, rows) + Paragraph("after")));

        var (first, last) = (words.First(word => word.Words == "r1").Box, words.First(word => word.Words == "r80").Box);
        Assert.AreEqual(0, PageOf(pages, first), "it starts on the first page");
        Assert.IsTrue(PageOf(pages, last) > 0, "and runs on onto the next");
        Assert.AreEqual(PageOf(pages, last), PageOf(pages, words.First(word => word.Words == "after").Box), "the text after it on the page it ends on");

        var top = cells.Where(cell => PageOf(pages, cell) == 0).Min(cell => cell.Y) - pages[0].Y;
        var carried = cells.Where(cell => PageOf(pages, cell) == 1).Min(cell => cell.Y) - pages[1].Y;
        Assert.AreEqual(top, carried, 1, "what runs on stands at the top of the next page's body, as it started at the top of the first's");
    });

    /// <summary>A shape half an inch square, a quarter inch down and half an inch across from the page, laid out in its cell as <paramref name="inCell"/> says.</summary>
    private static string InCell(bool inCell) =>
        $"<w:r><w:drawing><wp:anchor distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\" behindDoc=\"0\" relativeHeight=\"1\" allowOverlap=\"0\" layoutInCell=\"{(inCell ? 1 : 0)}\" simplePos=\"0\" locked=\"0\">"
        + $"<wp:simplePos x=\"0\" y=\"0\"/><wp:positionH relativeFrom=\"page\"><wp:posOffset>{InchEmu / 2}</wp:posOffset></wp:positionH>"
        + $"<wp:positionV relativeFrom=\"page\"><wp:posOffset>{InchEmu / 4}</wp:posOffset></wp:positionV>"
        + $"<wp:extent cx=\"{InchEmu / 2}\" cy=\"{InchEmu / 2}\"/><wp:effectExtent l=\"0\" t=\"0\" r=\"0\" b=\"0\"/><wp:wrapNone/><wp:docPr id=\"1\" name=\"Shape 1\"/>"
        + "<a:graphic><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\">"
        + $"<wps:wsp><wps:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"{InchEmu / 2}\" cy=\"{InchEmu / 2}\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>"
        + "<a:solidFill><a:srgbClr val=\"4472C4\"/></a:solidFill></wps:spPr><wps:bodyPr/></wps:wsp>"
        + "</a:graphicData></a:graphic></wp:anchor></w:drawing></w:r>";

    [DataTestMethod]
    [DataRow(true, DisplayName = "laid out in its cell")]
    [DataRow(false, DisplayName = "laid out against the page")]
    public void ADrawingInATablesCell_PlacedAgainstThePage_IsPlacedAgainstTheCell_WhereItIsLaidOutInIt(bool inCell) => UiThread.Run(() =>
    {
        var table = Floating($"w:horzAnchor=\"page\" w:vertAnchor=\"page\" w:tblpX=\"{2 * Inch}\" w:tblpY=\"{3 * Inch}\"", 3 * Inch, string.Empty, InCell(inCell) + Words("cell"));
        var (pages, cells, drawings, _) = Laid(Body(table + Paragraph("after")));

        var (cell, drawing) = (cells.Single(), drawings.Single());
        var (fromX, fromY) = inCell ? (cell.X, cell.Y) : (pages[0].X, pages[0].Y);
        Assert.AreEqual(InchDip / 2, drawing.X - fromX, 1, "half an inch across from what it is placed against: the cell's edge, or the page's");
        Assert.AreEqual(InchDip / 4, drawing.Y - fromY, 1, "a quarter inch down from it");
    });
}
