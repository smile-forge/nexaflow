using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Odt;
using Nexaflow.Markdown.Export;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Markdown.Odt;

/// <summary>
/// What a key pressed in an OpenDocument comes to: the source that comes of it — the words where they were typed, spelled as ODF spells
/// them and set as the words round them, every tag and style exactly as it was — and that it still reads as XML with nothing wrong in it.
/// </summary>
[TestClass]
[CoversNode("writing-odt")]
public class OdtEditsTests
{
    private static readonly string Document = OdtTexts.Document;

    // ── Typing ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void Typing_IsWrittenWhereTheCaretIs_InTheSpanItStandsIn()
    {
        var edited = Edited(Document, At("importer") + 3, EditKind.Typing, "X");

        StringAssert.Contains(edited, "<text:span text:style-name=\"T1\">impXorter</text:span>");
    }

    [TestMethod]
    public void WhatXmlReserves_IsWrittenAsItsReference()
    {
        var edited = Edited(Document, At("importer"), EditKind.Typing, "a<b&c ");

        StringAssert.Contains(edited, "a&lt;b&amp;c importer");
    }

    [TestMethod]
    public void ASpaceODFWouldNotDraw_IsWrittenAsTextS()
    {
        var end = At("First point") + "First point".Length;
        var edited = Edited(Document, end, EditKind.Typing, " ");

        StringAssert.Contains(edited, "First point<text:s/></text:p>", "a space ending a paragraph draws only written as text:s");
    }

    [TestMethod]
    public void ATab_AndALineBroken_AreWrittenAsTheirElements()
    {
        StringAssert.Contains(Edited(Document, At("importer"), EditKind.Tabbing), "<text:tab/>importer");
        StringAssert.Contains(Edited(Document, At("importer"), EditKind.Breaking), "<text:line-break/>importer");
    }

    // ── Ending paragraphs ───────────────────────────────────────────────────

    [TestMethod]
    public void Enter_EndsTheParagraph_ReopeningTheSpanTheCaretWasIn()
    {
        var edited = Edited(Document, At("importer") + 3, EditKind.Settling, "\n");

        StringAssert.Contains(edited, "imp</text:span></text:p><text:p text:style-name=\"P1\"><text:span text:style-name=\"T1\">orter");
    }

    [TestMethod]
    public void Enter_InAListsItem_StartsTheNextItem()
    {
        var edited = Edited(Document, At("First point") + 5, EditKind.Settling, "\n");

        StringAssert.Contains(edited, "First</text:p></text:list-item><text:list-item><text:p text:style-name=\"Text_20_body\"> point");
    }

    // ── Taking back ─────────────────────────────────────────────────────────

    [TestMethod]
    public void Backspace_AtAParagraphsStart_JoinsItToTheOneBefore_ClosingAsThatOne()
    {
        var edited = Edited(Document, At("Spaces:"), EditKind.Erasing);

        StringAssert.Contains(edited, "</text:span>.Spaces:");
    }

    [TestMethod]
    public void Backspace_JoiningAParagraphToAHeading_ClosesTheJoinedOneAsTheHeading()
    {
        var edited = Edited(Document, At("The "), EditKind.Erasing);

        StringAssert.Contains(edited, "Quarterly reportThe ");
        Assert.IsFalse(edited.Contains("alpha42</text:span>.</text:p>", StringComparison.Ordinal), "the paragraph closes as the heading it joined");
        StringAssert.Contains(edited, "alpha42</text:span>.</text:h>");
    }

    [TestMethod]
    public void Backspace_AtACellsStart_TakesNothing()
    {
        var caret = At("Sales");
        Assert.AreEqual(Document, Edited(Document, caret, EditKind.Erasing));
    }

