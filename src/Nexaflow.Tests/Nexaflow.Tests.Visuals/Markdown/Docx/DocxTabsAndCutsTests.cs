using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>Where tabs set what follows them across the line, and what of a story too long for its row or its box is shown.</summary>
[TestClass]
[DoNotParallelize]
[CoversNode("docx-pages")]
public class DocxTabsAndCutsTests
{
    private const string Spaces = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" "
        + "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
        + "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"";

    /// <summary>The page <paramref name="body"/> is laid on: eight inches of paper with inch margins, so six inches — 576 pixels — of room.</summary>
    private static LayoutPiece Page(string body)
    {
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
            + $"<w:document {Spaces}><w:body>{body}<w:sectPr><w:pgSz w:w=\"11520\" w:h=\"15840\"/>"
            + "<w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>";
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        return laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
    }

    /// <summary>Where <paramref name="word"/> stands on the page, from its margins.</summary>
    private static LayoutRect Word(LayoutPiece page, string word)
    {
        var box = page.SelfAndDescendants().Single(piece => piece.Words?.Glyphs.Text == word).Bounds;
        return new LayoutRect(box.X - page.Bounds.X - 96, box.Y - page.Bounds.Y - 96, box.Width, box.Height);
    }

    private static string Run(string holds) => $"<w:r>{holds}</w:r>";

    [TestMethod]
    public void WhatFollowsACentredAndARightTab_StandsAgainstEachStop_OnOneLine() => UiThread.Run(() =>
    {
        var page = Page("<w:p><w:pPr><w:tabs><w:tab w:val=\"center\" w:pos=\"4320\"/><w:tab w:val=\"right\" w:pos=\"8640\"/></w:tabs></w:pPr>"
                        + Run("<w:t>Left</w:t><w:tab/><w:t>Middle</w:t><w:tab/><w:t>Right</w:t>") + "</w:p>");
        var (left, middle, right) = (Word(page, "Left"), Word(page, "Middle"), Word(page, "Right"));

        Assert.AreEqual(288, middle.X + (middle.Width / 2), 0.5, "centred on its stop");
        Assert.AreEqual(576, right.X + right.Width, 0.5, "ending at its stop, on the margin");
        Assert.AreEqual(left.Y, right.Y, 0.01, "all on the one line");
    });

    [TestMethod]
    public void APositionTab_IsMeasuredFromTheMargins_WhateverTheIndentsAndStops() => UiThread.Run(() =>
    {
        var page = Page("<w:p><w:pPr><w:ind w:left=\"-720\"/></w:pPr>"
                        + Run("<w:ptab w:relativeTo=\"margin\" w:alignment=\"center\" w:leader=\"none\"/><w:t>Middle</w:t>")
                        + Run("<w:ptab w:relativeTo=\"margin\" w:alignment=\"right\" w:leader=\"none\"/><w:t>Right</w:t>") + "</w:p>");
        var (middle, right) = (Word(page, "Middle"), Word(page, "Right"));

        Assert.AreEqual(288, middle.X + (middle.Width / 2), 0.5, "the middle of the room between the margins");
        Assert.AreEqual(576, right.X + right.Width, 0.5, "the right margin");
    });

    [TestMethod]
    public void ARowExactlySoTall_CutsWhatRunsPastIt() => UiThread.Run(() =>
    {
        string Row(string rule) => $"<w:tbl><w:tblPr/><w:tblGrid><w:gridCol w:w=\"4320\"/></w:tblGrid><w:tr><w:trPr><w:trHeight w:hRule=\"{rule}\" w:val=\"400\"/></w:trPr><w:tc><w:p>{Run("<w:t>First</w:t>")}</w:p>"
                                   + $"<w:p>{Run("<w:t>Second</w:t>")}</w:p></w:tc></w:tr></w:tbl><w:p/>";

        Assert.AreEqual(1, Cuts(Page(Row("exact"))), "the second paragraph runs past the row");
        Assert.AreEqual(0, Cuts(Page(Row("atLeast"))), "a row at least so tall grows to hold them");
    });

    [TestMethod]
    public void ATextBoxNotGrownByItsWords_CutsWhatRunsPastIt() => UiThread.Run(() =>
    {
        string Box(string fit) => "<w:p>" + Run("<w:drawing><wp:inline><wp:extent cx=\"914400\" cy=\"190500\"/><wp:docPr id=\"1\" name=\"Box\"/><a:graphic><a:graphicData "
            + "uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"><wps:wsp><wps:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"914400\" cy=\"190500\"/></a:xfrm>"
            + $"<a:prstGeom prst=\"rect\"/></wps:spPr><wps:txbx><w:txbxContent><w:p>{Run("<w:t>First</w:t>")}</w:p><w:p>{Run("<w:t>Second</w:t>")}</w:p></w:txbxContent></wps:txbx>"
            + $"<wps:bodyPr>{fit}</wps:bodyPr></wps:wsp></a:graphicData></a:graphic></wp:inline></w:drawing>") + "</w:p>";

        Assert.AreEqual(1, Cuts(Page(Box("<a:noAutofit/>"))), "twenty pixels of box, two lines of words");
        Assert.AreEqual(0, Cuts(Page(Box("<a:spAutoFit/>"))), "a box fitted to its words shows them all");
    });

    /// <summary>How many of the page's pieces are cut to a shape — the page itself, always cut to its paper, left out.</summary>
    private static int Cuts(LayoutPiece page) => page.SelfAndDescendants().Count(piece => piece.Kind != DocxPieceKinds.Page && piece.Painting?.Clip is not null);
}
