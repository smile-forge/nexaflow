using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Docx;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A family no face on the machine answers to is drawn in the face Word stands in for it, as Word's own pages show: another name the
/// font table gives it, the family a PostScript or Acrobat style leaves when it is cut, Word's own list, and otherwise Cambria for a
/// roman face or one the table does not list, Calibri for any other.
/// </summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxStandInsTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    private const string Words = "Hamburgefonstiv Quixote Wavy";

    /// <summary>How wide <see cref="Words"/> is set in each of <paramref name="families"/>, a paragraph each, beside <paramref name="table"/> as the font table.</summary>
    private static double[] Widths(string table, params string[] families)
    {
        const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var paragraphs = string.Concat(families.Select(family =>
            $"<w:p><w:r><w:rPr><w:rFonts w:ascii=\"{family}\" w:hAnsi=\"{family}\"/><w:sz w:val=\"28\"/></w:rPr><w:t xml:space=\"preserve\">{Words}</w:t></w:r></w:p>"));
        var package = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
            + $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{Relationships}/fontTable\" Target=\"fontTable.xml\"/></Relationships>"
            + DocxPackageText.Header("/word/fontTable.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:fonts xmlns:w=\"{W}\">{table}</w:fonts>"
            + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:document xmlns:w=\"{W}\"><w:body>{paragraphs}"
            + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
        return [.. page.SelfAndDescendants()
            .Where(piece => piece.Kind == DocxPieceKinds.Words && piece.Words!.Glyphs.Text.Trim().Length > 0)
            .GroupBy(piece => Math.Round(piece.Bounds.Y))
            .OrderBy(line => line.Key)
            .Select(line => line.Sum(piece => piece.Words!.Glyphs.Width))];
    }

    [TestMethod]
    public void AFamilyWordListsOrAPostScriptName_IsDrawnInTheFaceWordStandsInForIt() => UiThread.Run(() =>
    {
        foreach (var missing in new[] { "Helvetica", "Times", "Courier" })
            if (AvaloniaMedium.OnThisThread.Holds(missing)) Assert.Inconclusive($"{missing} is installed here, so Word would draw it in itself");

        var widths = Widths("", "Arial", "Helvetica", "Helvetica-Oblique", "Arial,Bold", "ArialMT", "Times New Roman", "Times", "Times-Roman", "Courier New", "Courier");

        Assert.AreEqual(widths[0], widths[1], 1e-6, "Helvetica stands in as Arial");
        Assert.AreEqual(widths[0], widths[2], 1e-6, "a PostScript style is cut from the family it names");
        Assert.AreEqual(widths[0], widths[3], 1e-6, "an Acrobat style is cut from the family it names");
        Assert.AreEqual(widths[0], widths[4], 1e-6, "a face's PostScript name is the family it is a face of");
        Assert.AreEqual(widths[5], widths[6], 1e-6, "Times stands in as Times New Roman");
        Assert.AreEqual(widths[5], widths[7], 1e-6, "Times-Roman is Times, cut");
        Assert.AreEqual(widths[8], widths[9], 1e-6, "Courier stands in as Courier New");
        Assert.AreNotEqual(widths[0], widths[5], 1e-3, "the faces themselves set the words apart");
    });

    [TestMethod]
    public void AFamilyNoneKnows_IsDrawnInItsOtherName_OrCambriaOrCalibriByItsKind() => UiThread.Run(() =>
    {
        const string Table =
            "<w:font w:name=\"Nexaflow Absent Roman\"><w:family w:val=\"roman\"/></w:font>"
            + "<w:font w:name=\"Nexaflow Absent Swiss\"><w:family w:val=\"swiss\"/></w:font>"
            + "<w:font w:name=\"Nexaflow Absent Modern\"><w:family w:val=\"modern\"/><w:pitch w:val=\"fixed\"/></w:font>"
            + "<w:font w:name=\"Nexaflow Absent Other\"><w:altName w:val=\"Georgia\"/><w:family w:val=\"swiss\"/></w:font>";

        var widths = Widths(Table, "Cambria", "Calibri", "Georgia",
                            "Nexaflow Absent Roman", "Nexaflow Absent Unlisted", "Nexaflow Absent Swiss", "Nexaflow Absent Modern", "Nexaflow Absent Other");

        Assert.AreEqual(widths[0], widths[3], 1e-6, "a roman face stands in as Cambria");
        Assert.AreEqual(widths[0], widths[4], 1e-6, "a face the table does not list stands in as Cambria");
        Assert.AreEqual(widths[1], widths[5], 1e-6, "a swiss face stands in as Calibri");
        Assert.AreEqual(widths[1], widths[6], 1e-6, "so does a fixed-pitch modern one");
        Assert.AreEqual(widths[2], widths[7], 1e-6, "the other name the table gives it, where a face answers to that");
    });
}

