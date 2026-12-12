using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Odt;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// An OpenDocument's paragraphs hyphenated as a word processor hyphenates them: a word that does not fit broken where its language's patterns
/// break it, a hyphen drawn at the line's end; none where the document does not hyphenate; a soft hyphen broken at whatever it says; and
/// no more lines in a row ending hyphenated than the paragraph allows.
/// </summary>
[TestClass]
[CoversNode("hyphenation")]
public class OdtHyphenationTests
{
    private const string Head =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" "
        + "xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" "
        + "xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\" office:version=\"1.3\">";

    /// <summary>A paragraph four centimetres wide, hyphenated as <paramref name="hyphenation"/> says, of <paramref name="words"/>.</summary>
    private static string Narrow(string words, string hyphenation, string paragraph = "") =>
        OdtTexts.Styles + "\n" + Head + "<office:automatic-styles><style:style style:name=\"P1\" style:family=\"paragraph\">"
        + $"<style:paragraph-properties fo:margin-left=\"0cm\" fo:margin-right=\"13cm\" {paragraph}/>"
        + $"<style:text-properties fo:language=\"en\" fo:country=\"US\" {hyphenation}/></style:style></office:automatic-styles>"
        + $"<office:body><office:text><text:p text:style-name=\"P1\">{words}</text:p></office:text></office:body></office:document-content>";

    private static List<LayoutPiece> Lines(string source) =>
        [.. Laying.Lay(OdtParser.Language, source, 900, AvaloniaStyles.Light).Root.SelfAndDescendants().Where(piece => piece.Kind == OdtPieceKinds.Line)];

    /// <summary>Each line's words as drawn, the hyphen ending it included — a soft hyphen, which draws nothing, left out.</summary>
    private static List<string> Said(string source) =>
        [.. Lines(source).Select(line => string.Concat(line.SelfAndDescendants().SelectMany(piece => piece.Marks.ToArray()).OfType<TextMark>().Select(mark => mark.Glyphs.Text)).Replace("\u00AD", string.Empty, StringComparison.Ordinal).Trim())];

    private const string Long = "Hyphenation hyphenation hyphenation hyphenation hyphenation hyphenation hyphenation hyphenation.";

    [TestMethod]
    public void AWordThatDoesNotFit_BreaksWhereItsLanguageBreaksIt_AHyphenEndingTheLine()
    {
        var lines = Said(Narrow(Long, "fo:hyphenate=\"true\""));

        Assert.IsTrue(lines.Any(line => line.EndsWith('-')), "some line ends hyphenated: " + string.Join(" | ", lines));
        foreach (var line in lines.Where(line => line.EndsWith('-')))
            StringAssert.Matches(line, new System.Text.RegularExpressions.Regex("(hy|hyphen)-$", System.Text.RegularExpressions.RegexOptions.IgnoreCase),
                                 "broken only where English hyphenates the word");
    }

    [TestMethod]
    public void AParagraphNotHyphenated_BreaksBetweenWordsAlone()
    {
        var lines = Said(Narrow(Long, "fo:hyphenate=\"false\""));

        Assert.IsFalse(lines.Any(line => line.EndsWith('-')), string.Join(" | ", lines));
    }

    [TestMethod]
    public void ASoftHyphen_BreaksTheWordThere_HyphenatedOrNot()
    {
        var lines = Said(Narrow("Words before a long su­perlongwordthatcannotfit here.", "fo:hyphenate=\"false\""));

        Assert.IsTrue(lines.Any(line => line.EndsWith("su-", StringComparison.Ordinal)), string.Join(" | ", lines));
    }

    [TestMethod]
    public void NoMoreLinesInARowEndHyphenated_ThanTheParagraphAllows()
    {
        var lines = Said(Narrow(Long, "fo:hyphenate=\"true\"", "fo:hyphenation-ladder-count=\"1\""));

        for (var at = 1; at < lines.Count; at++)
            Assert.IsFalse(lines[at - 1].EndsWith('-') && lines[at].EndsWith('-'), "two lines in a row hyphenated: " + string.Join(" | ", lines));
    }
}
