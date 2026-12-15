using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Layout.Odt;
using Nexaflow.Markdown.Layout.Prose;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// The OpenDocument builder keeps what it laid every block of the text as, by the very block (<see cref="OdtSlice"/>): an engine laying a
/// document change after change, every block no change reached handed to the pages as it was laid and put down where it now stands, lays
/// what a fresh engine lays — the same pieces, standing in the same places, standing for the same characters, a page's number where it lands.
/// </summary>
[TestClass]
[CoversNode("odt-drawing")]
public class OdtKeptLayingTests
{
    private const double Room = 900;

    private const string Namespaces =
        "xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" "
        + "xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\" "
        + "xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\"";

    /// <summary>
    /// A document long enough to run over several pages, holding what is counted through it — footnotes, an endnote, lists, headings — a table,
    /// an automatic style, and a page's number written in its text.
    /// </summary>
    internal static readonly string Sample = Document(showsItsPage: true);

    private static string Document(bool showsItsPage, int paragraphs = 60)
    {
        var text = new StringBuilder(OdtTexts.Styles).Append('\n')
            .Append($"<office:document-content {Namespaces}><office:automatic-styles>")
            .Append("<style:style style:name=\"T1\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>")
            .Append("</office:automatic-styles><office:body><office:text>")
            .Append("<text:h text:outline-level=\"1\">First heading</text:h>")
            .Append("<text:p>Opening words<text:note text:note-class=\"footnote\"><text:note-citation/><text:note-body><text:p>One</text:p></text:note-body></text:note></text:p>")
            .Append("<text:list><text:list-item><text:p>Apples</text:p></text:list-item><text:list-item><text:p>Pears</text:p></text:list-item></text:list>")
            .Append("<table:table><table:table-column/><table:table-row><table:table-cell><text:p>In a cell<text:note text:note-class=\"endnote\"><text:note-citation/><text:note-body><text:p>End</text:p></text:note-body></text:note></text:p></table:table-cell></table:table-row></table:table>");

        for (var at = 1; at <= paragraphs; at++)
        {
            text.Append("<text:p>Paragraph ").Append(at).Append(" with <text:span text:style-name=\"T1\">bold</text:span> words that run on long enough to wrap onto a second line of the page.");
            if (at == 30 && showsItsPage) text.Append(" This stands on page <text:page-number text:select-page=\"current\">1</text:page-number>.");
            if (at % 20 == 0) text.Append("<text:note text:note-class=\"footnote\"><text:note-citation/><text:note-body><text:p>Note ").Append(at).Append("</text:p></text:note-body></text:note>");
            text.Append("</text:p>");
        }

        return text.Append("<text:h text:outline-level=\"2\">Last heading</text:h><text:p>Last words</text:p></office:text></office:body></office:document-content>").ToString();
    }

    /// <summary>Changes made one after another, each saying what it does.</summary>
    private static readonly (string What, Func<string, string> Change)[] Changes =
    [
        ("letters typed into the opening words", text => text.Replace("Opening words", "Opening wordsxyz")),
        ("a paragraph written early, every page after it moved on",
            text => text.Replace("<text:list>", "<text:p>A new paragraph long enough to take a line or two of the page, moving everything after it further down the pages.</text:p><text:list>")),
        ("a footnote added before every other, so every later note is counted on by one",
            text => text.Replace("First heading</text:h>", "First heading</text:h><text:p>New<text:note text:note-class=\"footnote\"><text:note-citation/><text:note-body><text:p>Zero</text:p></text:note-body></text:note></text:p>")),
        ("an item added to the first list", text => text.Replace("<text:p>Pears</text:p></text:list-item>", "<text:p>Pears</text:p></text:list-item><text:list-item><text:p>Figs</text:p></text:list-item>")),
        ("a paragraph split in two", text => text.Replace("Paragraph 10 with ", "Paragraph 10 with </text:p><text:p>")),
        ("the two joined again", text => text.Replace("Paragraph 10 with </text:p><text:p>", "Paragraph 10 with ")),
        ("the automatic style every bold word is set in changed", text => text.Replace("fo:font-weight=\"bold\"", "fo:font-style=\"italic\"")),
        ("the paragraph showing its page's number moved onto the next page", text => text.Replace("<text:p>Paragraph 29", "<text:p>Pushed on. " + string.Concat(Enumerable.Repeat("More words to take the room. ", 40)) + "</text:p><text:p>Paragraph 29")),
        ("a letter typed into the last words", text => text.Replace("Last words", "Lastly words")),
    ];