    [TestMethod]
    public void TypingInACellHoldingANumber_MakesItACellOfWords_SoWhatWasTypedIsWhatShows()
    {
        var source = Document.Replace("<table:table-cell office:value-type=\"string\"><text:p text:style-name=\"Standard\">120</text:p>",
            "<table:table-cell office:value-type=\"float\" office:value=\"120\"><text:p text:style-name=\"Standard\">120</text:p>", StringComparison.Ordinal);
        Assert.AreNotEqual(Document, source, "the sample no longer holds the cell this writes a number into");

        var edited = Edited(source, source.IndexOf(">120<", StringComparison.Ordinal) + 1, EditKind.Typing, "about ");

        StringAssert.Contains(edited, "<table:table-cell><text:p text:style-name=\"Standard\">about 120</text:p>");
        Wellformed(edited);
    }

    [TestMethod]
    public void TypingInACellShowingAStringOfItsOwn_DropsTheString_KeepingItACellOfWords()
    {
        var source = Document.Replace("<table:table-cell office:value-type=\"string\"><text:p text:style-name=\"Standard\">North</text:p>",
            "<table:table-cell office:value-type=\"string\" office:string-value=\"N\"><text:p text:style-name=\"Standard\">North</text:p>", StringComparison.Ordinal);
        Assert.AreNotEqual(Document, source, "the sample no longer holds the cell this gives a string of its own");

        var edited = Edited(source, source.IndexOf(">North<", StringComparison.Ordinal) + 1, EditKind.Typing, "Far ");

        StringAssert.Contains(edited, "<table:table-cell office:value-type=\"string\"><text:p text:style-name=\"Standard\">Far North</text:p>");
    }

    [TestMethod]
    public void TypingInACellOfWords_LeavesTheCellAsItWasWritten()
    {
        var edited = Edited(Document, At("Region"), EditKind.Typing, "Our ");

        StringAssert.Contains(edited, "<table:table-cell office:value-type=\"string\"><text:p text:style-name=\"Standard\">Our Region</text:p>");
    }

    [TestMethod]
    public void TypingOverWordsPickedOutInACellHoldingANumber_WritesInTheCell_GivingTheNumberUp()
    {
        var source = Document.Replace("<table:table-cell office:value-type=\"string\"><text:p text:style-name=\"Standard\">120</text:p>",
            "<table:table-cell office:value-type=\"float\" office:value=\"120\"><text:p text:style-name=\"Standard\">120</text:p>", StringComparison.Ordinal);
        var caret = source.IndexOf(">120<", StringComparison.Ordinal) + 1;

        var edited = Edited(source, caret, EditKind.Typing, "about", to: caret + 3);

        StringAssert.Contains(edited, "<table:table-cell><text:p text:style-name=\"Standard\">about</text:p>");
        Wellformed(edited);
    }

    [TestMethod]
    public void TypingInAnEmptyParagraphWrittenShut_OpensItToHoldWhatWasTyped_TheCaretAfterIt()
    {
        var (source, shut) = WithAnEmptyParagraphShut();

        var made = EditedState(source, shut, EditKind.Typing, "Zq");
        var edited = made.Document.ToString();

        StringAssert.Contains(edited, "<text:p text:style-name=\"Text_20_body\">Zq</text:p><text:p text:style-name=\"P2\">");
        Assert.AreEqual(edited.IndexOf(">Zq</text:p>", StringComparison.Ordinal) + 3, made.Caret, "after what was typed, inside the paragraph");
        Wellformed(edited);
    }

    [TestMethod]
    public void Enter_InAnEmptyParagraphWrittenShut_LeavesTwoEmptyParagraphs()
    {
        var (source, shut) = WithAnEmptyParagraphShut();

        var edited = Edited(source, shut, EditKind.Settling, "\n");

        StringAssert.Contains(edited, "<text:p text:style-name=\"Text_20_body\"></text:p><text:p text:style-name=\"Text_20_body\"></text:p><text:p text:style-name=\"P2\">");
        Wellformed(edited);
    }

