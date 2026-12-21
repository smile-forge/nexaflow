using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// A document whose markup says what the schema does not allow is set as Word sets it: a run sized nought set at the smallest size Word allows, a
/// stretch of nought not applied — so the document is laid as a document, its words drawn, and nothing of it shown as written.
/// </summary>
[TestClass]
[CoversNode("docx-reading")]
public class DocxOutOfRangeTests
{
    private const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    [TestMethod]
    public void ARunSizedNoughtAndStretchedNought_IsSetAsWordSetsIt_AndTheDocumentLaid() => UiThread.Run(() =>
    {
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                      + $"<w:document {W}><w:body>"
                      + "<w:p><w:r><w:t>Before</w:t></w:r></w:p>"
                      + "<w:p><w:r><w:rPr><w:w w:val=\"0\"/><w:sz w:val=\"0\"/><w:szCs w:val=\"0\"/></w:rPr><w:t>Nought</w:t></w:r></w:p>"
                      + "<w:p><w:r><w:t>After</w:t></w:r></w:p>"
                      + "</w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 800, true);
        var words = string.Join(' ', laid.Tree.Root.SelfAndDescendants().Where(piece => piece.Words is not null).Select(piece => piece.Words!.Glyphs.Text));

        Assert.AreEqual(0, laid.Trouble.Count, "nothing of it shown as written: " + string.Join("; ", laid.Trouble.Select(trouble => trouble.Message)));
        foreach (var word in (string[])["Before", "Nought", "After"]) StringAssert.Contains(words, word, "every paragraph drawn as a paragraph");
    });
}
