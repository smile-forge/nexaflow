using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A text box is drawn with its words wherever the document writes it — Word writes each of its shapes and text boxes as a choice between
/// DrawingML and VML (<c>mc:AlternateContent</c>), and what the branch taken holds is drawn, the other passed over.
/// </summary>
[TestClass]
[CoversNode("docx-drawings")]
public class DocxTextBoxTests
{
    private const string Spaces =
        "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" "
        + "xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" "
        + "xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" "
        + "xmlns:wps=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\" "
        + "xmlns:mc=\"http://schemas.openxmlformats.org/markup-compatibility/2006\" "
        + "xmlns:v=\"urn:schemas-microsoft-com:vml\"";

    [TestMethod]
    public void ATextBoxWrittenInAChoice_DrawsTheWordsOfTheBranchTaken() => UiThread.Run(() =>
    {
        var floating = "<wp:anchor behindDoc=\"0\" relativeHeight=\"1\" allowOverlap=\"1\" layoutInCell=\"1\">"
                       + "<wp:positionH relativeFrom=\"column\"><wp:posOffset>0</wp:posOffset></wp:positionH>"
                       + "<wp:positionV relativeFrom=\"paragraph\"><wp:posOffset>0</wp:posOffset></wp:positionV>"
                       + "<wp:extent cx=\"1828800\" cy=\"914400\"/><wp:wrapNone/><wp:docPr id=\"1\" name=\"Text Box 1\"/>"
                       + "<a:graphic><a:graphicData uri=\"http://schemas.microsoft.com/office/word/2010/wordprocessingShape\">"
                       + "<wps:wsp><wps:spPr><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></wps:spPr>"
                       + "<wps:txbx><w:txbxContent><w:p><w:r><w:t>Floating</w:t></w:r></w:p></w:txbxContent></wps:txbx><wps:bodyPr/></wps:wsp>"
                       + "</a:graphicData></a:graphic></wp:anchor>";

        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                      + $"<w:document {Spaces}><w:body>"
                      + "<w:p><w:r><mc:AlternateContent><mc:Choice Requires=\"wps\"><w:drawing>" + floating + "</w:drawing></mc:Choice>"
                      + "<mc:Fallback><w:pict><v:rect><v:textbox><w:txbxContent><w:p><w:r><w:t>Passed</w:t></w:r></w:p></w:txbxContent></v:textbox></v:rect></w:pict></mc:Fallback>"
                      + "</mc:AlternateContent></w:r></w:p>"
                      + "<w:p><w:r><w:t>After</w:t></w:r></w:p>"
                      + "</w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 800, true);
        var words = string.Join(' ', laid.Tree.Root.SelfAndDescendants().Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text));

        StringAssert.Contains(words, "Floating", "the text box the branch taken holds is drawn, with its words");
        Assert.IsFalse(words.Contains("Passed", System.StringComparison.Ordinal), "the branch passed over is not drawn");
        StringAssert.Contains(words, "After");
    });
}
