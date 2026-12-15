using System.Linq;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Engine.Rtf;
using Nexaflow.Markdown.Export;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown.Rtf;

/// <summary>
/// What a key pressed in an RTF document comes to, written as the engine writes it: RTF says what the key means, what it answers is put
/// through RTF's own spelling where it is words as the reader means them, and the change is made.
///
/// <para>
/// What is worth asserting is the source that comes of it — the words where they were typed and set as the words round them, and
/// everything else exactly as it was written: no group left open, no formatting moved, nothing this reader does not draw changed.
/// </para>
/// </summary>
[TestClass]
[CoversNode("rtf-editing")]
public class RtfEditsTests
{
    private const string Prose = @"{\rtf1\ansi Hello {\b bold} world\par}";

    /// <summary>What RTF makes of <paramref name="kind"/> at <paramref name="caret"/> — over the stretch to <paramref name="to"/>, where one is picked out.</summary>
    private static ContentChange Answered(string rtf, int caret, EditKind kind, string text = "", int? to = null)
    {
        var state = new EditState(caret);
        if (to is { } end) state = state.Select(Math.Min(caret, end), Math.Abs(end - caret));

        var root = ContentPart.Of(RtfParser.Parse(rtf));
        var change = RtfEdits.Instance.Edit(new ContentEdit(kind, text, new Landing(state, Laid.Nothing(AvaloniaHandles.Medium), null), default, root, root));

        Assert.IsNotNull(change, $"RTF answers every key it is asked about, and said nothing of {kind}");
        return change;
    }

    /// <summary>And the document that comes of it, the change spelled where it holds words as the reader means them, then made.</summary>
    private static string Edited(string rtf, int caret, EditKind kind, string text = "", int? to = null)
    {
        var state = WrittenState.Of(rtf, caret);
        if (to is { } end) state = state.Select(Math.Min(caret, end), Math.Abs(end - caret));

        var change = Answered(rtf, caret, kind, text, to);
        var spelled = change.Writes.Any(write => write.Meant) ? RtfSpelling.Spell(change) : change;

        Assert.IsNotNull(spelled);
        return state.OnceWritten(spelled).Document.ToString();
    }

    private static int At(string rtf, string what) => rtf.IndexOf(what, StringComparison.Ordinal);

    // ── Typing ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void Typing_IsWrittenWhereTheCaretIs_SetAsTheWordsEitherSide()
    {
        var edited = Edited(Prose, At(Prose, "ld}"), EditKind.Typing, "X");

        Assert.AreEqual(@"{\rtf1\ansi Hello {\b boXld} world\par}", edited);
        Assert.AreEqual("Hello boXld world", RtfParser.Text(edited));
    }

    [TestMethod]
    public void RtfsOwnCharacters_AreWrittenBehindABackslash_AndReadAsTyped()
    {
        var edited = Edited(Prose, At(Prose, " world"), EditKind.Pasting, @"{a}\b");

        Assert.AreEqual(@"{\rtf1\ansi Hello {\b bold}\{a\}\\b world\par}", edited);
        Assert.AreEqual(@"Hello bold{a}\b world", RtfParser.Text(edited));
    }

    [TestMethod]
    public void ACharacterPastAscii_IsWrittenAsTheCharacterItIs_WithOneStandingInForIt()
    {
        var edited = Edited(Prose, At(Prose, " world"), EditKind.Pasting, "é😀");

        StringAssert.Contains(edited, @"{\uc1\u233?\u-10179?\u-8704?}");
        Assert.AreEqual("Hello boldé😀 world", RtfParser.Text(edited));
    }

    [TestMethod]
    public void WordsWrittenStraightAfterAControlWord_AreNotReadIntoIt()
    {
        const string rtf = @"{\rtf1\ansi x\b0\'e9\par}";

        var edited = Edited(rtf, At(rtf, @"\'e9"), EditKind.Typing, "5");

        Assert.AreEqual(@"{\rtf1\ansi x\b0 5\'e9\par}", edited);
        Assert.AreEqual("x5é", RtfParser.Text(edited));
    }

    [TestMethod]
    public void WhatTheReaderDoesNotDraw_IsWrittenBackExactlyAsItWas()
    {
        const string rtf = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}{\stylesheet{\s1 Heading 1;}}{\info{\author Someone}}" +
                           @"{\header Running head\par}\pard\s1\f0\fs28 Title\par\pard\fs22 Body text.\par}";
        var caret = At(rtf, "text.");

