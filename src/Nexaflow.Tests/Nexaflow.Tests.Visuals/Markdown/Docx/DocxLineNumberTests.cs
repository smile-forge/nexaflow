using System.Linq;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>A section that numbers its lines draws their numbers beside them, as Word does: every so many, left of the text, on each line's baseline.</summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxLineNumberTests
{
    [TestMethod]
    public void ASectionNumberingEverySecondLine_DrawsTheirNumbersLeftOfThem_LeavingOutAParagraphThatSaysSo() => UiThread.Run(() =>
    {
        var body = string.Concat(Enumerable.Range(1, 4).Select(at => $"<w:p><w:r><w:t>Line{at}</w:t></w:r></w:p>"))
                   + "<w:p><w:pPr><w:suppressLineNumbers/></w:pPr><w:r><w:t>Uncounted</w:t></w:r></w:p>"
                   + "<w:p><w:r><w:t>Line5</w:t></w:r></w:p><w:p><w:r><w:t>Line6</w:t></w:r></w:p>"
                   + "<w:sectPr><w:lnNumType w:countBy=\"2\"/></w:sectPr>";
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                      + "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" + body + "</w:body></w:document>";
        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 800, true);

        var drawn = laid.Tree.Root.SelfAndDescendants()
                        .SelectMany(piece => piece.Marks.ToArray().OfType<TextMark>().Select(mark => (mark.Glyphs.Text, Left: piece.Bounds.Left + mark.At.X, Top: piece.Bounds.Top + mark.At.Y)))
                        .ToList();
        var numbers = drawn.Where(text => text.Text.All(char.IsDigit)).ToList();
        var words = drawn.Where(text => text.Text.StartsWith("Line", System.StringComparison.Ordinal)).ToList();

        CollectionAssert.AreEqual(new[] { "2", "4", "6" }, numbers.Select(number => number.Text).ToArray(),
            "every second line counted is numbered; the paragraph left out is not counted");
        Assert.IsTrue(numbers.All(number => number.Left < words.Min(word => word.Left)), "the numbers stand left of the text");

        var second = words.Single(word => word.Text == "Line2");
        Assert.AreEqual(second.Top, numbers[0].Top, 3, "a number stands on its line");
    });
}
