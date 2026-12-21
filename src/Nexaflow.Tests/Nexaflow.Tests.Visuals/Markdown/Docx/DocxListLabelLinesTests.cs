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
/// How tall a list's lines are, as Word's pages measure them: a label taller than the text raises its line by how far it reaches above the
/// baseline, but how far it hangs below is never counted — the line is as deep as its text.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("docx-pages")]
public class DocxListLabelLinesTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private const int Items = 10;

    /// <summary>
    /// Ten list items in Calibri, eleven points, their label an "o" in <paramref name="labelFont"/> at <paramref name="labelSize"/> half
    /// points: how far apart their lines stand.
    /// </summary>
    private static double Pitch(string labelFont, int labelSize)
    {
        var numbering = $"<w:numbering xmlns:w=\"{W}\"><w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"bullet\"/>"
            + $"<w:lvlText w:val=\"o\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"720\" w:hanging=\"360\"/></w:pPr><w:rPr><w:rFonts w:ascii=\"{labelFont}\" w:hAnsi=\"{labelFont}\"/>"
            + $"<w:sz w:val=\"{labelSize}\"/></w:rPr></w:lvl></w:abstractNum><w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num></w:numbering>";
        var item = "<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr><w:spacing w:after=\"0\" w:line=\"240\" w:lineRule=\"auto\"/></w:pPr>"
                   + "<w:r><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\"/><w:sz w:val=\"22\"/></w:rPr><w:t>HHHH</w:t></w:r></w:p>";
        var package = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
            + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering\" Target=\"numbering.xml\"/></Relationships>"
            + DocxPackageText.Header("/word/numbering.xml", DocxPartBytes.Utf8, first: false) + numbering
            + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:document xmlns:w=\"{W}\"><w:body>{string.Concat(Enumerable.Repeat(item, Items))}</w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
        var lines = page.SelfAndDescendants().Where(piece => piece.Words?.Glyphs.Text == "HHHH").Select(piece => piece.Bounds.Y).ToList();
        Assert.AreEqual(Items, lines.Count, "every item laid");

        // Each line stands on a whole pixel, as Word's do: the pitch is read across them all, so a pixel's rounding is spread thin.
        return (lines[^1] - lines[0]) / (Items - 1);
    }

    /// <summary>How far a face set at <paramref name="size"/> half points reaches above its baseline, and how far below.</summary>
    private static (double Above, double Below) Reach(string family, int size)
    {
        var medium = AvaloniaMedium.OnThisThread;
        var space = medium.Shape(" ", medium.Face(family), size * 96 / 144.0, medium.Ink(new LayoutColor(255, 0, 0, 0)));
        return (space.Baseline, space.Height - space.Baseline);
    }

    [TestMethod]
    public void ALabelTallerThanItsText_RaisesTheLineByItsReachAboveIt_ButNotBelow() => UiThread.Run(() =>
    {
        // Courier New at twice the text's size reaches far above Calibri, and hangs far below it too.
        var label = Reach("Courier New", 44);
        var text = Reach("Calibri", 22);

        Assert.AreEqual(label.Above + text.Below, Pitch("Courier New", 44), 0.25, "as high as the label reaches, as deep as the text hangs");
    });

    [TestMethod]
    public void ALabelHangingFurtherBelowThanItsText_LeavesTheLineAsDeepAsTheText() => UiThread.Run(() =>
    {
        // Courier New at the text's size hangs further below than Calibri, and reaches less far above.
        var text = Reach("Calibri", 22);

        Assert.AreEqual(text.Above + text.Below, Pitch("Courier New", 22), 0.25, "the line as tall as the text alone");
    });

    [TestMethod]
    public void ALabel_LooksAsItsParagraphsMarkDoes_WithItsLevelsLookLaidOverIt() => UiThread.Run(() =>
    {
        // The mark in Verdana, bold, eleven points; the level saying only fourteen points.
        var numbering = $"<w:numbering xmlns:w=\"{W}\"><w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/>"
            + "<w:lvlText w:val=\"%1.\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"720\" w:hanging=\"720\"/></w:pPr><w:rPr><w:sz w:val=\"28\"/></w:rPr></w:lvl></w:abstractNum>"
            + "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num></w:numbering>";
        var mark = "<w:rPr><w:rFonts w:ascii=\"Verdana\" w:hAnsi=\"Verdana\"/><w:b/><w:sz w:val=\"22\"/></w:rPr>";
        var item = $"<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr>{mark}</w:pPr><w:r>{mark}<w:t>Opening</w:t></w:r></w:p>";
        var package = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
            + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering\" Target=\"numbering.xml\"/></Relationships>"
            + DocxPackageText.Header("/word/numbering.xml", DocxPartBytes.Utf8, first: false) + numbering
            + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:document xmlns:w=\"{W}\"><w:body>{item}</w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var label = laid.Tree.Root.SelfAndDescendants().SelectMany(piece => piece.Marks.ToArray()).OfType<TextMark>().Single(mark => mark.Glyphs.Text.Trim() == "1.").Glyphs;

        var medium = AvaloniaMedium.OnThisThread;
        var expected = medium.Shape("1.", medium.Face("Verdana", 700), 28 * 96 / 144.0, medium.Ink(new LayoutColor(255, 0, 0, 0)));
        Assert.AreEqual(expected.Width, label.Width, 0.1, "set in the mark's Verdana, bold, at the level's fourteen points");
        Assert.AreEqual(expected.Height, label.Height, 0.1);
    });

    [TestMethod]
    public void ALabel_IsHighlightedAsItsParagraphsMarkIs() => UiThread.Run(() =>
    {
        var numbering = $"<w:numbering xmlns:w=\"{W}\"><w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/>"
            + "<w:lvlText w:val=\"%1.\"/><w:lvlJc w:val=\"left\"/><w:pPr><w:ind w:left=\"720\" w:hanging=\"360\"/></w:pPr></w:lvl></w:abstractNum>"
            + "<w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num></w:numbering>";
        var item = "<w:p><w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr><w:rPr><w:highlight w:val=\"yellow\"/></w:rPr></w:pPr>"
                   + "<w:r><w:t>Item</w:t></w:r></w:p>";
        var package = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
            + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering\" Target=\"numbering.xml\"/></Relationships>"
            + DocxPackageText.Header("/word/numbering.xml", DocxPartBytes.Utf8, first: false) + numbering
            + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:document xmlns:w=\"{W}\"><w:body>{item}</w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var label = laid.Tree.Root.SelfAndDescendants().Single(piece => piece.Kind == DocxPieceKinds.Label);
        Assert.IsTrue(label.Marks.ToArray().OfType<WashMark>().Any(), "the mark's highlight drawn behind the label");
    });
}
