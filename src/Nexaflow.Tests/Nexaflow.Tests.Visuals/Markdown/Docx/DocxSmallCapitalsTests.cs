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
/// A run in small capitals, as Word sets it: a letter written in capitals drawn as it is, one written in lower case drawn as a capital
/// four fifths as large to the half point, on the same baseline, the word still whole on its line.
/// </summary>
[TestClass]
[CoversNode("docx-pages")]
public class DocxSmallCapitalsTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>A paragraph of one run in small capitals, fourteen points, saying <paramref name="said"/>: the pieces its words are drawn as.</summary>
    private static List<LayoutPiece> Laid(string said)
    {
        var package = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
            + $"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:r><w:rPr><w:smallCaps/><w:sz w:val=\"28\"/></w:rPr>"
            + $"<w:t xml:space=\"preserve\">{said}</w:t></w:r></w:p></w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
        return [.. page.SelfAndDescendants().Where(piece => piece.Words is { } words && words.Glyphs.Text.Trim().Length > 0)];
    }

    [TestMethod]
    public void LettersWrittenInLowerCase_AreDrawnAsCapitalsFourFifthsAsLarge_OnTheSameBaseline() => UiThread.Run(() =>
    {
        var pieces = Laid("Paragraph");

        var capital = pieces.Single(piece => piece.Words!.Glyphs.Text == "P");
        var small = pieces.Single(piece => piece.Words!.Glyphs.Text == "ARAGRAPH");
        Assert.AreEqual(11.0 / 14, small.Words!.Glyphs.Height / capital.Words!.Glyphs.Height, 0.02,
                        "fourteen points' lower-case letters drawn as capitals at eleven: four fifths of the size, to the half point");
        Assert.AreEqual(capital.Bounds.Y + capital.Words.Glyphs.Baseline, small.Bounds.Y + small.Words.Glyphs.Baseline, 0.5, "on the one baseline");
        Assert.AreEqual(capital.Bounds.Right, small.Bounds.X, 0.5, "the word set whole, the small capitals straight after the capital");
    });
}
