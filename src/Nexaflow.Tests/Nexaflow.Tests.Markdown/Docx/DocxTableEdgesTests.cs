using System.Linq;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Docx;

/// <summary>
/// Which border each edge of a table's cells is drawn with is settled between the cells either side of it, as Word settles it, and drawn by one of
/// them: the wider; of two as wide, the one a cell writes over its table's; and where one says none, the other's.
/// </summary>
[TestClass]
[CoversNode("docx-reading")]
public class DocxTableEdgesTests
{
    private const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    private static string Border(string side, int size, string colour = "000000") => $"<w:{side} w:val=\"single\" w:sz=\"{size}\" w:space=\"0\" w:color=\"{colour}\"/>";

    private static string None(string side) => $"<w:{side} w:val=\"nil\"/>";

    private static string Cell(string borders, string more = "") => $"<w:tc><w:tcPr>{more}<w:tcBorders>{borders}</w:tcBorders></w:tcPr><w:p/></w:tc>";

    /// <summary>The rows of a table with borders of <paramref name="inside"/> eighths of a point between its cells and of twelve round it, as formatted.</summary>
    private static List<DocxRow> Rows(int inside, params string[] rows)
    {
        var borders = string.Concat(new[] { "top", "left", "bottom", "right" }.Select(side => Border(side, 12))) + Border("insideH", inside) + Border("insideV", inside);
        var text = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                   + $"<w:document {W}><w:body><w:tbl><w:tblPr><w:tblBorders>{borders}</w:tblBorders></w:tblPr><w:tblGrid><w:gridCol w:w=\"2000\"/><w:gridCol w:w=\"2000\"/></w:tblGrid>"
                   + string.Concat(rows.Select(row => $"<w:tr>{row}</w:tr>")) + "</w:tbl></w:body></w:document>";

        ContentNode tree = DocxParser.Parse(text);
        foreach (var stage in new IAstStage[] { new DocxNaming(null), new DocxReadPackage(null), new DocxFormatting(null) }) tree = stage.Run(tree);
        return [.. tree.SelfAndDescendants().OfType<DocxRow>()];
    }

    private static List<DocxCell> Cells(DocxRow row) => [.. row.SelfAndDescendants().OfType<DocxCell>()];

    [TestMethod]
    public void EachEdge_IsDrawnByOneCell_TheTablesOwnRoundItAndTheInsideOneBetween()
    {
        var rows = Rows(4, Cell("") + Cell(""), Cell("") + Cell(""));
        var (top, foot) = (Cells(rows[0]), Cells(rows[1]));

        Assert.AreEqual(1.5, top[0].Edges.Top.Single().Border.Width, "the table's own along its top");
        Assert.AreEqual(0.5, foot[0].Edges.Top.Single().Border.Width, "the inside one between rows, drawn by the lower");
        Assert.AreEqual(0, top[0].Edges.Bottom.Count, "and not by the upper as well");
        Assert.AreEqual(1.5, foot[1].Edges.Bottom.Single().Border.Width, "the table's own along its foot");
        Assert.AreEqual(1.5, top[0].Edges.Start?.Width, "the table's own at its start");
        Assert.AreEqual(0.5, top[1].Edges.Start?.Width, "the inside one between columns, drawn by the later");
        Assert.IsNull(top[0].Edges.End);
        Assert.AreEqual(1.5, top[1].Edges.End?.Width, "the table's own at its end");
        Assert.AreEqual((1.5, 0.5, 0.0, 1.5), (rows[0].Rule, rows[1].Rule, rows[0].Under, rows[1].Under), "each row knows how thick the rules along its top and the table's foot are");
    }

    [TestMethod]
    [DataRow(4, 4, null, "FF0000", DisplayName = "as wide as the table's inside one: the one the cell writes")]
    [DataRow(8, 4, null, "000000", DisplayName = "thinner than the table's inside one: the wider")]
    [DataRow(4, 8, 12, "0000FF", DisplayName = "thinner than what the cell below writes: the wider")]
    [DataRow(4, 8, 8, "FF0000", DisplayName = "as wide as what the cell below writes: the one before")]
    public void AnEdgeTwoCellsShare_IsDrawnWithTheOneThatSaysMore(int inside, int above, int? below, string colour)
    {
        var rows = Rows(inside, Cell(Border("bottom", above, "FF0000")), Cell(below is { } size ? Border("top", size, "0000FF") : ""));

        Assert.AreEqual(DocxValues.Hex(colour), Cells(rows[1])[0].Edges.Top.Single().Border.Color?.Rgb);
    }

    [TestMethod]
    public void OneSideSayingNone_LeavesTheOthersDrawn_AndBothNeither()
    {
        Assert.AreEqual(1, Cells(Rows(4, Cell(""), Cell(None("top")))[1])[0].Edges.Top.Count, "the table's inside border still stands for the cell above");
        Assert.AreEqual(0, Cells(Rows(4, Cell(None("bottom")), Cell(None("top")))[1])[0].Edges.Top.Count);
    }

    [TestMethod]
    public void ARowSettingItsBordersOtherwiseThanItsTable_IsDrawnWithItsOwn()
    {
        var none = string.Concat(new[] { "top", "left", "bottom", "right", "insideH", "insideV" }.Select(side => $"<w:{side} w:val=\"none\" w:sz=\"0\"/>"));
        var otherwise = $"<w:tblPrEx><w:tblBorders>{none}</w:tblBorders></w:tblPrEx>";
        var rows = Rows(4, Cell("") + Cell(""), otherwise + Cell("") + Cell(""), otherwise + Cell("") + Cell(""));

        Assert.AreEqual(1.5, rows[0].Rule, "the table's own along the top of a row that says nothing");
        Assert.AreEqual((0.0, 0.0), (rows[2].Rule, rows[2].Under), "none between two rows without any, nor under the last");
        foreach (var cell in Cells(rows[2])) Assert.AreEqual(DocxCellEdges.None, cell.Edges);
    }

    [TestMethod]
    public void ACellUnderSeveral_HasEachStretchOfItsTopFromTheCellOverIt()
    {
        var rows = Rows(4, Cell(Border("bottom", 24)) + Cell(""), Cell("", "<w:gridSpan w:val=\"2\"/>"));
        var top = Cells(rows[1])[0].Edges.Top;

        CollectionAssert.AreEqual(new[] { (0, 1, 3.0), (1, 1, 0.5) }, top.Select(edge => (edge.Column, edge.Span, edge.Border.Width)).ToList());
        Assert.AreEqual(3.0, rows[1].Rule, "the row's rule is as thick as the thickest of them");
    }
}
