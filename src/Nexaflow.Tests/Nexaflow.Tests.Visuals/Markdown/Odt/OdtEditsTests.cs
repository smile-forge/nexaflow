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
        var edited = new EditState(Document, caret).Made(change).Document.ToString();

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

    // ── Reading the answers ─────────────────────────────────────────────────

    private static int At(string what) => Document.IndexOf(what, StringComparison.Ordinal);

    private static int Count(string text, string what) => (text.Length - text.Replace(what, string.Empty, StringComparison.Ordinal).Length) / what.Length;

    /// <summary>The document read and worked over as the engine works it over before an edit is asked about it.</summary>
    private static ContentPart Read(string source) =>
        ContentPart.Of(new AstPipeline([new ResolveNames(), new ResolveStyles(), new ReadSpaces(), new NumberLists()]).Run(OdtParser.Parse(source)));

    private static ContentChange Answered(string source, int caret, EditKind kind, string text = "", int? to = null, ExportDocument? pasted = null)
    {
        var state = new EditState(source, caret);
        if (to is { } end) state = state.Select(Math.Min(caret, end), Math.Abs(end - caret));

        var root = Read(source);
        var edit = new ContentEdit(kind, text, new Landing(state, Laid.Nothing(AvaloniaHandles.Medium), -1), default, root, root);
        if (pasted is not null) edit = edit with { PastedAsShown = new Lazy<ExportDocument>(() => pasted) };

        var change = OdtEdits.Instance.Edit(edit);
        Assert.IsNotNull(change, $"ODT answers every key it is asked about, and said nothing of {kind}");

        return change;
    }

    private static string Edited(string source, int caret, EditKind kind, string text = "", int? to = null)
    {
        var state = new EditState(source, caret);
        if (to is { } end) state = state.Select(Math.Min(caret, end), Math.Abs(end - caret));

        return state.Made(Answered(source, caret, kind, text, to)).Document.ToString();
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
            var state = new EditState(source, caret);
            var change = Answered(source, caret, EditKind.Typing, key.ToString());
            var made = state.Made(change);

            source = made.Document.ToString();
            caret = made.Caret;
        }

        StringAssert.Contains(source, "First pointwith<text:s/><text:s/>two spaces.</text:p>", source);
    }
}
