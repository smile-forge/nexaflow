using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>Words with their reading over them (<c>w:ruby</c>) draw both: the base on its line, the reading raised over it and set across it.</summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxRubyTests
{
    private const string Tokyo = "東京都庁";
    private const string Reading = "とうきょう";

    [TestMethod]
    public void ARuby_DrawsItsBaseOnTheLine_AndItsReadingSpreadOverIt() => UiThread.Run(() =>
    {
        var ruby = "<w:r><w:ruby><w:rubyPr><w:rubyAlign w:val=\"distributeSpace\"/><w:hps w:val=\"11\"/><w:hpsRaise w:val=\"20\"/>"
                   + "<w:hpsBaseText w:val=\"22\"/></w:rubyPr>"
                   + $"<w:rt><w:r><w:rPr><w:sz w:val=\"11\"/></w:rPr><w:t>{Reading}</w:t></w:r></w:rt>"
                   + $"<w:rubyBase><w:r><w:rPr><w:sz w:val=\"22\"/></w:rPr><w:t>{Tokyo}</w:t></w:r></w:rubyBase></w:ruby></w:r>";
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                      + "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>"
                      + $"<w:p>{ruby}</w:p></w:body></w:document>";
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 800, true);

        var words = laid.Tree.Root.SelfAndDescendants().Where(piece => piece.Words is not null).ToList();
        var based = words.Single(piece => piece.Words!.Glyphs.Text == Tokyo);
        var read = words.Where(piece => Reading.Contains(piece.Words!.Glyphs.Text, System.StringComparison.Ordinal)).ToList();

        Assert.AreEqual(Reading, string.Concat(read.Select(piece => piece.Words!.Glyphs.Text)), "every letter of the reading is drawn, in order");
        Assert.IsTrue(read.All(piece => piece.Bounds.Bottom <= based.Bounds.Top + (based.Bounds.Height / 3)), "the reading stands over its base");
        Assert.IsTrue(read[0].Bounds.Left > based.Bounds.Left && read[^1].Bounds.Right < based.Bounds.Right,
            "spread across the wider base, half a gap in from either end");
        Assert.IsTrue(read[^1].Bounds.Left - read[0].Bounds.Left > based.Bounds.Width / 2, "and spread, not bunched in the middle");
    });
}
