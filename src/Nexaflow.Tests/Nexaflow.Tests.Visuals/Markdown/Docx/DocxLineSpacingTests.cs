using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>A line spaced as a multiple gains that multiple of its words' height, as Word spaces it — a picture on it is as tall as it is.</summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxLineSpacingTests
{
    private const string Spaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" "
        + "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" "
        + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
        + "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\"";

    [TestMethod]
    public void ALineDoubleSpaced_WithAShapeTallerThanItsWords_GainsItsWordsHeight_NotTheShapes() => UiThread.Run(() =>
    {
        var single = After("240");
        var spaced = After("480");

        Assert.IsTrue(spaced - single is > 5 and < 40,
            $"double spacing adds a line of words ({spaced - single:0.#} pixels), not the inch-tall shape over again");
    });

    /// <summary>Where the paragraph after one holding an inch-tall shape on its line, spaced <paramref name="line"/> as a multiple, starts.</summary>
    private static double After(string line)
    {
        var shape = "<w:drawing><wp:inline><wp:extent cx=\"914400\" cy=\"914400\"/><wp:docPr id=\"1\" name=\"Box\"/>"
                    + "<a:graphic><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\">"
                    + "<wps:wsp><wps:spPr><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></wps:spPr><wps:bodyPr/></wps:wsp>"
                    + "</a:graphicData></a:graphic></wp:inline></w:drawing>";
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                      + $"<w:document {Spaces}><w:body>"
                      + $"<w:p><w:pPr><w:spacing w:before=\"0\" w:after=\"0\" w:line=\"{line}\" w:lineRule=\"auto\"/></w:pPr><w:r>{shape}</w:r></w:p>"
                      + "<w:p><w:r><w:t>After</w:t></w:r></w:p></w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 800, true);
        return laid.Tree.Root.SelfAndDescendants().Single(piece => piece.Words?.Glyphs.Text.Contains("After") == true).Bounds.Top;
    }
}