        Assert.AreEqual(rtf.Insert(caret, "plain "), Edited(rtf, caret, EditKind.Pasting, "plain "));
    }

    // ── Taking back ─────────────────────────────────────────────────────────

    [TestMethod]
    public void Backspace_TakesACodeWhole_AndWhatStandsInAfterIt()
    {
        const string rtf = @"{\rtf1\ansi\uc1 caf\u233?\par}";

        var edited = Edited(rtf, At(rtf, @"\par"), EditKind.Erasing);

        Assert.AreEqual(@"{\rtf1\ansi\uc1 caf\par}", edited);
        Assert.AreEqual("caf", RtfParser.Text(edited));
    }

    [TestMethod]
    public void Backspace_PastTheStartOfAGroup_TakesTheCharacterBeforeIt_AndLeavesTheGroup()
    {
        const string rtf = @"{\rtf1\ansi ab{\b cd}\par}";

        Assert.AreEqual(@"{\rtf1\ansi a{\b cd}\par}", Edited(rtf, At(rtf, "cd"), EditKind.Erasing));
    }

    [TestMethod]
    public void Backspace_AtTheStartOfAParagraph_AndDelete_AtTheEndOfOne_JoinIt_ToItsNeighbour()
    {
        const string rtf = @"{\rtf1\ansi one\par two\par}";
        const string joined = @"{\rtf1\ansi onetwo\par}";

        Assert.AreEqual(joined, Edited(rtf, At(rtf, "two"), EditKind.Erasing));
        Assert.AreEqual(joined, Edited(rtf, At(rtf, @"\par two"), EditKind.Deleting));
    }

    [TestMethod]
    public void WhatIsPickedOut_GoesWithoutTheGroupsItCrosses()
    {
        const string rtf = @"{\rtf1\ansi one {\b two} three\par}";

        var edited = Edited(rtf, At(rtf, "ne "), EditKind.Erasing, to: At(rtf, "ree"));

        Assert.AreEqual(@"{\rtf1\ansi o{\b }ree\par}", edited);
        Assert.AreEqual("oree", RtfParser.Text(edited));
    }

    [TestMethod]
    public void TypedOverWhatIsPickedOut_TheWordsTakeItsPlace_SetAsItsFirstCharacterWas()
    {
        const string rtf = @"{\rtf1\ansi one {\b two} three\par}";

        Assert.AreEqual(@"{\rtf1\ansi one {\b 2} three\par}", Edited(rtf, At(rtf, "two"), EditKind.Typing, "2", to: At(rtf, "} three")));
    }

    [TestMethod]
    public void AnEdit_ThatWouldTakeTheEndOfACell_IsRefused()
    {
        const string rtf = @"{\rtf1\ansi\trowd\cellx1000\cellx2000\pard\intbl A\cell B\cell\row\pard After\par}";

        Assert.AreEqual(0, Answered(rtf, At(rtf, @"A\cell"), EditKind.Erasing, to: At(rtf, @"B\cell") + 1).Writes.Count);
        Assert.AreEqual(0, Answered(rtf, At(rtf, "B"), EditKind.Erasing).Writes.Count);
    }

    // ── Paragraphs ──────────────────────────────────────────────────────────

    [TestMethod]
    public void Enter_EndsTheParagraph_AndShiftEnter_BreaksTheLineInsideIt()
    {
        var caret = At(Prose, "lo {");

        Assert.AreEqual(@"{\rtf1\ansi Hel\par lo {\b bold} world\par}", Edited(Prose, caret, EditKind.Settling, "\n"));
        Assert.AreEqual(@"{\rtf1\ansi Hel\line lo {\b bold} world\par}", Edited(Prose, caret, EditKind.Breaking, "\n"));
    }

    [TestMethod]
    public void Enter_InsideALinksWords_EndsNothing()
    {
        const string rtf = @"{\rtf1\ansi See {\field{\*\fldinst{HYPERLINK ""https://example.com""}}{\fldrslt{\ul Example}}} now.\par}";

        Assert.AreEqual(0, Answered(rtf, At(rtf, "Example") + 2, EditKind.Settling, "\n").Writes.Count);
    }

    [TestMethod]
    public void PastedParagraphs_AreParagraphsOfTheDocument()
    {
        Assert.AreEqual(@"{\rtf1\ansi Hello a\par b{\b bold} world\par}", Edited(Prose, At(Prose, "{\\b"), EditKind.Pasting, "a\nb"));
    }

    // ── Strong and emphasised ───────────────────────────────────────────────

    [TestMethod]
    public void CtrlB_SetsWhatIsPickedOutStrong_InAGroupOfItsOwn_AndItStaysPickedOut()
    {
        const string rtf = @"{\rtf1\ansi plain words\par}";
        var state = WrittenState.Of(rtf, 0).Select(At(rtf, "words"), 5);

        var change = Answered(rtf, At(rtf, "words"), EditKind.Emboldening, to: At(rtf, "words") + 5);
        var made = state.OnceWritten(change);

        Assert.AreEqual(@"{\rtf1\ansi plain {\b words}\par}", made.Document.ToString());
        Assert.IsNotNull(change.PicksOut);
        Assert.AreEqual("words", made.Document.Slice(change.PicksOut[0].Start, change.PicksOut[0].Length));
    }

    [TestMethod]
    public void CtrlB_OverWhatIsAllStrongAlready_SetsItPlain()
    {
        const string rtf = @"{\rtf1\ansi {\b bold}\par}";

        Assert.AreEqual(@"{\rtf1\ansi {\b b{\b0 old}}\par}", Edited(rtf, At(rtf, "old"), EditKind.Emboldening, to: At(rtf, "old") + 3));
    }

    [TestMethod]
    public void CtrlI_WithNothingPickedOut_SetsTheWordTheCaretIsIn()
    {
        const string rtf = @"{\rtf1\ansi some words here\par}";

        Assert.AreEqual(@"{\rtf1\ansi some {\i words} here\par}", Edited(rtf, At(rtf, "rds"), EditKind.Emphasising));
    }

    // ── Moving and spelling ─────────────────────────────────────────────────

    [TestMethod]
    public void WordsCarried_AreWrittenWhereTheyAreLetGo_AndTakenFromWhereTheyWere()
    {
        const string rtf = @"{\rtf1\ansi one two\par}";
        var root = ContentPart.Of(RtfParser.Parse(rtf));
        var from = At(rtf, "one");
        var to = At(rtf, @"\par");

        var move = new ContentMove([new EditRange(from, 3)], to, new Landing(new EditState(to), Laid.Nothing(AvaloniaHandles.Medium), null), default, root, root);
        var change = RtfEdits.Instance.Move(move);

        Assert.IsNotNull(change);
        Assert.AreEqual(" twoone", RtfParser.Text(WrittenState.Of(rtf, to).OnceWritten(change).Document.ToString()));
    }

    [TestMethod]
    public void WordsAnyoneMeans_AreSpelledAsRtfSpellsThem_WhereverTheyAreWritten()
    {
        var root = ContentPart.Of(RtfParser.Parse(Prose));
        var body = root.SelfAndDescendants().First(part => part.Kind == Kinds.Words);
        var at = At(Prose, " world");

        var change = new ContentChange([ContentWrite.Words(body, at, 0, "{x}\t")], at + 4);
        var spelled = RtfSpelling.Spell(change);

        Assert.IsNotNull(spelled);
        Assert.AreEqual(@"\{x\}\tab ", spelled.Writes.Single().Text);
        Assert.AreEqual(at + 4, spelled.Caret, "where the caret goes is the engine's to say, not the spelling's");

        // Written through the source's parser, the caret stands after what was written for the words.
        Assert.AreEqual(at + 10, WrittenState.Of(Prose, at).OnceRewritten(change, ContentLanguages.For(RtfParser.Language)!)?.Caret);
    }

    [TestMethod]
    [CoversNode("rtf-paste")]
    public void APasteWithALook_IsWrittenAsItLooks_ItsFaceAddedToTheDocumentsTable()
    {
        const string rtf = @"{\rtf1\ansi{\fonttbl{\f0 Arial;}}\f0 Hello world\par}";
        var caret = At(rtf, " world");
        var state = WrittenState.Of(rtf, caret);
        var root = ContentPart.Of(RtfParser.Parse(rtf));
        var shown = new ExportDocument([new ExportParagraph([new ExportStyled(ExportStyle.Strong, [new ExportText("bold")]),
                                                            new ExportLooked(new TextLook { Font = "Georgia" }, [new ExportText("face")])])]);

        var change = RtfEdits.Instance.Edit(new ContentEdit(EditKind.Pasting, "boldface", new Landing(state.State, Laid.Nothing(AvaloniaHandles.Medium), null), default, root, root)
        {
            PastedAsShown = new Lazy<ExportDocument>(() => shown),
        });

        Assert.IsNotNull(change);
        var after = state.OnceWritten(change);
        var written = after.Document.ToString();

        StringAssert.Contains(written, @"{\f1\fnil\fcharset0 Georgia;}}", "the face the paste uses, added to the document's table");
        StringAssert.Contains(written, @"Hello{\b0\i0\ul0\strike0\caps0\nosupersub\cf0\highlight0 {\b bold}{\f1 face}} world", written);
        Assert.AreEqual(written.IndexOf(" world", StringComparison.Ordinal), after.Caret, "the caret after what was pasted");
    }

    [TestMethod]
    [CoversNode("rtf-paste")]
    public void APasteOfWordsAlone_IsWrittenAsTyped()
    {
        const string rtf = @"{\rtf1\ansi Hello\par}";
        var change = Answered(rtf, At(rtf, "\\par"), EditKind.Pasting, "{x}");

        Assert.AreEqual(@"{\rtf1\ansi Hello\{x\}\par}", WrittenState.Of(rtf, 0).OnceWritten(change).Document.ToString());
    }
}
