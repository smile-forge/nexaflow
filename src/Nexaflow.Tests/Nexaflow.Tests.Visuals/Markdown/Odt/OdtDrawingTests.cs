using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Odt;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// An OpenDocument text laid through the engine as the pages it is printed on: each page its own size, its header numbering it, its body's
/// paragraphs set in their styles, a list's labels, a table's cells, a footnote at the foot of the page that cites it, and a page break
/// starting a page.
/// </summary>
[TestClass]
[CoversNode("writing-odt")]
public class OdtDrawingTests
{
    /// <summary>A point, laid at the light palette's text size.</summary>
    private static double Point => OdtBuilder.DipsPerPoint * AvaloniaStyles.Light.TextSize / LayoutStyle.DefaultTextSize;

    [TestMethod]
    public void TheDocumentIsLaidAsItsPages_EachTheSizeItsLayoutSays()
    {
        var pages = Pages(Lay(OdtTexts.Document));

        Assert.AreEqual(2, pages.Count, "the page break starts a second page");
        Assert.AreEqual(21.001 * 72 / 2.54 * Point, pages[0].Bounds.Width, 1, "A4 wide");
        Assert.AreEqual(29.7 * 72 / 2.54 * Point, pages[0].Bounds.Height, 1, "A4 tall");
    }

    [TestMethod]
    public void EachPagesHeaderSaysItsOwnNumber_AndHowManyThereAre()
    {
        var pages = Pages(Lay(OdtTexts.Document));

        Assert.IsTrue(Said(pages[0]).Contains("Page 1 of 2"), Said(pages[0]));
        Assert.IsTrue(Said(pages[1]).Contains("Page 2 of 2"), Said(pages[1]));
    }

    [TestMethod]
    public void OnlyTheWordsAreDrawn_SpacedAsODFSaysAndNeverTheXmlRoundThem()
    {
        var first = Said(Pages(Lay(OdtTexts.Document))[0]);

        StringAssert.Contains(first, "Quarterly report");
        StringAssert.Contains(first, "The importer was fixed in alpha42.");
        StringAssert.Contains(first, "broken & escaped é.");
        Assert.IsFalse(first.Contains("text:", StringComparison.Ordinal), first);
    }

    [TestMethod]
    public void AListsLabelsAndATablesCellsAreDrawn()
    {
        var first = Said(Pages(Lay(OdtTexts.Document))[0]);

        foreach (var expected in new[] { "•", "a)", "b)", "First point", "Inner two", "Region", "Sales", "North", "120" })
            StringAssert.Contains(first, expected);
    }

    [TestMethod]
    public void AFootnoteIsSetAtTheFootOfThePageThatCitesIt()
    {
        var page = Pages(Lay(OdtTexts.Document))[0];
        var notes = page.SelfAndDescendants().Single(piece => piece.Kind == OdtPieceKinds.Notes);
        var body = page.SelfAndDescendants().Single(piece => piece.Kind == OdtPieceKinds.Body);

        StringAssert.Contains(Said(notes), "A note at the foot.");
        Assert.IsTrue(notes.Bounds.Top > body.SelfAndDescendants().Where(piece => piece.Kind == OdtPieceKinds.Words).Max(piece => piece.Bounds.Top),
                      "below everything in the page's body");
    }

    [TestMethod]
    public void ACentredParagraphIsSetInTheMiddleOfItsRoom()
    {
        var page = Pages(Lay(OdtTexts.Document))[0];
        var line = page.SelfAndDescendants().First(piece => piece.Kind == OdtPieceKinds.Line && Said(piece).StartsWith("The importer", StringComparison.Ordinal));
        var words = line.SelfAndDescendants().Where(piece => piece.Kind == OdtPieceKinds.Words).ToList();

        var left = words.Min(piece => piece.Bounds.Left) - page.Bounds.Left;
        var right = page.Bounds.Right - words.Max(piece => piece.Bounds.Right);

        Assert.AreEqual(left, right, 2 * Point, "as far in from either margin, the margins being alike");
    }

    [TestMethod]
    public void ASearchFindsTheWordsDrawn_NotTheXml()
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light, OdtParser.Language);
        engine.Lay(Nexaflow.Markdown.Editing.ContentDocument.Of(OdtTexts.Document), AvaloniaStyles.Light, 900, readOnly: true);

        var found = engine.DrawnWords.Every(text => [.. FindAll(text, "importer")]);
        Assert.AreEqual(1, found.Count);
        Assert.AreEqual("importer", OdtTexts.Document.Substring(found[0].Start, found[0].Length));

        Assert.AreEqual(0, engine.DrawnWords.Every(text => [.. FindAll(text, "style-name")]).Count, "markup is never found");
    }

    [TestMethod]
    public void TheLanguageIsReadAsWhatItDraws_AndWrittenIn()
    {
        var language = ContentLanguages.For(OdtParser.Language)!;

        Assert.IsTrue(language.Editing.ReadsAsDrawn);
        Assert.IsTrue(language.Writable);
    }

    // ── Reading the answers ─────────────────────────────────────────────────

    private static Laid Lay(string source) => Laying.Lay(OdtParser.Language, source, 900, AvaloniaStyles.Light);

    private static List<LayoutPiece> Pages(Laid laid) => [.. laid.Root.SelfAndDescendants().Where(piece => piece.Kind == OdtPieceKinds.Page)];

    /// <summary>The words a piece draws, in the order laid, a space between runs and a line between lines.</summary>
    private static string Said(LayoutPiece piece)
    {
        var said = new System.Text.StringBuilder();
        double? top = null;

        foreach (var words in piece.SelfAndDescendants().Where(each => each.Words is not null))
        {
            var text = words.Words!.Glyphs.Text;
            if (top is { } last && Math.Abs(words.Bounds.Top - last) > 2) said.Append('\n');
            said.Append(text);
            top = words.Bounds.Top;
        }

        return said.ToString().Replace(" ", " ", StringComparison.Ordinal);
    }

    private static IEnumerable<(int Index, int Length)> FindAll(string text, string word)
    {
        for (var at = text.IndexOf(word, StringComparison.Ordinal); at >= 0; at = text.IndexOf(word, at + 1, StringComparison.Ordinal))
            yield return (at, word.Length);
    }
}