    [TestMethod]
    public void Backspace_InAnEmptyParagraphWrittenShut_TakesIt_TheCaretAtTheEndOfTheOneBefore()
    {
        var (source, shut) = WithAnEmptyParagraphShut();

        var made = EditedState(source, shut, EditKind.Erasing);

        Assert.AreEqual(Document, made.Document.ToString());
        Assert.AreEqual(Document.IndexOf("</text:p><text:p text:style-name=\"P2\">", StringComparison.Ordinal), made.Caret);
    }

    [TestMethod]
    public void Delete_InAnEmptyParagraphWrittenShut_AndBackspaceAfterIt_JoinTheNextIntoIt()
    {
        var (source, shut) = WithAnEmptyParagraphShut();
        const string joined = "<text:p text:style-name=\"Text_20_body\">On a page of its own.</text:p>";

        foreach (var (caret, kind) in new[] { (shut, EditKind.Deleting), (source.IndexOf("On a page", StringComparison.Ordinal), EditKind.Erasing) })
        {
            var made = EditedState(source, caret, kind);
            var edited = made.Document.ToString();

            StringAssert.Contains(edited, joined, $"{kind} joins the two as the empty one");
            Assert.AreEqual(edited.IndexOf("On a page", StringComparison.Ordinal), made.Caret, $"{kind} leaves the caret where they meet");
            Wellformed(edited);
        }
    }

    [TestMethod]
    public void Typing_AtTheEdgeOfANote_IsWrittenBesideIt_NotInIt()
    {
        var caret = At("text:note-class=\"footnote\">") + "text:note-class=\"footnote\">".Length;

        var edited = Edited(Document, caret, EditKind.Typing, "Zq");

        StringAssert.Contains(edited, ".Zq<text:note text:id=\"ftn1\"");
        Wellformed(edited);
    }

    [TestMethod]
    public void Typing_AtTheStartOfAField_IsWrittenBeforeIt_WhoseWordsItsApplicationWritesAgain()
    {
        var source = Document.Replace("<text:p text:style-name=\"P2\">On a page",
            "<text:p text:style-name=\"P2\"><text:page-number text:select-page=\"current\">3</text:page-number> On a page", StringComparison.Ordinal);
    // The one in the body: the page's header holds a page number written alike.
        var caret = source.IndexOf("\"P2\"><text:page-number text:select-page=\"current\">", StringComparison.Ordinal) + "\"P2\"><text:page-number text:select-page=\"current\">".Length;

        var edited = Edited(source, caret, EditKind.Typing, "Zq");

        StringAssert.Contains(edited, "<text:p text:style-name=\"P2\">Zq<text:page-number");
        Wellformed(edited);
    }

    [TestMethod]
    public void Typing_InAFramesBoxPastItsParagraphs_IsWrittenAfterTheFrame_NeverLooseInTheBox()
    {
        var source = Document.Replace("xmlns:xlink=", "xmlns:draw=\"urn:oasis:names:tc:opendocument:xmlns:drawing:1.0\" xmlns:xlink=", StringComparison.Ordinal)
            .Replace("On a page of its own.",
                     "On a page<draw:frame draw:name=\"F1\" text:anchor-type=\"as-char\"><draw:text-box><text:p>In</text:p></draw:text-box></draw:frame> of its own.", StringComparison.Ordinal);
        var caret = source.IndexOf("<text:p>In</text:p>", StringComparison.Ordinal) + "<text:p>In</text:p>".Length;

        var edited = Edited(source, caret, EditKind.Typing, "Zq");

        StringAssert.Contains(edited, "</draw:frame>Zq of its own.");
        Wellformed(edited);
    }

    [TestMethod]
    public void Delete_TakesTheCharacterAfterTheCaret_AndAWholeReferenceAsOne()
    {
        StringAssert.Contains(Edited(Document, At("importer"), EditKind.Deleting), ">mporter<");
        StringAssert.Contains(Edited(Document, At("&amp;"), EditKind.Deleting), "broken  escaped");
    }