    [TestMethod]
    public void EveryChangeInTurn_LaidWithWhatWasKept_IsTheDocumentLaidAfresh() => UiThread.Run(() =>
    {
        var style = AvaloniaStyles.Dark;
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, style);
        var text = Sample;

        Same(Afresh(text, style), engine.Lay(OdtParser.Language, ContentDocument.Of(text), style, Room, false), "the document as first laid");

        foreach (var (what, change) in Changes)
        {
            var changed = change(text);
            Assert.AreNotEqual(text, changed, $"{what} changes nothing: the sample no longer holds what it changes");
            text = changed;

            Same(Afresh(text, style), engine.Lay(OdtParser.Language, ContentDocument.Of(text), style, Room, false), what);
        }
    });

    /// <summary>
    /// The same changes, and letters typed one at a time, in a document no page of which shows its number — so a filling goes on from the page a
    /// change reaches and takes the pages after it as they were, wherever a page starts as one did — laid as a fresh engine lays them.
    /// </summary>
    [TestMethod]
    public void EveryChangeInTurn_WherePagesAreTakenAsTheyWere_IsTheDocumentLaidAfresh() => UiThread.Run(() =>
    {
        var style = AvaloniaStyles.Dark;
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, style);
        var text = Document(showsItsPage: false, paragraphs: 200);

        Same(Afresh(text, style), engine.Lay(OdtParser.Language, ContentDocument.Of(text), style, Room, false), "the document as first laid");

        (string What, Func<string, string> Change)[] typing =
        [
            ("a letter typed into paragraph 40", text => text.Replace("Paragraph 40 with", "Paragraph 40 xwith")),
            ("another after it", text => text.Replace("Paragraph 40 xwith", "Paragraph 40 xywith")),
            ("one taken back", text => text.Replace("Paragraph 40 xywith", "Paragraph 40 xwith")),
            ("a word typed into paragraph 55", text => text.Replace("Paragraph 55 with", "Paragraph 55 indeed with")),
            ("a letter typed into the first heading", text => text.Replace("First heading", "First headings")),
        ];

        foreach (var (what, change) in Changes.Concat(typing))
        {
            var changed = change(text);
            Assert.AreNotEqual(text, changed, $"{what} changes nothing: the sample no longer holds what it changes");
            text = changed;

            Same(Afresh(text, style), engine.Lay(OdtParser.Language, ContentDocument.Of(text), style, Room, false), what);
        }
    });

    [TestMethod]
    public void APageReachedOnlyAfterAChange_IsLaidFromTheBlocksAsTheyNowStand_AsAFreshEngineLaysIt() => UiThread.Run(() =>
    {
        var style = AvaloniaStyles.Dark;
        var engine = Shown(Sample, style, top: 0);

        // Written in at the top while only the first page is laid: every block kept below it held its heights alone, and moved along.
        var at = Sample.IndexOf("Opening words", StringComparison.Ordinal);
        engine.EditedDocument!.Write(ContentChange.Write(at, 0, "Written before. "));
        engine.Relay();

        var changed = Sample.Insert(at, "Written before. ");
        var bottom = engine.Laid.Height - 900;
        engine.View.OnScreen = new LayoutRect(0, bottom, Room, 800);
        engine.Relay();

        Same(Shown(changed, style, bottom).Laid, engine.Laid, "the last pages, reached only after the change");
    });

    /// <summary>
    /// Pages taken as they were from an earlier filling — before a change, after it, and with nothing changed at all — laid only once the reader
    /// reaches them, every slice on them that let go of its measuring laid again: as a fresh engine lays the same document shown there.
    /// </summary>
    [TestMethod]
    public void APageTakenAsItWas_ReachedOnlyLater_IsLaidAsAFreshEngineLaysIt() => UiThread.Run(() =>
    {
        var style = AvaloniaStyles.Dark;
        // Long enough that a screen reaches only a few of its pages, so the pages laid before the reader got to them let go of what measured them.
        var text = Document(showsItsPage: false, paragraphs: 400);
        var engine = Shown(text, style, top: 0);

        // Scrolled to the middle with nothing changed: every page before and after it taken as the first laying filled it.
        var middle = engine.Laid.Height / 2;
        engine.View.OnScreen = new LayoutRect(0, middle, Room, 800);
        engine.Relay();
        Same(Shown(text, style, middle).Laid, engine.Laid, "the middle pages, reached with nothing changed");

        // Written in near the top while the middle is shown, then the last pages reached.
        var at = text.IndexOf("Paragraph 3 with", StringComparison.Ordinal);
        engine.EditedDocument!.Write(ContentChange.Write(at, 0, "Written before. "));
        engine.Relay();
        text = text.Insert(at, "Written before. ");

        var bottom = engine.Laid.Height - 900;
        engine.View.OnScreen = new LayoutRect(0, bottom, Room, 800);
        engine.Relay();
        Same(Shown(text, style, bottom).Laid, engine.Laid, "the last pages, reached only after the change");

        // And back to the top, whose pages were filled before the change and taken as they were.
        engine.View.OnScreen = new LayoutRect(0, 0, Room, 800);
        engine.Relay();
        Same(Shown(text, style, 0).Laid, engine.Laid, "the first pages, reached again after the change");
    });

    [TestMethod]
    public void ThePagesPlaces_PutTogetherFromTheTreesTheyPutDown_AreThePlacesEveryPieceDeclares() => UiThread.Run(() =>
    {
        var style = AvaloniaStyles.Dark;
        // Every page puts its header down before its body, though the header's words stand first in the source, and its footnotes after the
        // lines citing them: what the pages put down is out of the source's order, and the header on each page stands for the same words.
        var text = Document(showsItsPage: true, paragraphs: 200);
        var engine = Shown(text, style, top: 0);

        foreach (var top in new[] { 0, engine.Laid.Height / 2, engine.Laid.Height - 900 })
        {
            engine.View.OnScreen = new LayoutRect(0, top, Room, 800);
            engine.Relay();

            var pages = engine.Laid.Root.SelfAndDescendants().First(piece => piece.Kind == OdtPieceKinds.Pages).Tree!;
            Assert.IsInstanceOfType<MountedList<CaretPlace>>(pages.Places, $"at {top:0}: put together from the trees put down, not gathered from every piece");

            CollectionAssert.AreEqual(LayoutQuery.PlacesIn(pages.Root).Select(place => (place.Offset, place.Trailing)).ToList(),
                                      pages.Places.Select(place => (place.Offset, place.Trailing)).ToList(), $"at {top:0}: caret places");
            CollectionAssert.AreEqual(LayoutQuery.PlacesIn(engine.Laid.Root).Select(place => (place.Offset, place.Trailing)).ToList(),
                                      engine.Laid.Places.Select(place => (place.Offset, place.Trailing)).ToList(), $"at {top:0}: the page's caret places");
        }
    });

    /// <summary>
    /// <paramref name="text"/> shown with the screen at <paramref name="top"/>, every page filled first: the screen taken to the end of the pages until
    /// they reach no further, so what is compared is pages filled whole, as a reader who has been through the document has them.
    /// </summary>
    private static ContentEngine Shown(string text, LayoutStyle style, double top)
    {
        var engine = new ContentEngine(AvaloniaMedium.OnThisThread, style);
        engine.EditedDocument = new EditedDocument(text);
        engine.Show(new ShownAs(style) { Language = OdtParser.Language });
        engine.Fit(Room);
        engine.View.OnScreen = new LayoutRect(0, 0, Room, 800);
        engine.Relay();

        for (var step = 0; step < 20; step++)
        {
            var height = engine.Laid.Height;
            engine.View.OnScreen = new LayoutRect(0, Math.Max(height - 800, 0), Room, 800);
            engine.Relay();

            if (Math.Abs(engine.Laid.Height - height) < 0.5) break;
        }

        engine.View.OnScreen = new LayoutRect(0, top, Room, 800);
        engine.Relay();
        return engine;
    }

    private static Laid Afresh(string text, LayoutStyle style) =>
        new ContentEngine(AvaloniaMedium.OnThisThread, style).Lay(OdtParser.Language, ContentDocument.Of(text), style, Room, false);

    private static void Same(Laid expected, Laid actual, string what)
    {
        Assert.AreEqual(expected.Size, actual.Size, $"{what}: size");

        var want = expected.Root.SelfAndDescendants().ToList();
        var got = actual.Root.SelfAndDescendants().ToList();
        Assert.AreEqual(want.Count, got.Count, $"{what}: pieces{Diverged(want, got)}");

        for (var at = 0; at < want.Count; at++)
        {
            var (a, b) = (want[at], got[at]);

            Assert.AreEqual(a.Kind, b.Kind, $"{what}: piece {at}");
            Assert.AreEqual(a.Bounds, b.Bounds, $"{what}: where piece {at} ({a.Kind}) stands");
            Assert.AreEqual(Span(a.Part), Span(b.Part), $"{what}: what piece {at} ({a.Kind}) stands for");
            Assert.AreEqual(a.Words?.Glyphs.Text, b.Words?.Glyphs.Text, $"{what}: what piece {at} ({a.Kind}) says");
        }

        CollectionAssert.AreEqual(expected.Places.Select(place => (place.Offset, place.Trailing)).ToList(),
                                  actual.Places.Select(place => (place.Offset, place.Trailing)).ToList(), $"{what}: caret places");
    }

    private static string Diverged(IReadOnlyList<LayoutPiece> want, IReadOnlyList<LayoutPiece> got)
    {
        for (var at = 0; at < Math.Min(want.Count, got.Count); at++)
        {
            if (want[at].Kind == got[at].Kind && Span(want[at].Part) == Span(got[at].Part)) continue;

            return $"\nfirst differ at piece {at}:"
                 + $"\n  afresh: {want[at].Kind} at {want[at].Bounds} for {Span(want[at].Part)}"
                 + $"\n  again : {got[at].Kind} at {got[at].Bounds} for {Span(got[at].Part)}";
        }

        return $"\nthey agree for the first {Math.Min(want.Count, got.Count)} pieces, so one simply has more";
    }

    private static (int, int)? Span(ISourcePart? part) => part is null ? null : (part.Start, part.Length);
}
