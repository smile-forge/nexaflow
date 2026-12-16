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
/// Where a Word paragraph's lines break: between words, as Word breaks them — never inside a word only because it is written as two runs,
/// and after a hyphen however the word is written.
/// </summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxLineBreakTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>A paragraph of <paramref name="lead"/> short words and then <paramref name="runs"/>, each its own run.</summary>
    private static List<LayoutPiece> Laid(int lead, params string[] runs)
    {
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
            + $"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:t xml:space=\"preserve\">{string.Concat(Enumerable.Repeat("word ", lead))}</w:t></w:r>"
            + string.Concat(runs.Select(run => $"<w:r><w:t xml:space=\"preserve\">{run}</w:t></w:r>"))
            + "<w:r><w:t xml:space=\"preserve\"> end</w:t></w:r></w:p></w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
        return [.. page.SelfAndDescendants().Where(piece => piece.Words is { } words && words.Glyphs.Text.Trim().Length > 0)];
    }

    private static LayoutPiece Run(List<LayoutPiece> pieces, string text) => pieces.Single(piece => piece.Words!.Glyphs.Text.Trim() == text);

    [TestMethod]
    public void AWordWrittenAsTwoRuns_GoesToTheNextLineWhole_WhereverTheLineEnds() => UiThread.Run(() =>
    {
        for (var lead = 1; lead <= 30; lead++)
        {
            var pieces = Laid(lead, " Ka", "pacitetsproblemen");
            Assert.AreEqual(Run(pieces, "Ka").Bounds.Y, Run(pieces, "pacitetsproblemen").Bounds.Y, 0.5, $"after {lead} words, both halves on one line");
        }
    });

    [TestMethod]
    public void AWordWrittenAsTwoRuns_MayBreakAfterItsHyphen() => UiThread.Run(() =>
    {
        var broken = Enumerable.Range(1, 30).Select(lead => Laid(lead, " well-", "knownknownknown"))
                               .Count(pieces => Run(pieces, "well-").Bounds.Y < Run(pieces, "knownknownknown").Bounds.Y - 0.5);
        Assert.IsTrue(broken > 0, "somewhere the line ends after the hyphen");
    });

    [TestMethod]
    public void AWordWiderThanItsLine_IsCutWhereTheLineIsFull_HoweverManyRunsItIsWrittenIn() => UiThread.Run(() =>
    {
        var numbers = Enumerable.Range(0, 21).Select(number => number.ToString("000")).ToArray();

        static List<string> Lines(IEnumerable<string> runs)
        {
            var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                + $"<w:document xmlns:w=\"{W}\"><w:body><w:p>"
                + string.Concat(runs.Select(run => $"<w:r><w:rPr><w:sz w:val=\"144\"/></w:rPr><w:t>{run}</w:t></w:r>"))
                + "</w:p></w:body></w:document>";

            var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
            var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
            return [.. page.SelfAndDescendants().Where(piece => piece.Words is { } words && words.Glyphs.Text.Length > 0)
                           .GroupBy(piece => Math.Round(piece.Bounds.Y)).OrderBy(line => line.Key)
                           .Select(line => string.Concat(line.OrderBy(piece => piece.Bounds.X).Select(piece => piece.Words!.Glyphs.Text)))];
        }

        var whole = Lines([string.Concat(numbers)]);
        Assert.IsTrue(whole.Count > 1, "the digits run past one line");
        CollectionAssert.AreEqual(whole, Lines(numbers), "the same cuts, run by run");
    });
}
