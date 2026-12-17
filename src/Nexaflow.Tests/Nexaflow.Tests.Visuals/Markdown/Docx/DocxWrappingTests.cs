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
/// Text is kept off a drawing floating among it as the drawing says, as Word keeps it: beside its box, either side of it or on one side only, above
/// and below it only, or run over where it says nothing keeps text off it — the paragraph anchoring it set round it too, and every paragraph after
/// it on the page that comes beside it.
/// </summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxWrappingTests
{
    private const string Spaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" "
        + "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" "
        + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
        + "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"";

    /// <summary>An inch, in the EMUs a drawing is measured in.</summary>
    private const long Inch = 914400;

    /// <summary>Words enough to run past a drawing an inch and a half tall in a few lines.</summary>
    private static readonly string Long = string.Join(' ', Enumerable.Range(1, 220).Select(word => $"w{word}"));

    /// <summary>
    /// A shape <paramref name="width"/> by <paramref name="height"/> floating from its paragraph, placed across its column as
    /// <paramref name="across"/> says, the text kept off it as <paramref name="wrap"/> says.
    /// </summary>
    private static string Floating(string across, string wrap, long width = Inch * 3 / 2, long height = Inch * 3 / 2, string distance = "distT=\"0\" distB=\"0\" distL=\"0\" distR=\"0\"") =>
        $"<w:r><w:drawing><wp:anchor {distance} behindDoc=\"0\" relativeHeight=\"1\" allowOverlap=\"1\" layoutInCell=\"1\" simplePos=\"0\" locked=\"0\">"
        + $"<wp:simplePos x=\"0\" y=\"0\"/><wp:positionH relativeFrom=\"column\">{across}</wp:positionH>"
        + "<wp:positionV relativeFrom=\"paragraph\"><wp:posOffset>0</wp:posOffset></wp:positionV>"
        + $"<wp:extent cx=\"{width}\" cy=\"{height}\"/><wp:effectExtent l=\"0\" t=\"0\" r=\"0\" b=\"0\"/>{wrap}<wp:docPr id=\"1\" name=\"Shape 1\"/>"
        + "<a:graphic><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\">"
        + "<wps:wsp><wps:spPr><a:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"" + width + "\" cy=\"" + height + "\"/></a:xfrm><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom>"
        + "<a:solidFill><a:srgbClr val=\"4472C4\"/></a:solidFill></wps:spPr><wps:bodyPr/></wps:wsp>"
        + "</a:graphicData></a:graphic></wp:anchor></w:drawing></w:r>";

    /// <summary>A document of <paramref name="paragraphs"/>, the first anchoring <paramref name="floating"/> ahead of its words.</summary>
    private static string Document(string floating, params string[] paragraphs) =>
        DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
        + $"<w:document {Spaces}><w:body>"
        + string.Concat(paragraphs.Select((words, at) => $"<w:p>{(at == 0 ? floating : string.Empty)}<w:r><w:t xml:space=\"preserve\">{words}</w:t></w:r></w:p>"))
        + "</w:body></w:document>";

    /// <summary>The document laid, with the box its drawing stands in and every stretch of words drawn, each where it stands.</summary>
    private static (LayoutRect Drawing, List<(string Words, LayoutRect Box)> Words) Laid(string package)
    {
        var (drawings, words) = LaidAll(package);
        Assert.AreEqual(1, drawings.Count, "one drawing");
        return (drawings[0], words);
    }

    /// <summary>The document laid, with the box each drawing placed on a page stands in — not the shapes it draws inside itself — and every stretch of words drawn.</summary>
    private static (List<LayoutRect> Drawings, List<(string Words, LayoutRect Box)> Words) LaidAll(string package)
    {
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 900, true);
        var pieces = laid.Tree.Root.SelfAndDescendants().ToList();
        var drawings = pieces.Where(piece => piece.Kind == DocxPieceKinds.Drawing && piece.Ancestors().All(up => up.Kind != DocxPieceKinds.Drawing)).Select(piece => piece.Bounds).ToList();
        var words = pieces.Where(piece => piece.Words is { } words && words.Glyphs.Text.Trim().Length > 0)
                          .Select(piece => (piece.Words!.Glyphs.Text.Trim(), piece.Bounds)).ToList();
        return (drawings, words);
    }

    /// <summary>Whether <paramref name="box"/> stands across <paramref name="drawing"/>, beyond a hair either way.</summary>
    private static bool Over(LayoutRect box, LayoutRect drawing) =>
        box.Right > drawing.X + 0.5 && box.X < drawing.Right - 0.5 && box.Bottom > drawing.Y + 0.5 && box.Y < drawing.Bottom - 0.5;

    [TestMethod]
    public void ADrawingTextGoesRoundBesideItsBox_KeepsTheWordsOffIt_AndTheyGoOnBesideIt_ThenUnderIt() => UiThread.Run(() =>
    {
        var (drawing, words) = Laid(Document(Floating("<wp:posOffset>0</wp:posOffset>", "<wp:wrapSquare wrapText=\"bothSides\"/>"), Long));

        Assert.IsFalse(words.Exists(word => Over(word.Box, drawing)), "no word is set over the drawing: " + string.Join(", ", words.Where(word => Over(word.Box, drawing)).Select(word => word.Words)));
        Assert.IsTrue(words.Exists(word => word.Box.Y < drawing.Bottom && word.Box.X >= drawing.Right - 0.5), "the paragraph anchoring it goes on beside it");
        var left = words.Min(word => word.Box.X);
        Assert.IsTrue(left < drawing.X + 0.5, "under it, lines start where the column does");
        Assert.IsTrue(words.Where(word => word.Box.Y < drawing.Bottom - 0.5).All(word => word.Box.X >= drawing.Right - 0.5), "beside it, every line starts past it");
    });

    [TestMethod]
    public void ADrawingTextGoesAboveAndBelow_LeavesNoWordsBesideIt() => UiThread.Run(() =>
    {
        var (drawing, words) = Laid(Document(Floating("<wp:posOffset>0</wp:posOffset>", "<wp:wrapTopAndBottom/>", width: Inch), Long));

        Assert.IsFalse(words.Exists(word => word.Box.Bottom > drawing.Y + 0.5 && word.Box.Y < drawing.Bottom - 0.5), "no word stands beside it, however narrow it is");
        Assert.IsTrue(words.Exists(word => word.Box.Y >= drawing.Bottom - 0.5), "the words go on below it");
    });

    [TestMethod]
    public void ADrawingInTheMiddle_TextGoesRoundBothSides_OnTheSameLines() => UiThread.Run(() =>
    {
        var (drawing, words) = Laid(Document(Floating("<wp:align>center</wp:align>", "<wp:wrapSquare wrapText=\"bothSides\"/>", width: Inch), Long));

        Assert.IsFalse(words.Exists(word => Over(word.Box, drawing)), "no word is set over it");
        var beside = words.Where(word => word.Box.Y < drawing.Bottom - 0.5 && word.Box.Bottom > drawing.Y + 0.5).ToList();
        Assert.IsTrue(beside.Exists(word => word.Box.Right <= drawing.X + 0.5), "words stand to its left");
        Assert.IsTrue(beside.Exists(word => word.Box.X >= drawing.Right - 0.5), "and to its right");

        // Read in order, each line's words left of it come before those right of it.
        var first = beside.OrderBy(word => word.Box.Y).ThenBy(word => word.Box.X).First();
        Assert.IsTrue(first.Box.Right <= drawing.X + 0.5, "a line's words start left of it and go on right of it");
    });

    [TestMethod]
    public void ADrawingKeepingTextToItsLargerSide_LeavesTheNarrowerEmpty() => UiThread.Run(() =>
    {
        // Two inches in from the column's start, so the room right of it is the wider.
        var (drawing, words) = Laid(Document(Floating($"<wp:posOffset>{Inch * 2}</wp:posOffset>", "<wp:wrapSquare wrapText=\"largest\"/>", width: Inch), Long));

        var beside = words.Where(word => word.Box.Y < drawing.Bottom - 0.5 && word.Box.Bottom > drawing.Y + 0.5).ToList();
        Assert.IsTrue(beside.Count > 0, "words go on beside it");
        Assert.IsTrue(beside.All(word => word.Box.X >= drawing.Right - 0.5), "only on its wider side: " + string.Join(", ", beside.Where(word => word.Box.X < drawing.Right - 0.5).Select(word => word.Words)));
    });

    [TestMethod]
    public void TheDistanceADrawingKeepsTextAt_IsKeptBesideIt() => UiThread.Run(() =>
    {
        // A quarter of an inch to its right.
        var (drawing, words) = Laid(Document(Floating("<wp:posOffset>0</wp:posOffset>", "<wp:wrapSquare wrapText=\"bothSides\"/>", distance: $"distT=\"0\" distB=\"0\" distL=\"0\" distR=\"{Inch / 4}\""), Long));

        var quarter = DocxUnits.Dip(18);
        var beside = words.Where(word => word.Box.Y < drawing.Bottom - 0.5).ToList();
        Assert.IsTrue(beside.Count > 0);
        Assert.IsTrue(beside.All(word => word.Box.X >= drawing.Right + quarter - 0.5), "the words beside it keep a quarter inch off it");
    });

    [TestMethod]
    public void ADrawingSayingNothingKeepsTextOffIt_IsRunOverByTheWords() => UiThread.Run(() =>
    {
        var (drawing, words) = Laid(Document(Floating("<wp:posOffset>0</wp:posOffset>", "<wp:wrapNone/>"), Long));

        Assert.IsTrue(words.Exists(word => Over(word.Box, drawing)), "the words run where they would, over it");
    });

    [TestMethod]
    public void TheParagraphsAfterTheOneAnchoringIt_GoRoundItToo() => UiThread.Run(() =>
    {
        var (drawing, words) = Laid(Document(Floating("<wp:posOffset>0</wp:posOffset>", "<wp:wrapSquare wrapText=\"bothSides\"/>", height: Inch * 3), "short", "x1 x2 x3 x4 x5 x6 x7 x8", Long));

        Assert.IsFalse(words.Exists(word => Over(word.Box, drawing)), "no paragraph's words are set over it");
        var later = words.Single(word => word.Words.StartsWith("x1", StringComparison.Ordinal));
        Assert.IsTrue(later.Box.X >= drawing.Right - 0.5, "a paragraph after it, beside it, starts past it");
    });

    [TestMethod]
    public void ADrawingTextGoesRoundAlongItsOutline_IsFollowedLineByLine() => UiThread.Run(() =>
    {
        // A triangle standing on its long side: narrow at the top, as wide as its box at its foot.
        const string Triangle = "<wp:wrapTight wrapText=\"bothSides\"><wp:wrapPolygon edited=\"0\"><wp:start x=\"0\" y=\"0\"/><wp:lineTo x=\"0\" y=\"21600\"/>"
                                + "<wp:lineTo x=\"21600\" y=\"21600\"/><wp:lineTo x=\"0\" y=\"0\"/></wp:wrapPolygon></wp:wrapTight>";
        var (drawing, words) = Laid(Document(Floating("<wp:posOffset>0</wp:posOffset>", Triangle, width: Inch * 2, height: Inch * 2), Long));

        var beside = words.Where(word => word.Box.Y < drawing.Bottom - 0.5 && word.Box.Bottom > drawing.Y + 0.5).ToList();
        foreach (var (said, box) in beside)
        {
            // The outline's right edge reaches furthest at the foot of the line.
            var edge = drawing.X + (Math.Min(box.Bottom, drawing.Bottom) - drawing.Y) / drawing.Height * drawing.Width;
            Assert.IsTrue(box.X >= edge - 0.5 || box.Right <= drawing.X + 0.5, $"'{said}' is kept off the outline: {box.X} against {edge}");
        }

        var starts = beside.GroupBy(word => Math.Round(word.Box.Y)).OrderBy(line => line.Key).Select(line => line.Min(word => word.Box.X)).ToList();
        Assert.IsTrue(starts.Count >= 3, "several lines go beside it");
        Assert.IsTrue(starts[0] < starts[^1] - 20, "the lines beside its narrow top start further in than those beside its foot");
    });

    [TestMethod]
    public void ADrawingFloatingFromTheHeader_KeepsTheBodysTextOffItOnEveryPage_ParagraphsRunningOnIncluded() => UiThread.Run(() =>
    {
        const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var header = "<w:p>" + Floating("<wp:posOffset>0</wp:posOffset>", "<wp:wrapSquare wrapText=\"bothSides\"/>").Replace(
                         "<wp:positionV relativeFrom=\"paragraph\"><wp:posOffset>0</wp:posOffset></wp:positionV>",
                         $"<wp:positionV relativeFrom=\"page\"><wp:posOffset>{Inch * 3}</wp:posOffset></wp:positionV>", StringComparison.Ordinal) + "</w:p>";
        var words = string.Join(' ', Enumerable.Range(1, 1400).Select(word => $"w{word}"));

        var package = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
                      + $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{Relationships}/header\" Target=\"header1.xml\"/></Relationships>"
                      + DocxPackageText.Header("/word/header1.xml", DocxPartBytes.Utf8, first: false) + $"<w:hdr {Spaces}>{header}</w:hdr>"
                      + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
                      + $"<w:document {Spaces} xmlns:r=\"{Relationships}\"><w:body><w:p><w:r><w:t xml:space=\"preserve\">{words}</w:t></w:r></w:p>"
                      + "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"rId1\"/></w:sectPr></w:body></w:document>";

        var (drawings, laid) = LaidAll(package);
        Assert.IsTrue(drawings.Count >= 2, $"the header's drawing stands on every page: {drawings.Count}");
        foreach (var drawing in drawings)
        {
            Assert.IsFalse(laid.Exists(word => Over(word.Box, drawing)), "no word of the body is set over it: " + string.Join(", ", laid.Where(word => Over(word.Box, drawing)).Take(5).Select(word => word.Words)));
            Assert.IsTrue(laid.Exists(word => word.Box.Y < drawing.Bottom - 0.5 && word.Box.Bottom > drawing.Y + 0.5 && word.Box.X >= drawing.Right - 0.5), "the body's words go on beside it");
        }
    });

    [TestMethod]
    public void ALineMovedDownToTheFootOfATallDrawing_IsPastIt_AndTheParagraphGoesOnUnderIt() => UiThread.Run(() =>
    {
        // Most of a page tall, a quarter inch into the paragraph anchoring it, as wide as the column: every line after the first moves down past it,
        // to a place worked out from where the paragraph stands.
        var floating = Floating("<wp:posOffset>-57150</wp:posOffset>", "<wp:wrapTopAndBottom/>", width: 6441440, height: 6144895)
            .Replace("<wp:posOffset>0</wp:posOffset></wp:positionV>", "<wp:posOffset>217805</wp:posOffset></wp:positionV>", StringComparison.Ordinal);
        var (drawings, words) = LaidAll(Document(floating, Long, Long));

        var drawing = drawings[0];
        Assert.IsFalse(words.Exists(word => Over(word.Box, drawing)), "no word is set over it");
        Assert.IsTrue(words.Exists(word => word.Box.Y >= drawing.Bottom - 0.5), "the paragraph goes on under it");
    });

    /// <summary>A table of one column <paramref name="width"/> twentieths of a point wide, a row a cell, each holding the words given.</summary>
    private static string Table(int width, params string[] cells) =>
        $"<w:tbl><w:tblPr><w:tblW w:w=\"0\" w:type=\"auto\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"{width}\"/></w:tblGrid>"
        + string.Concat(cells.Select(cell => $"<w:tr><w:tc><w:tcPr><w:tcW w:w=\"{width}\" w:type=\"dxa\"/></w:tcPr><w:p>{cell}</w:p></w:tc></w:tr>"))
        + "</w:tbl>";

    private static string Body(string body) =>
        DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true) + $"<w:document {Spaces}><w:body>{body}</w:body></w:document>";

    [TestMethod]
    public void ATableWithinTheSpaceADrawingKeepsBesideIt_StaysBesideIt_AndOneCrossingItsBox_IsMovedDownPastIt() => UiThread.Run(() =>
    {
        // Two inches across with a quarter inch kept either side; the narrow table reaches into that quarter inch, the wide one into the box.
        var floating = Floating($"<wp:posOffset>{Inch * 2}</wp:posOffset>", "<wp:wrapSquare wrapText=\"bothSides\"/>", distance: $"distT=\"0\" distB=\"0\" distL=\"{Inch / 4}\" distR=\"{Inch / 4}\"");
        var (drawings, words) = LaidAll(Body($"<w:p>{floating}<w:r><w:t>anchor</w:t></w:r></w:p>{Table(2800, "<w:r><w:t>narrow</w:t></w:r>")}"
                                             + $"<w:p><w:r><w:t>between</w:t></w:r></w:p>{Table(4320, "<w:r><w:t>wide</w:t></w:r>")}"));

        var drawing = drawings[0];
        var narrow = words.First(word => word.Words == "narrow");
        Assert.IsTrue(narrow.Box.Y < drawing.Bottom, "the narrow table stands beside it");
        Assert.IsTrue(words.First(word => word.Words == "wide").Box.Y >= drawing.Bottom - 0.5, "the wide one under it");
    });

    [TestMethod]
    public void ADrawingFloatingFromATablesRow_LeavesTheTablesNextRowsWhereTheyStand() => UiThread.Run(() =>
    {
        var floating = Floating("<wp:posOffset>0</wp:posOffset>", "<wp:wrapTopAndBottom/>").Replace("layoutInCell=\"1\"", "layoutInCell=\"0\"", StringComparison.Ordinal);
        var (drawings, words) = LaidAll(Body(Table(4320, $"{floating}<w:r><w:t>first</w:t></w:r>", "<w:r><w:t>second</w:t></w:r>") + "<w:p><w:r><w:t>after</w:t></w:r></w:p>"));

        var (first, second) = (words.First(word => word.Words == "first"), words.First(word => word.Words == "second"));
        Assert.IsTrue(second.Box.Y - first.Box.Bottom < 20, "the second row follows the first");
        Assert.IsTrue(drawings[0].Bottom > second.Box.Y, "though the drawing reaches past it");
    });

    [DataTestMethod]
    [DataRow(false, DisplayName = "may not overlap")]
    [DataRow(true, DisplayName = "may overlap")]
    public void ADrawingThatMayNotOverlapAnother_IsMovedDownPastIt_OneThatMayStaysWhereItSays(bool mayOverlap) => UiThread.Run(() =>
    {
        var first = Floating($"<wp:posOffset>{Inch}</wp:posOffset>", "<wp:wrapSquare wrapText=\"bothSides\"/>");
        var second = Floating($"<wp:posOffset>{Inch}</wp:posOffset>", "<wp:wrapSquare wrapText=\"bothSides\"/>")
            .Replace("allowOverlap=\"1\"", $"allowOverlap=\"{(mayOverlap ? 1 : 0)}\"", StringComparison.Ordinal)
            .Replace("relativeHeight=\"1\"", "relativeHeight=\"2\"", StringComparison.Ordinal);
        var (drawings, _) = LaidAll(Body($"<w:p>{first}<w:r><w:t>one</w:t></w:r></w:p><w:p>{second}<w:r><w:t>two</w:t></w:r></w:p><w:p><w:r><w:t>{Long}</w:t></w:r></w:p>"));

        var (upper, lower) = drawings[0].Y <= drawings[1].Y ? (drawings[0], drawings[1]) : (drawings[1], drawings[0]);
        if (mayOverlap) Assert.IsTrue(lower.Y < upper.Bottom, "the two overlap, as they say they may");
        else Assert.IsTrue(lower.Y >= upper.Bottom - 0.5, $"the second stands under the first: {lower.Y} against {upper.Bottom}");
    });

    [TestMethod]
    public void TabsReachingPastADrawingInTheMiddle_GoOnBesideItsOtherSide_BeforeTheLineBreaks() => UiThread.Run(() =>
    {
        var floating = Floating("<wp:align>center</wp:align>", "<wp:wrapSquare wrapText=\"bothSides\"/>", width: Inch);
        var tabs = string.Concat(Enumerable.Repeat("<w:tab/>", 10));
        var (drawings, words) = LaidAll(Body($"<w:p>{floating}<w:r>{tabs}<w:t>end</w:t></w:r></w:p>"));

        var end = words.First(word => word.Words == "end");
        Assert.IsTrue(end.Box.Y < drawings[0].Bottom && end.Box.X >= drawings[0].Right, $"the tabs carry on past the drawing, on the line beside it: {end.Box}");
    });
}