    // ── Setting ─────────────────────────────────────────────────────────────

    [TestMethod]
    public void CtrlB_SetsWhatIsPickedOutInASpanOfAnAutomaticStyleOfItsOwn_AddedOnce()
    {
        var from = At("alpha42");
        var edited = Edited(Document, from, EditKind.Emboldening, to: from + "alpha42".Length);

        StringAssert.Contains(edited, "<text:span text:style-name=\"NfBold\">alpha42</text:span>");
        StringAssert.Contains(edited, "<style:style style:name=\"NfBold\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"");

        var again = Edited(edited, edited.IndexOf("was fixed", StringComparison.Ordinal), EditKind.Emboldening, to: edited.IndexOf("was fixed", StringComparison.Ordinal) + 3);
        Assert.AreEqual(1, Count(again, "style:name=\"NfBold\""), "the style said once is used again");
    }

    [TestMethod]
    public void APasteWithALook_IsWrittenAsTheDocumentsOwnParagraphsAndSpans()
    {
        var shown = new ExportDocument(
        [
            new ExportParagraph([new ExportText("one "), new ExportStyled(ExportStyle.Strong, [new ExportText("two")])]),
            new ExportParagraph([new ExportText("three")]),
        ]);

        var caret = At("importer");
        var change = Answered(Document, caret, EditKind.Pasting, "one two\nthree", pasted: shown);
        var edited = WrittenState.Of(Document, caret).OnceWritten(change).Document.ToString();

        StringAssert.Contains(edited, "one <text:span text:style-name=\"NfPasted\">two</text:span></text:span></text:p><text:p text:style-name=\"P1\"><text:span text:style-name=\"T1\">three");
        Assert.IsTrue(edited.Contains("style:name=\"NfPasted\"", StringComparison.Ordinal));
        Wellformed(edited);
    }

    [TestMethod]
    public void EveryEdit_LeavesADocumentThatReadsWithNothingWrong()
    {
        foreach (var (caret, kind, text) in new[]
                 {
                     (At("importer") + 3, EditKind.Settling, "\n"),
                     (At("First point") + 5, EditKind.Settling, "\n"),
                     (At("Spaces:"), EditKind.Erasing, string.Empty),
                     (At("The "), EditKind.Erasing, string.Empty),
                     (At("Inner one"), EditKind.Erasing, string.Empty),
                     (At("two"), EditKind.Typing, "  many   spaces "),
                 })
            Wellformed(Edited(Document, caret, kind, text));
    }

    [TestMethod]
    public void APlaceAskedAbout_IsAnsweredAsTheWholeDocumentWouldAnswerIt_WalkingOnlyFromThere()
    {
        foreach (var source in new[] { Document, WithAnEmptyParagraphShut().Source })
        {
            var root = Read(source);
            var every = OdtDrawn.All(root).ToList();

            for (var at = 0; at <= source.Length; at++)
            {
                var before = every.TakeWhile(piece => piece.Start < at).Select(piece => (OdtPiece?)piece).LastOrDefault();
                var after = every.Where(piece => piece.End > at).Select(piece => (OdtPiece?)piece).FirstOrDefault();

                Assert.AreEqual(before, OdtDrawn.Before(root, at), $"the piece before {at}");
                Assert.AreEqual(after, OdtDrawn.After(root, at), $"the piece after {at}");

                foreach (var to in new[] { at, Math.Min(source.Length, at + 1), Math.Min(source.Length, at + 40) })
                {
                    var within = every.Where(piece => !(piece.End < at || piece.Start > to)
                                                      && !(piece.End == at && piece.Kind != OdtPieceKind.Letters && piece.Start != piece.End)
                                                      && !(piece.Start == to && piece.Start != piece.End)).ToList();

                    CollectionAssert.AreEqual(within, OdtDrawn.Within(root, at, to), $"the pieces from {at} to {to}");
                }
            }
        }
    }

    // ── Reading the answers ─────────────────────────────────────────────────

    private static int At(string what) => Document.IndexOf(what, StringComparison.Ordinal);

    private static int Count(string text, string what) => (text.Length - text.Replace(what, string.Empty, StringComparison.Ordinal).Length) / what.Length;

    /// <summary>The document read and worked over as the engine works it over before an edit is asked about it.</summary>
    private static ContentPart Read(string source) =>
        ContentPart.Of(new AstPipeline([new ResolveNames(), new ResolveStyles(), new ReadSpaces(), new NumberLists()]).Run(OdtParser.Parse(source)));

    private static ContentChange Answered(string source, int caret, EditKind kind, string text = "", int? to = null, ExportDocument? pasted = null)
    {
        var state = new EditState(caret);
        if (to is { } end) state = state.Select(Math.Min(caret, end), Math.Abs(end - caret));

        var root = Read(source);
        var edit = new ContentEdit(kind, text, new Landing(state, Laid.Nothing(AvaloniaHandles.Medium), null), default, root, root);
        if (pasted is not null) edit = edit with { PastedAsShown = new Lazy<ExportDocument>(() => pasted) };

        var change = OdtEdits.Instance.Edit(edit);
        Assert.IsNotNull(change, $"ODT answers every key it is asked about, and said nothing of {kind}");

        return change;
    }

    private static string Edited(string source, int caret, EditKind kind, string text = "", int? to = null)
    {
        var state = WrittenState.Of(source, caret);
        if (to is { } end) state = state.Select(Math.Min(caret, end), Math.Abs(end - caret));

        return state.OnceWritten(Answered(source, caret, kind, text, to)).Document.ToString();
    }

    /// <summary><paramref name="source"/> with the key pressed at <paramref name="caret"/> — what it leaves, and where the caret stands.</summary>
    private static WrittenState EditedState(string source, int caret, EditKind kind, string text = "") =>
    WrittenState.Of(source, caret).OnceWritten(Answered(source, caret, kind, text));

    /// <summary>The sample with an empty paragraph written shut before its last, and the one place that paragraph holds: where its tag shuts.</summary>
    private static (string Source, int Shut) WithAnEmptyParagraphShut()
    {
        const string empty = "<text:p text:style-name=\"Text_20_body\"/>";
        var source = Document.Replace("<text:p text:style-name=\"P2\">", empty + "<text:p text:style-name=\"P2\">", StringComparison.Ordinal);

        return (source, source.IndexOf(empty, StringComparison.Ordinal) + empty.Length - 2);
    }

    /// <summary>That <paramref name="source"/> reads as XML with nothing wrong in it, and as an XML reader reads it.</summary>
    private static void Wellformed(string source)
    {
        var trouble = OdtParser.Parse(source).SelfAndDescendants().Select(node => node.Trouble).OfType<string>().ToList();
        Assert.AreEqual(0, trouble.Count, string.Join("\n", trouble) + "\n" + source);

        foreach (var part in source.Split("<?xml", StringSplitOptions.RemoveEmptyEntries))
            System.Xml.Linq.XDocument.Parse("<?xml" + part);
    }

    [TestMethod]
    public void TypingAKeyAtATime_AfterTwoSpaces_GoesOnWhereTheCaretWasLeft()
    {
        var source = Document;
        var caret = At("First point") + "First point".Length;

        foreach (var key in "with  two spaces.")
        {
            var state = WrittenState.Of(source, caret);
            var change = Answered(source, caret, EditKind.Typing, key.ToString());
            var made = state.OnceWritten(change);

            source = made.Document.ToString();
            caret = made.Caret;
        }

        StringAssert.Contains(source, "First pointwith<text:s/><text:s/>two spaces.</text:p>", source);
    }
}
