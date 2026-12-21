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

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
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
    public void AWordHoldingASlash_GoesToTheNextLineWhole_AsWordKeepsIt() => UiThread.Run(() =>
    {
        for (var lead = 1; lead <= 30; lead++)
        {
            var pieces = Laid(lead, " input/", "outputoutput");
            Assert.AreEqual(Run(pieces, "input/").Bounds.Y, Run(pieces, "outputoutput").Bounds.Y, 0.5, $"after {lead} words, both sides of the slash on one line");
        }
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

            var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
            var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
            return [.. page.SelfAndDescendants().Where(piece => piece.Words is { } words && words.Glyphs.Text.Length > 0)
                           .GroupBy(piece => Math.Round(piece.Bounds.Y)).OrderBy(line => line.Key)
                           .Select(line => string.Concat(line.OrderBy(piece => piece.Bounds.X).Select(piece => piece.Words!.Glyphs.Text)))];
        }

        var whole = Lines([string.Concat(numbers)]);
        Assert.IsTrue(whole.Count > 1, "the digits run past one line");
        CollectionAssert.AreEqual(whole, Lines(numbers), "the same cuts, run by run");
    });

    /// <summary>
    /// A paragraph of <paramref name="lead"/> short words and then <paramref name="runs"/> in English, in a document whose settings are
    /// <paramref name="settings"/> — each line of its first page as the words it draws, a drawn hyphen as <c>-</c>.
    /// </summary>
    private static List<string> Hyphenated(string settings, int lead, string paragraph, params string[] runs)
    {
        const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var package = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
            + $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{Relationships}/settings\" Target=\"settings.xml\"/></Relationships>"
            + DocxPackageText.Header("/word/settings.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:settings xmlns:w=\"{W}\">{settings}</w:settings>"
            + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:pPr>{paragraph}</w:pPr><w:r><w:rPr><w:lang w:val=\"en-US\"/></w:rPr><w:t xml:space=\"preserve\">{string.Concat(Enumerable.Repeat("word ", lead))}</w:t></w:r>"
            + string.Concat(runs.Select(run => $"<w:r><w:rPr><w:lang w:val=\"en-US\"/></w:rPr>{run}</w:r>"))
            + "</w:p></w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, "docx").Lay(ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
        return [.. page.SelfAndDescendants().Where(piece => piece.Kind == DocxPieceKinds.Words)
                       .GroupBy(piece => Math.Round(piece.Bounds.Bottom)).OrderBy(line => line.Key)
                       .Select(line => string.Concat(line.OrderBy(piece => piece.Bounds.X).Select(piece => piece.Words?.Glyphs.Text ?? "-")).Trim())];
    }

    private const string Long = "<w:t xml:space=\"preserve\">representatives representatives representatives representatives</w:t>";

    [TestMethod]
    public void AWordAtALinesEnd_IsHyphenatedAsItsLanguageBreaksIt_WhereTheDocumentAsks() => UiThread.Run(() =>
    {
        var broken = Enumerable.Range(1, 24).Select(lead => Hyphenated("<w:autoHyphenation/>", lead, "", Long)).Where(lines => lines.Any(line => line.EndsWith('-'))).ToList();
        Assert.IsTrue(broken.Count > 0, "somewhere a line ends inside the word, with a hyphen");

        foreach (var lines in broken)
        {
            var at = lines.FindIndex(line => line.EndsWith('-'));
            var head = lines[at][..^1].Split(' ')[^1];
            var rest = lines[at + 1].Split(' ')[0];
            Assert.AreEqual("representatives", head + rest, "the word goes on at the next line's start");
            CollectionAssert.Contains(new[] { 3, 5, 8, 10 }, head.Length, $"broken where English breaks it: rep-re-sen-ta-tives, not {head}-");
        }
    });

    [TestMethod]
    public void AWordIsLeftWhole_WhereTheDocumentDoesNotHyphenate_OrItsParagraphSaysNotTo() => UiThread.Run(() =>
    {
        foreach (var lead in Enumerable.Range(1, 24))
        {
            Assert.IsFalse(Hyphenated("", lead, "", Long).Any(line => line.EndsWith('-')), $"after {lead} words, not hyphenating");
            Assert.IsFalse(Hyphenated("<w:autoHyphenation/>", lead, "<w:suppressAutoHyphens/>", Long).Any(line => line.EndsWith('-')), $"after {lead} words, suppressed");
        }
    });

    [TestMethod]
    public void ASoftHyphen_IsDrawnOnlyWhereTheLineBreaksAtIt() => UiThread.Run(() =>
    {
        var soft = new[] { "<w:t>bemär</w:t>", "<w:softHyphen/>", "<w:t>kelser</w:t>" };
        var layouts = Enumerable.Range(1, 24).Select(lead => Hyphenated("", lead, "", soft)).ToList();

        Assert.IsTrue(layouts.Any(lines => lines.Any(line => line.EndsWith("bemär\u00AD-", StringComparison.Ordinal) || line.EndsWith("bemär-", StringComparison.Ordinal))),
                      "somewhere the line breaks at the soft hyphen, and draws a hyphen there");
        Assert.IsTrue(layouts.All(lines => lines.All(line => !line.Contains("kelser-", StringComparison.Ordinal) && !line.Contains("-kelser", StringComparison.Ordinal))),
                      "nowhere else is a hyphen drawn");

        // Where the line does not break at it, it takes no room: the word is as wide as it is written without one.
        Assert.AreEqual(Run(Laid(1, " bemärkelser"), "bemärkelser").Bounds.Width,
                        Laid(1, " bemär", "\u00AD", "kelser").Where(piece => "bemär\u00ADkelser".Contains(piece.Words!.Glyphs.Text.Trim(), StringComparison.Ordinal)).Sum(piece => piece.Bounds.Width), 0.5);
    });

    /// <summary>
    /// Twelve words of four <c>n</c>s in Times New Roman at 12 points — 288 points of letters and 33 of spaces between them — in a paragraph
    /// aligned as <paramref name="justification"/> whose room falls short of them by <paramref name="squeeze"/> of their spaces, in a document
    /// laid out as Word <paramref name="mode"/> lays it (none: one that does not say): how many lines they take, and where the first ends.
    /// </summary>
    private static (int Lines, double End, double Room) Squeezed(int? mode, string justification, double squeeze)
    {
        const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var compat = mode is { } version ? $"<w:compat><w:compatSetting w:name=\"compatibilityMode\" w:uri=\"http://schemas.microsoft.com/office/word\" w:val=\"{version}\"/></w:compat>" : "";
        var room = Math.Round(6420 - (squeeze * 660));
        var package = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
            + $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"{Relationships}/settings\" Target=\"settings.xml\"/></Relationships>"
            + DocxPackageText.Header("/word/settings.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:settings xmlns:w=\"{W}\">{compat}</w:settings>"
            + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
            + $"<w:document xmlns:w=\"{W}\"><w:body><w:p><w:pPr><w:ind w:left=\"0\" w:right=\"{9026 - room}\"/><w:jc w:val=\"{justification}\"/></w:pPr>"
            + $"<w:r><w:rPr><w:rFonts w:ascii=\"Times New Roman\" w:hAnsi=\"Times New Roman\"/><w:sz w:val=\"24\"/></w:rPr><w:t xml:space=\"preserve\">{string.Join(' ', Enumerable.Repeat("nnnn", 12))}</w:t></w:r></w:p>"
            + "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\" w:header=\"708\" w:footer=\"708\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>";

        var laid = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(package), AvaloniaStyles.Light, 1000, true);
        var page = laid.Tree.Root.SelfAndDescendants().First(piece => piece.Kind == DocxPieceKinds.Page);
        var words = page.SelfAndDescendants().Where(piece => piece.Kind == DocxPieceKinds.Words && piece.Words!.Glyphs.Text.Trim().Length > 0).ToList();
        var lines = words.GroupBy(piece => Math.Round(piece.Bounds.Y)).OrderBy(line => line.Key).ToList();
        var left = words.Min(piece => piece.Bounds.X);
        return (lines.Count, lines[0].Max(piece => piece.Bounds.X + piece.Words!.Glyphs.Width) - left, room / 15.0);
    }

    [TestMethod]
    public void AJustifiedLine_SqueezesItsSpacesByUpToAQuarter_ToTakeOneMoreWord_AsWord2013AndLaterDo() => UiThread.Run(() =>
    {
        // As Word 2013 draws it: the line squeezed by 24% of its spaces stays one line, ending where its room does; by 26%, its last word wraps.
        var squeezed = Squeezed(15, "both", 0.24);
        Assert.AreEqual(1, squeezed.Lines, "a quarter of each space is room enough");
        Assert.AreEqual(squeezed.Room, squeezed.End, 0.5, "the squeezed line ends where its room does");
        Assert.AreEqual(1, Squeezed(15, "distribute", 0.24).Lines, "distributed, as justified");
        Assert.AreEqual(2, Squeezed(15, "both", 0.26).Lines, "more than a quarter is not");
    });

    [TestMethod]
    public void ALineIsNotSqueezed_WhereItIsNotJustified_OrTheDocumentIsLaidOutAsAnEarlierWord() => UiThread.Run(() =>
    {
        Assert.AreEqual(2, Squeezed(15, "left", 0.02).Lines, "a line aligned to its start keeps its spaces whole");
        Assert.AreEqual(2, Squeezed(14, "both", 0.02).Lines, "Word 2010 squeezes nothing");
        Assert.AreEqual(2, Squeezed(null, "both", 0.02).Lines, "nor does a document that does not say which Word it is laid out as");
        Assert.AreEqual(1, Squeezed(15, "both", 0).Lines, "a line that fits as written is one line in any");
    });
}
