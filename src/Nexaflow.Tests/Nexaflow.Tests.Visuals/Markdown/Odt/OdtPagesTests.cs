using System.Text;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Odt;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// An OpenDocument's pages as the reader meets them: only the pages the screen reaches set, the rest standing as their paper, the pages
/// themselves the same as laid whole; a mirrored layout's left pages the other way round; a page number in the text saying its own page;
/// a footnote's number apart from its words; and letters scaled across as written.
/// </summary>
[TestClass]
[CoversNode("odt-drawing")]
public class OdtPagesTests
{
    /// <summary>The sample with <paramref name="paragraphs"/> paragraphs of body text before its page break.</summary>
    private static string Long(int paragraphs, string? styles = null, string extra = "")
    {
        var body = new StringBuilder();
        for (var at = 0; at < paragraphs; at++)
            body.Append("<text:p text:style-name=\"Text_20_body\">Paragraph ").Append(at)
                .Append(" holds a sentence or two of ordinary words, long enough to wrap onto a second line of the page.</text:p>");

        return (styles ?? OdtTexts.Styles) + "\n"
               + OdtTexts.Content.Replace("<text:p text:style-name=\"P2\">", extra + body + "<text:p text:style-name=\"P2\">", StringComparison.Ordinal);
    }

    [TestMethod]
    public void OnlyThePagesTheScreenReachesAreFilledAndSet_AndGoingToTheEndFillsTheRest_AsLaidWhole()
    {
        var source = Long(900);
        var whole = Laying.Lay(OdtParser.Language, source, 900, AvaloniaStyles.Light);
        var wholePages = Count(whole, OdtPieceKinds.Page);

        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light);
        engine.View.OnScreen = new LayoutRect(0, 0, 900, 800);
        engine.EditedDocument = new EditedDocument(source);
        engine.Show(new ShownAs(AvaloniaStyles.Light) { Language = OdtParser.Language });
        engine.Fit(900);
        engine.Relay();

        var filled = Count(engine.Laid, OdtPieceKinds.Page);
        Assert.IsTrue(wholePages > 20, $"{wholePages} pages laid whole");
        Assert.IsTrue(filled <= 4, $"only the pages the screen and a screen either side reach are filled: {filled} of {wholePages}");
    Assert.AreEqual(whole.Height, engine.Laid.Height, whole.Height / 5, $"the pages not filled leave about the room they come to: {engine.Laid.Height:0} of {whole.Height:0}");
        Assert.IsTrue(Count(engine.Laid, OdtPieceKinds.Body) <= 3, "only the pages the screen reaches are set");

        // Going to the end, as far as the page now reaches, until it reaches no further.
        for (var step = 0; step < 10; step++)
        {
            var height = engine.Laid.Height;
            engine.View.OnScreen = new LayoutRect(0, Math.Max(height - 800, 0), 900, 800);
            engine.Relay();

            if (Math.Abs(engine.Laid.Height - height) < 0.5) break;
        }

        Assert.AreEqual(wholePages, Count(engine.Laid, OdtPieceKinds.Page), "every page filled once the reader reaches the end");
    Assert.AreEqual(whole.Height, engine.Laid.Height, 1, "as tall as laid whole");

        // Back at the top, and laid again there twice: what the reader filled stays filled.
        engine.View.OnScreen = new LayoutRect(0, 0, 900, 800);
        engine.Relay();
        engine.Relay();

