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
/// A paragraph set in a frame stands where its frame says, apart from the text round it, as Word sets it: against the page, its margins or the
/// text, as wide as it says or as its words come to, the text round it kept off it beside it or above and below it — paragraphs framed alike in
/// one frame, a drop cap beside the first lines of the paragraph after it, and a page number framed in the footer where it says.
/// </summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxFramesTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>Twentieths of a point in an inch, as a frame is measured.</summary>
    private const int Inch = 1440;

    private static readonly string Long = string.Join(' ', Enumerable.Range(1, 260).Select(word => $"w{word}"));

    /// <summary>A section of Letter paper with inch margins, so where a frame stands can be told from the page.</summary>
    private const string Section = "<w:sectPr><w:pgSz w:w=\"12240\" w:h=\"15840\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"720\" w:footer=\"720\" w:gutter=\"0\"/></w:sectPr>";

    private static string Paragraph(string words, string? frame = null, string run = "") =>
        $"<w:p>{(frame is null ? string.Empty : $"<w:pPr>{frame}</w:pPr>")}<w:r>{run}<w:t xml:space=\"preserve\">{words}</w:t></w:r></w:p>";

    private static string Document(params string[] paragraphs) =>
        DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
        + $"<w:document xmlns:w=\"{W}\"><w:body>{string.Concat(paragraphs)}{Section}</w:body></w:document>";

    /// <summary>The first page's words, each stretch where it stands from the page's corner, in device-independent pixels.</summary>
    private static List<(string Words, LayoutRect Box)> Laid(string package)
    {
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
        return [.. page.SelfAndDescendants().Where(piece => piece.Words is { } words && words.Glyphs.Text.Trim().Length > 0)
                   .Select(piece => (piece.Words!.Glyphs.Text.Trim(), new LayoutRect(piece.Bounds.X - page.Bounds.X, piece.Bounds.Y - page.Bounds.Y, piece.Bounds.Width, piece.Bounds.Height)))];
    }

    private static double Dip(double twips) => DocxUnits.Dip(twips / 20);

    private static (string Words, LayoutRect Box) Word(List<(string Words, LayoutRect Box)> words, string starting) =>
        words.First(word => word.Words.StartsWith(starting, StringComparison.Ordinal));

    [TestMethod]
    public void AParagraphFramedAgainstThePage_StandsWhereItsFrameSays_AndTheTextGoesRoundIt() => UiThread.Run(() =>
    {
        var frame = $"<w:framePr w:w=\"{Inch * 2}\" w:hSpace=\"180\" w:wrap=\"around\" w:hAnchor=\"page\" w:vAnchor=\"page\" w:x=\"{Inch * 4}\" w:y=\"{Inch * 2}\"/>";
        var words = Laid(Document(Paragraph(Long[..60]), Paragraph("framed words set apart", frame), Paragraph(Long)));

        var framed = Word(words, "framed");
        Assert.AreEqual(Dip(Inch * 4), framed.Box.X, 1, "across the page where it says");
        Assert.IsTrue(framed.Box.Y >= Dip(Inch * 2) - 1 && framed.Box.Y < Dip(Inch * 2) + 30, $"down the page where it says: {framed.Box.Y}");

        var box = new LayoutRect(Dip(Inch * 4) - Dip(180), Dip(Inch * 2), Dip(Inch * 2) + (2 * Dip(180)), framed.Box.Bottom - Dip(Inch * 2));
        var over = words.Where(word => !word.Words.StartsWith("framed", StringComparison.Ordinal) && word.Box.Right > box.X + 0.5 && word.Box.X < box.Right - 0.5
                                       && word.Box.Bottom > box.Y + 0.5 && word.Box.Y < box.Bottom - 0.5).ToList();
        Assert.AreEqual(0, over.Count, "the text round it is kept off it and the space it keeps: " + string.Join(", ", over.Select(word => word.Words)));
        Assert.IsTrue(words.Exists(word => word.Box.Y < box.Bottom && word.Box.Bottom > box.Y && word.Box.X >= box.Right - 0.5), "and goes on beside it");
    });

    [TestMethod]
    public void ParagraphsFramedAlike_StandInOneFrame_OneUnderTheOther() => UiThread.Run(() =>
    {
        var frame = $"<w:framePr w:w=\"{Inch * 2}\" w:wrap=\"around\" w:hAnchor=\"page\" w:vAnchor=\"page\" w:x=\"{Inch * 5}\" w:y=\"{Inch * 3}\"/>";
        var words = Laid(Document(Paragraph("alpha first", frame), Paragraph("beta second", frame), Paragraph(Long)));

        var (first, second) = (Word(words, "alpha"), Word(words, "beta"));
        Assert.AreEqual(first.Box.X, second.Box.X, 0.5, "the same frame's left");
        Assert.IsTrue(second.Box.Y >= first.Box.Bottom - 0.5, "the second under the first");
    });

    [TestMethod]
    public void AFrameAnchoredToTheText_KeepingTextFromBesideIt_StandsWhereTheTextHasComeTo_AndTheTextGoesOnUnderIt() => UiThread.Run(() =>
    {
        var frame = $"<w:framePr w:w=\"{Inch * 2}\" w:wrap=\"notBeside\" w:hAnchor=\"text\" w:vAnchor=\"text\"/>";
        var words = Laid(Document(Paragraph("before"), Paragraph("framed", frame), Paragraph("after it all")));

        var (before, framed, after) = (Word(words, "before"), Word(words, "framed"), Word(words, "after"));
        Assert.IsTrue(framed.Box.Y >= before.Box.Bottom - 0.5, "where the text has come to");
        Assert.AreEqual(Dip(Inch), framed.Box.X, 1, "at the column's start");
        Assert.IsTrue(after.Box.Y >= framed.Box.Bottom - 0.5, "the text going on under it, none beside it");
    });

    [TestMethod]
    public void AFrameSayingNothingOfItsWidth_IsAsWideAsItsWords_AndTheTextGoesOnBesideIt() => UiThread.Run(() =>
    {
        var frame = "<w:framePr w:wrap=\"around\" w:hAnchor=\"margin\" w:vAnchor=\"margin\" w:x=\"0\" w:y=\"0\"/>";
        var words = Laid(Document(Paragraph("narrow", frame), Paragraph(Long)));

        var framed = Word(words, "narrow");
        var beside = words.Where(word => word.Box.Y < framed.Box.Bottom - 0.5 && word.Box.Bottom > framed.Box.Y + 0.5 && word.Words != "narrow").ToList();
        Assert.IsTrue(beside.Count > 0, "the text goes on beside it");
        Assert.IsTrue(beside.All(word => word.Box.X >= framed.Box.Right - 0.5), "past where its words end");
        Assert.IsTrue(beside.Min(word => word.Box.X) < framed.Box.Right + Dip(Inch), "no wider than its words");
    });

    [TestMethod]
    public void AFrameSayingNothingOfItsWidth_PlacedAgainstThePage_SetsItsLinesNoWiderThanTheColumn() => UiThread.Run(() =>
    {
        // An inch and a half from the page's edge, on a page whose column is six and a half inches wide.
        var frame = "<w:framePr w:wrap=\"auto\" w:hAnchor=\"page\" w:vAnchor=\"page\" w:x=\"2160\" w:y=\"2880\"/>";
        var words = Laid(Document(Paragraph(Long, frame)));

        var framed = words.Where(word => word.Words.StartsWith('w')).ToList();
        Assert.IsTrue(framed.Min(word => word.Box.X) >= Dip(2160) - 0.5, "where its frame says");
        Assert.IsTrue(framed.Max(word => word.Box.Right) <= Dip(2160) + Dip(6.5 * Inch) + 0.5, "its lines no wider than the column, not the page it is placed against");
        Assert.IsTrue(framed.Select(word => word.Box.Y).Distinct().Count() > 1, "broken onto lines");
    });

    [TestMethod]
    public void ADropCap_StandsBesideTheFirstLinesOfTheParagraphAfterIt_AsManyAsItSays() => UiThread.Run(() =>
    {
        var cap = "<w:framePr w:dropCap=\"drop\" w:lines=\"3\" w:wrap=\"around\" w:vAnchor=\"text\" w:hAnchor=\"text\"/>";
        var words = Laid(Document(Paragraph("D", cap, "<w:rPr><w:sz w:val=\"96\"/></w:rPr>"), Paragraph(Long)));

        var letter = words.First(word => word.Words == "D");
        var lines = words.Where(word => word.Words != "D").GroupBy(word => Math.Round(word.Box.Y)).OrderBy(line => line.Key).Select(line => line.Min(word => word.Box.X)).ToList();
        Assert.IsTrue(lines.Count > 4);
        for (var line = 0; line < 3; line++) Assert.IsTrue(lines[line] >= letter.Box.Right - 0.5, $"line {line + 1} starts past the letter");
        Assert.AreEqual(Dip(Inch), lines[3], 1, "the fourth starts where the column does");
        Assert.AreEqual(Dip(Inch), letter.Box.X, 1, "the letter at the column's start");
    });

    [TestMethod]
    public void ADropCapInTheMargin_StandsBeforeTheColumn_AndKeepsNothingOff() => UiThread.Run(() =>
    {
        var cap = "<w:framePr w:dropCap=\"margin\" w:lines=\"2\" w:wrap=\"around\" w:vAnchor=\"text\" w:hAnchor=\"page\"/>";
        var words = Laid(Document(Paragraph("M", cap, "<w:rPr><w:sz w:val=\"72\"/></w:rPr>"), Paragraph(Long)));

        var letter = words.First(word => word.Words == "M");
        Assert.IsTrue(letter.Box.Right <= Dip(Inch) + 0.5, "in the margin");
        Assert.IsTrue(words.Where(word => word.Words != "M").All(word => word.Box.X >= Dip(Inch) - 0.5), "every line starts where the column does");
        Assert.AreEqual(Dip(Inch), words.Where(word => word.Words != "M").Min(word => word.Box.X), 1);
    });

    [TestMethod]
    public void APageNumberFramedInTheFooter_StandsWhereItsFrameSays() => UiThread.Run(() =>
    {
        const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var frame = "<w:framePr w:wrap=\"around\" w:vAnchor=\"text\" w:hAnchor=\"margin\" w:xAlign=\"right\" w:y=\"1\"/>";
        var package = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
                      + $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{Relationships}/footer\" Target=\"footer1.xml\"/></Relationships>"
                      + DocxPackageText.Header("/word/footer1.xml", DocxPartBytes.Utf8, first: false)
                      + $"<w:ftr xmlns:w=\"{W}\">{Paragraph("pagenumber", frame)}{Paragraph("Footer words")}</w:ftr>"
                      + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
                      + $"<w:document xmlns:w=\"{W}\" xmlns:r=\"{Relationships}\"><w:body>{Paragraph("Body")}"
                      + Section.Replace("<w:pgSz", "<w:footerReference w:type=\"default\" r:id=\"rId1\"/><w:pgSz", StringComparison.Ordinal) + "</w:body></w:document>";

        var words = Laid(package);
        var number = Word(words, "pagenumber");
        var footer = Word(words, "Footer");
        Assert.AreEqual(Dip(12240 - Inch), number.Box.Right, 2, "against the right margin");
        Assert.AreEqual(Dip(Inch), footer.Box.X, 1, "the footer's own words where they stand");
        Assert.IsTrue(Math.Abs(number.Box.Y - footer.Box.Y) < 2, "on the line the footer's text starts on");
    });

    [TestMethod]
    public void AParagraphsFrame_IsLaidOverItsStylesSettingBySetting() => UiThread.Run(() =>
    {
        // The style says what the frame stands against; the paragraph says only where.
        var styles = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
                     + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                     + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>"
                     + DocxPackageText.Header("/word/styles.xml", DocxPartBytes.Utf8, first: false)
                     + $"<w:styles xmlns:w=\"{W}\"><w:style w:type=\"paragraph\" w:styleId=\"Margin\"><w:pPr><w:framePr w:wrap=\"around\" w:hAnchor=\"page\" w:vAnchor=\"page\"/></w:pPr></w:style></w:styles>";
        var framed = $"<w:p><w:pPr><w:pStyle w:val=\"Margin\"/><w:framePr w:w=\"{Inch * 2}\" w:x=\"{Inch * 5}\" w:y=\"{Inch * 4}\"/></w:pPr><w:r><w:t>framed</w:t></w:r></w:p>";
        var package = styles + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
                      + $"<w:document xmlns:w=\"{W}\"><w:body>{framed}{Paragraph("text")}{Section}</w:body></w:document>";

        var word = Word(Laid(package), "framed");
        Assert.AreEqual(Dip(Inch * 5), word.Box.X, 1, "across the page, as its style says it stands against");
        Assert.IsTrue(word.Box.Y >= Dip(Inch * 4) - 1 && word.Box.Y < Dip(Inch * 4) + 30, $"down the page: {word.Box.Y}");
    });

    [TestMethod]
    public void ATableAfterAFrame_IsMovedDownPastIt() => UiThread.Run(() =>
    {
        var frame = "<w:framePr w:wrap=\"around\"/>";
        var table = "<w:tbl><w:tblPr><w:tblW w:w=\"0\" w:type=\"auto\"/></w:tblPr><w:tblGrid><w:gridCol w:w=\"4000\"/></w:tblGrid><w:tr><w:tc><w:tcPr><w:tcW w:w=\"4000\" w:type=\"dxa\"/></w:tcPr>"
                    + Paragraph("cell") + "</w:tc></w:tr></w:tbl>";
        var words = Laid(Document(Paragraph("framed words", frame), Paragraph("more framed", frame), table, Paragraph("end")));

        Assert.IsTrue(Word(words, "cell").Box.Y >= Word(words, "more").Box.Bottom - 0.5, "the table stands under the frame, not over it");
    });

    [TestMethod]
    public void AFramedParagraphBreakingThePageBeforeIt_StandsOnTheNextPage() => UiThread.Run(() =>
    {
        var frame = "<w:pageBreakBefore/><w:framePr w:wrap=\"around\"/>";
        var words = Laid(Document(Paragraph("first page"), Paragraph("framed heading", frame), Paragraph("after")));

        Assert.IsFalse(words.Exists(word => word.Words.StartsWith("framed", StringComparison.Ordinal)), "not on the first page");
    });

    [TestMethod]
    public void AFrameSetInLineWithTheText_StandsWhereTheTextHasComeTo_WhateverItsOffset_AndTakesItsHeightAmongIt() => UiThread.Run(() =>
    {
        var frame = $"<w:framePr w:w=\"{Inch * 3}\" w:wrap=\"auto\" w:vAnchor=\"page\" w:hAnchor=\"text\" w:xAlign=\"left\" w:yAlign=\"inline\" w:y=\"{Inch * 5}\"/>";
        var words = Laid(Document(Paragraph("before"), Paragraph("inline one", frame), Paragraph("inline two", frame), Paragraph("after")));

        var (before, one, two, after) = (Word(words, "before"), Word(words, "inline one"), Word(words, "inline two"), Word(words, "after"));
        Assert.IsTrue(one.Box.Y >= before.Box.Bottom - 0.5 && one.Box.Y < before.Box.Bottom + 20, $"where the text has come to, not five inches down: {one.Box.Y}");
        Assert.IsTrue(after.Box.Y >= two.Box.Bottom - 0.5, "the text after it goes on under it");
    });
}
