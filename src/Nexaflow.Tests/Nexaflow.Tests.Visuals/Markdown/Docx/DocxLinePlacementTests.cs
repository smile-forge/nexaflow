using System.Collections.Generic;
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
/// Which row of pixels each line's letters stand on, down the page: every row expected here was read off Word's own window, showing the same
/// paragraph at the same margin.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("docx-pages")]
public class DocxLinePlacementTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>A paragraph of <paramref name="lines"/> lines in <paramref name="font"/> at <paramref name="size"/> half points, spaced as <paramref name="spacing"/> says.</summary>
    private static string Paragraph(string font, int size, string spacing, int lines = 1) =>
        $"<w:p><w:pPr><w:spacing {spacing}/></w:pPr><w:r><w:rPr><w:rFonts w:ascii=\"{font}\" w:hAnsi=\"{font}\"/><w:sz w:val=\"{size}\"/></w:rPr>"
        + string.Join("<w:br/>", Enumerable.Repeat("<w:t>HHHH</w:t>", lines)) + "</w:r></w:p>";

    /// <summary>The namespaces a drawing's markup is written in.</summary>
    private const string Spaces = " xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\""
        + " xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"";

    /// <summary>A run anchoring an inch-tall drawing at the top left of its paragraph, the text kept off it as <paramref name="wrap"/> says.</summary>
    private static string Floating(string wrap) =>
        "<w:r><w:drawing><wp:anchor distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\" simplePos=\"0\" relativeHeight=\"1\" behindDoc=\"0\" locked=\"0\" layoutInCell=\"1\" allowOverlap=\"1\">"
        + "<wp:simplePos x=\"0\" y=\"0\"/><wp:positionH relativeFrom=\"column\"><wp:posOffset>0</wp:posOffset></wp:positionH>"
        + $"<wp:positionV relativeFrom=\"paragraph\"><wp:posOffset>0</wp:posOffset></wp:positionV><wp:extent cx=\"914400\" cy=\"914400\"/><wp:{wrap}/>"
        + "<wp:docPr id=\"1\" name=\"Box\"/><a:graphic><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"><wps:wsp><wps:spPr>"
        + "<a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"914400\" cy=\"914400\"/></a:xfrm><a:prstGeom prst=\"rect\"/><a:solidFill><a:srgbClr val=\"336699\"/></a:solidFill>"
        + "</wps:spPr></wps:wsp></a:graphicData></a:graphic></wp:anchor></w:drawing></w:r>";

    /// <summary>How far down the page's own top each line of <paramref name="body"/> stands on its baseline, under a margin of <paramref name="margin"/> twips.</summary>
    private static List<double> Baselines(string body, int margin, string? compat = null)
    {
        // Letters are painted on the whole pixel nearest their baseline.
        var page = Page(body, margin, compat);
        return [.. page.SelfAndDescendants().Where(piece => piece.Words?.Glyphs.Text == "HHHH")
                       .Select(piece => System.Math.Floor(piece.Bounds.Y + piece.Words!.Glyphs.Baseline - page.Bounds.Y + 0.5))];
    }

    /// <summary>The first page <paramref name="body"/> is laid on, under a margin of <paramref name="margin"/> twips, its settings asking for <paramref name="compat"/>.</summary>
    private static LayoutPiece Page(string body, int margin, string? compat)
    {
        var settings = compat is null ? string.Empty
            : DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
              + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
              + $"<Relationship Id=\"rId1\" Type=\"{Relationships}/settings\" Target=\"settings.xml\"/></Relationships>"
              + DocxPackageText.Header("/word/settings.xml", DocxPartBytes.Utf8, first: false)
              + $"<w:settings xmlns:w=\"{W}\"><w:compat>{compat}</w:compat></w:settings>";
        var package = settings + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: compat is null)
            + $"<w:document xmlns:w=\"{W}\"><w:body>{body}<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/>"
            + $"<w:pgMar w:top=\"{margin}\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        return laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
    }

    [TestMethod]
    [DataRow("Calibri", 22, "w:after=\"0\" w:line=\"240\"", 1140, 90, DisplayName = "single spaced")]
    [DataRow("Calibri", 32, "w:after=\"200\" w:line=\"276\"", 1440, 116, DisplayName = "space after")]
    [DataRow("Calibri", 32, "w:after=\"200\" w:line=\"276\"", 1417, 115, DisplayName = "space after, from part-way through a pixel")]
    [DataRow("Calibri", 24, "w:after=\"160\" w:line=\"278\"", 1440, 111, DisplayName = "space after, the words' own reach rounded down")]
    [DataRow("Times New Roman", 24, "w:before=\"160\" w:after=\"160\" w:line=\"240\"", 1418, 121, DisplayName = "space before and after")]
    [DataRow("Times New Roman", 20, "w:after=\"0\" w:line=\"280\" w:lineRule=\"exact\"", 1140, 91, DisplayName = "exactly so tall")]
    [DataRow("Georgia", 20, "w:after=\"0\" w:line=\"280\" w:lineRule=\"exact\"", 1140, 91, DisplayName = "exactly so tall, whatever the face reaches")]
    public void AParagraphsFirstLine_StandsOnTheRowWordStandsItOn(string font, int size, string spacing, int margin, int row) =>
        UiThread.Run(() => Assert.AreEqual(row, Baselines(Paragraph(font, size, spacing), margin)[0]));

    [TestMethod]
    public void ALinesOfAParagraph_AreCountedFromTheWholePixelItStartsOn() => UiThread.Run(() =>
    {
        // Lines of 14 points are eighteen and two thirds of a pixel: from a whole pixel the rows between them go 19, 18, 19 however the margin falls.
        var spacing = "w:after=\"0\" w:line=\"280\" w:lineRule=\"exact\"";
        var whole = Baselines(Paragraph("Calibri", 20, spacing, lines: 7), 1440);
        var part = Baselines(Paragraph("Calibri", 20, spacing, lines: 7), 1446);

        CollectionAssert.AreEqual(whole.SkipLast(1).ToList(), part.SkipLast(1).ToList(), "four tenths of a pixel lower, the same rows");
    });

    [TestMethod]
    public void APictureReachingHighestOnItsLine_LeavesNoPixelOverAboveIt() => UiThread.Run(() =>
    {
        // An inch-tall picture and a word on its line: words alone would take the spare pixel above them, a picture's top is the line's own.
        var picture = "<w:r><w:drawing><wp:inline><wp:extent cx=\"914400\" cy=\"914400\"/><wp:docPr id=\"1\" name=\"Box\"/>"
            + "<a:graphic><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"><wps:wsp><wps:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/>"
            + "<a:ext cx=\"914400\" cy=\"914400\"/></a:xfrm><a:prstGeom prst=\"rect\"/></wps:spPr></wps:wsp></a:graphicData></a:graphic></wp:inline></w:drawing></w:r>";
        var spaces = " xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\""
            + " xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"";
        var line = Paragraph("Calibri", 22, "w:after=\"160\" w:line=\"259\"").Replace("<w:p>", $"<w:p{spaces}>").Replace("</w:pPr>", "</w:pPr>" + picture);

        Assert.AreEqual(94 + 96, Baselines(line, 1417)[0], "ninety-six pixels below the whole pixel the paragraph starts on");
    });

    [TestMethod]
    public void ADrawingPlacedAgainstItsParagraph_StandsFromAboveTheSpaceBeforeIt_WhichGoesWithTheParagraphsFirstLine() => UiThread.Run(() =>
    {
        // An inch-tall drawing at its paragraph's own top, text kept above and below it, and two lines' worth of space before the paragraph.
        var body = Paragraph("Calibri", 22, "w:before=\"480\" w:after=\"0\" w:line=\"240\"").Replace("<w:p>", $"<w:p{Spaces}>").Replace("</w:pPr>", "</w:pPr>" + Floating("wrapTopAndBottom"));
        var page = Page(body, 1440, null);
        var box = page.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Drawing).Bounds;

        Assert.AreEqual(96, box.Y - page.Bounds.Y, 0.01, "at the paragraph's top, above its space");
        Assert.AreEqual(96 + 96 + 32 + 14, Baselines(body, 1440)[0], "below the drawing's foot by the space before");
    });

    [TestMethod]
    public void ALineHoldingOnlyWhatFloats_IsAsTallAsTheParagraphsMark_NotTheRunAnchoringIt() => UiThread.Run(() =>
    {
        // The mark is ten points and the run holding the drawing thirty-six: the paragraph after it stands where ten points leave it.
        string Anchoring(string run) => $"<w:p{Spaces}><w:pPr><w:spacing w:after=\"0\" w:line=\"240\"/><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\"/><w:sz w:val=\"20\"/></w:rPr></w:pPr>{run}</w:p>";
        var after = Paragraph("Calibri", 22, "w:after=\"0\" w:line=\"240\"");
        var large = Floating("wrapNone").Replace("<w:r>", "<w:r><w:rPr><w:sz w:val=\"72\"/></w:rPr>");

        Assert.AreEqual(Baselines(Anchoring(string.Empty) + after, 1440)[0], Baselines(Anchoring(large) + after, 1440)[0]);
    });

    [TestMethod]
    public void ABreakEndingAParagraph_LeavesALineAfterIt() => UiThread.Run(() =>
    {
        // The line left holds the paragraph's mark alone, and is as tall as the mark is set.
        var spacing = "w:after=\"0\" w:line=\"240\"";
        var mark = "<w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\"/><w:sz w:val=\"22\"/></w:rPr></w:pPr>";
        var ended = Paragraph("Calibri", 22, spacing).Replace("</w:pPr>", mark).Replace("</w:r></w:p>", "<w:br/></w:r></w:p>") + Paragraph("Calibri", 22, spacing);
        var written = Paragraph("Calibri", 22, spacing, lines: 2) + Paragraph("Calibri", 22, spacing);

        Assert.AreEqual(Baselines(written, 1440)[2], Baselines(ended, 1440)[1], 1, "the paragraph after it stands where two lines leave it");
    });

    [TestMethod]
    public void BetweenTwoParagraphs_StandsTheLargerOfTheirSpaces_UnlessTheDocumentAddsThem() => UiThread.Run(() =>
    {
        var together = Paragraph("Calibri", 22, "w:after=\"0\" w:line=\"240\"") + Paragraph("Calibri", 22, "w:before=\"480\" w:after=\"0\" w:line=\"240\"");
        var apart = Paragraph("Calibri", 22, "w:after=\"240\" w:line=\"240\"") + Paragraph("Calibri", 22, "w:before=\"480\" w:after=\"0\" w:line=\"240\"");

        double Gap(string body, string? compat = null) => Baselines(body, 1440, compat) is [var first, var second] ? second - first : double.NaN;

        Assert.AreEqual(Gap(together), Gap(apart), 1, "the space after is within the larger space before");
        Assert.AreEqual(Gap(together) + 16, Gap(apart, "<w:doNotUseHTMLParagraphAutoSpacing/>"), 1, "twelve points more, both standing");
    });
}