        Assert.AreEqual(wholePages, Count(engine.Laid, OdtPieceKinds.Page), "the pages filled on the way down stay filled");
        Assert.AreEqual(whole.Height, engine.Laid.Height, 1, "and as tall");
    }

    [TestMethod]
    public void AMirroredLayoutsLeftPages_HaveTheirMarginsTheOtherWayRound()
    {
        var styles = OdtTexts.Styles.Replace("<style:page-layout style:name=\"pm1\">", "<style:page-layout style:name=\"pm1\" style:page-usage=\"mirrored\">", StringComparison.Ordinal)
                                    .Replace("fo:margin-left=\"2cm\" fo:margin-right=\"2cm\"", "fo:margin-left=\"4cm\" fo:margin-right=\"1cm\"", StringComparison.Ordinal);

        var pages = Pages(Laying.Lay(OdtParser.Language, styles + "\n" + OdtTexts.Content, 900, AvaloniaStyles.Light));

        var first = Left(pages[0]);
        var second = Left(pages[1]);

        Assert.AreEqual(4 * 72 / 2.54 * Point, first, 2, "a right-hand page: the wide margin on the left");
        Assert.AreEqual(1 * 72 / 2.54 * Point, second, 2, "a left-hand page: the wide margin on the right");
    }

    [TestMethod]
    public void APageNumberWrittenInTheText_SaysThePageItLandsOn()
    {
        var source = OdtTexts.Document.Replace("On a page of its own.", "On page <text:page-number text:select-page=\"current\">1</text:page-number>.", StringComparison.Ordinal);
        var pages = Pages(Laying.Lay(OdtParser.Language, source, 900, AvaloniaStyles.Light));

        StringAssert.Contains(Said(pages[1]), "On page 2.");
    }

    [TestMethod]
    public void AFirstParagraphsMasterPage_SetsTheFirstPage_ThoughAFrameAnchoredToItCameFirst()
    {
        var styles = OdtTexts.Styles.Replace("</office:master-styles>", "<style:master-page style:name=\"First\" style:page-layout-name=\"pm1\"/></office:master-styles>", StringComparison.Ordinal);
        var content =
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" "
            + "xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" "
            + "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" xmlns:svg=\"urn:oasis:names:tc:opendocument:xmlns:svg-compatible:1.0\" office:version=\"1.3\">"
            + "<office:automatic-styles><style:style style:name=\"P1\" style:family=\"paragraph\" style:master-page-name=\"First\"/></office:automatic-styles>"
            + "<office:body><office:text><draw:frame text:anchor-type=\"page\" text:anchor-page-number=\"1\" svg:width=\"3cm\" svg:height=\"1cm\">"
            + "<draw:text-box><text:p>Framed</text:p></draw:text-box></draw:frame><text:p text:style-name=\"P1\">Opening words.</text:p></office:text></office:body></office:document-content>";

        var pages = Pages(Laying.Lay(OdtParser.Language, styles + "\n" + content, 900, AvaloniaStyles.Light));

        Assert.AreEqual(1, pages.Count, "no blank page left behind for the frame");
        StringAssert.Contains(Said(pages[0]), "Opening words.");
        StringAssert.Contains(Said(pages[0]), "Framed", "the frame goes with the page it is anchored to");
        Assert.IsFalse(Said(pages[0]).Contains("Page ", StringComparison.Ordinal), "set on the master its first paragraph asks for, which has no header");
    }

    [TestMethod]
    public void AFootnotesNumber_StandsApartFromItsWords()
    {
        var notes = Pages(Laying.Lay(OdtParser.Language, OdtTexts.Document, 900, AvaloniaStyles.Light))[0]
            .SelfAndDescendants().Single(piece => piece.Kind == OdtPieceKinds.Notes);

        var words = notes.SelfAndDescendants().Where(piece => piece.Words is not null).ToList();
        var number = words.First(piece => piece.Words!.Glyphs.Text == "1");
        var text = words.First(piece => piece.Words!.Glyphs.Text.StartsWith("A ", StringComparison.Ordinal));

        Assert.IsTrue(text.Bounds.Left - number.Bounds.Right > 4 * Point, "the words start where the note's lines do, past its number");
    }

    [TestMethod]
    public void LettersScaledAcross_AreDrawnAsWideAsWritten()
    {
        string Scaled(string scale) =>
            OdtTexts.Document.Replace("<style:text-properties fo:font-weight=\"bold\" fo:color=\"#c00000\"/>",
                                      $"<style:text-properties fo:font-weight=\"bold\" fo:color=\"#c00000\" style:text-scale=\"{scale}\"/>", StringComparison.Ordinal);

        double Wide(string source) => Pages(Laying.Lay(OdtParser.Language, source, 900, AvaloniaStyles.Light))[0]
            .SelfAndDescendants().First(piece => piece.Words?.Glyphs.Text == "importer").Bounds.Width;

        Assert.AreEqual(2, Wide(Scaled("200%")) / Wide(Scaled("100%")), 0.05);
    }

    // ── Reading the answers ─────────────────────────────────────────────────

    private static double Point => OdtBuilder.DipsPerPoint * AvaloniaStyles.Light.TextSize / Nexaflow.Markdown.Layout.Prose.LayoutStyle.DefaultTextSize;

    private static int Count(Laid laid, string kind) => laid.Root.SelfAndDescendants().Count(piece => piece.Kind == kind);

    private static List<LayoutPiece> Pages(Laid laid) => [.. laid.Root.SelfAndDescendants().Where(piece => piece.Kind == OdtPieceKinds.Page)];

    /// <summary>How far in from its page's left edge a page's body text starts.</summary>
    private static double Left(LayoutPiece page) =>
        page.SelfAndDescendants().Where(piece => piece.Kind == OdtPieceKinds.Body).SelectMany(body => body.SelfAndDescendants())
            .Where(piece => piece.Words is not null && piece.Words.Glyphs.Text.Trim().Length > 0)
            .Min(piece => piece.Bounds.Left) - page.Bounds.Left;

    private static string Said(LayoutPiece piece) =>
        string.Concat(piece.SelfAndDescendants().Where(each => each.Words is not null).Select(each => each.Words!.Glyphs.Text));
}
