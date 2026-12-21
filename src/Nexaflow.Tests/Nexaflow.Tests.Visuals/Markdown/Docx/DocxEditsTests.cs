using System.Text.RegularExpressions;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Engine.Docx;
using Nexaflow.Markdown.Engine.Editing;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Markdown.Docx;

/// <summary>
/// What a key means in a Word document: words written where the caret is and spelled as markup spells them, paragraphs ended and joined as
/// Word ends and joins them, formatting set by cutting runs — and the markup nobody types left as it was.
/// </summary>
[TestClass]
[CoversNode("docx-editing")]
public class DocxEditsTests
{
    private const string W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";

    /// <summary>A package holding only <paramref name="body"/> as its document's body.</summary>
    internal static string Package(string body) =>
        DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true) + $"<w:document xmlns:w=\"{W}\"><w:body>{body}</w:body></w:document>";

    /// <summary>The document read and worked over as the language entry works it over, as the edit is told it.</summary>
    private static ContentPart Root(string text)
    {
        var tree = DocxParser.Parse(text);
        foreach (var stage in (IAstStage[])[DocxNaming.Instance, DocxReadPackage.Instance, DocxFormatting.Instance, DocxFields.Instance, DocxBlocks.Instance])
            tree = stage.Run(tree);

        return ContentPart.Of(tree);
    }

    /// <summary>The document <paramref name="kind"/> at <paramref name="caret"/> makes — over the stretch to <paramref name="to"/>, where one is picked out.</summary>
    private static string Edited(string text, int caret, EditKind kind, string typed = "", int? to = null) =>
        Made(text, caret, kind, typed, to).Document.ToString();

    /// <summary>The document and caret <paramref name="kind"/> at <paramref name="caret"/> leaves — over the stretch to <paramref name="to"/>, where one is picked out.</summary>
    private static WrittenState Made(string text, int caret, EditKind kind, string typed = "", int? to = null)
    {
        var state = WrittenState.Of(text, caret);
        if (to is { } end) state = state.Select(Math.Min(caret, end), Math.Abs(end - caret));

        var root = Root(text);
        var change = DocxEdits.Instance.Edit(new ContentEdit(kind, typed, new Landing(state.State, Laid.Nothing(AvaloniaHandles.Medium), null), default, root, root));
        Assert.IsNotNull(change, $"a Word document answers {kind}");

        var spelled = change.Writes.Any(write => write.Meant) ? DocxSpelling.Spell(change) : change;
        Assert.IsNotNull(spelled);

        var made = state.OnceWritten(spelled);
        var edited = made.Document.ToString();
        Assert.AreEqual(edited, DocxParser.Parse(edited).Print(), "what an edit writes reads back as itself");
        Assert.IsFalse(DocxParser.Parse(edited).SelfAndDescendants().Any(node => node.Trouble is not null), $"what an edit writes is markup that reads:\n{edited}");
        return made;
    }

    private static int At(string text, string what, int past = 0) => text.IndexOf(what, StringComparison.Ordinal) + past;

    private static string Words(string text) => DocxParser.Text(text);

    [TestMethod]
    public void Typing_IsWrittenIntoTheWordsWhereTheCaretIs()
    {
        var text = Package("<w:p><w:r><w:rPr><w:b/></w:rPr><w:t>Hello</w:t></w:r></w:p>");
        var edited = Edited(text, At(text, "lo</w:t>"), EditKind.Typing, "X");

        Assert.AreEqual("HelXlo", Words(edited));
        StringAssert.Contains(edited, "<w:rPr><w:b/></w:rPr><w:t>HelXlo</w:t>", "set as the words either side of it");
    }

    [TestMethod]
    public void MarkupsOwnCharacters_AreWrittenAsReferences_AndReadAsTyped()
    {
        var text = Package("<w:p><w:r><w:t>ab</w:t></w:r></w:p>");
        var edited = Edited(text, At(text, "b</w:t>"), EditKind.Pasting, "<&>");

        Assert.AreEqual("a<&>b", Words(edited));
        StringAssert.Contains(edited, "a&lt;&amp;&gt;b");
    }

    [TestMethod]
    public void ASpaceTypedAtTheEdgeOfWords_IsKept()
    {
        var text = Package("<w:p><w:r><w:t>ab</w:t></w:r></w:p>");
        var edited = Edited(text, At(text, "ab</w:t>", 2), EditKind.Typing, " ");

        Assert.AreEqual("ab ", Words(edited));
        StringAssert.Contains(edited, "xml:space=\"preserve\"");
    }

    [TestMethod]
    public void Enter_EndsTheParagraph_AndTheNextGoesOnSetAsThisOneWas()
    {
        var text = Package("<w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr><w:r><w:t>Hello</w:t></w:r></w:p>");
        var edited = Edited(text, At(text, "lo</w:t>"), EditKind.Settling, "\n");

        Assert.AreEqual("Hel\nlo", Words(edited));
        Assert.AreEqual(2, edited.Split("<w:jc w:val=\"center\"/>").Length - 1, "both halves are centred");
    }

    [TestMethod]
    public void Enter_AtAParagraphsEnd_LeavesTheCaretInTheNewOne_WhereWhatIsTypedNextGoes()
    {
        var text = Package("<w:p><w:r><w:t>Hello</w:t></w:r></w:p><w:p><w:r><w:t>After</w:t></w:r></w:p>");
        var entered = Made(text, At(text, "Hello</w:t>", 5), EditKind.Settling, "\n");
        var typed = Edited(entered.Document.ToString(), entered.Caret, EditKind.Typing, "X");

        Assert.AreEqual("Hello\nX\nAfter", Words(typed), "the word typed after Enter starts the paragraph Enter made");
    }

    [TestMethod]
    public void Enter_ThenTyping_AsTheReaderPressesThem_WritesTheWordsIntoTheNewParagraph() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t>Hello</w:t></w:r></w:p><w:p><w:r><w:t>After</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            MarkdownEditorHarness.PlaceCaret(shown, At(text, "Hello</w:t>", 5));
            MarkdownEditorHarness.RaiseKey(shown, Avalonia.Input.Key.Enter);
            MarkdownEditorHarness.Type(shown, "New");

            Assert.AreEqual("Hello\nNew\nAfter", Words(shown.Markdown), "what is typed after Enter starts the paragraph Enter made, none of it lost");
        }, language: "docx");
    });

    [TestMethod]
    public void Tab_ThenTyping_AsTheReaderPressesThem_WritesATabAndTheWordsAfterIt() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t>Hello</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            MarkdownEditorHarness.PlaceCaret(shown, At(text, "Hello</w:t>", 5));
            MarkdownEditorHarness.RaiseKey(shown, Avalonia.Input.Key.Tab);
            MarkdownEditorHarness.Type(shown, "There");

            StringAssert.Contains(shown.Markdown, "<w:tab/>", "Tab writes a tab");
            Assert.AreEqual("Hello\tThere", Words(shown.Markdown), "and what is typed after it follows it");
        }, language: "docx");
    });

    [TestMethod]
    public void Enter_InAHeader_EndsItsParagraph_AndTypingGoesOnInTheNewOne() => UiThread.Run(() =>
    {
        const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var spaces = $"xmlns:w=\"{W}\" xmlns:r=\"{Relationships}\"";
        var text = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
                   + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                   + $"<Relationship Id=\"rId1\" Type=\"{Relationships}/header\" Target=\"header1.xml\"/></Relationships>"
                   + DocxPackageText.Header("/word/header1.xml", DocxPartBytes.Utf8, first: false)
                   + $"<w:hdr {spaces}><w:p><w:r><w:t>letterhead</w:t></w:r></w:p></w:hdr>"
                   + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
                   + $"<w:document {spaces}><w:body><w:p><w:r><w:t>Body</w:t></w:r></w:p>"
                   + "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"rId1\"/></w:sectPr></w:body></w:document>";
        MarkdownEditorHarness.Engine(text, shown =>
        {
            // Into the headers first, as in Word: two presses on one, since the body is what a document opens written in.
            var letterhead = shown.Laid.Root.SelfAndDescendants().First(piece => piece.Words?.Glyphs.Text.Contains("letterhead") == true).Bounds;
            shown.Engine.Input(new ContentPress(new LayoutPoint(letterhead.X + (letterhead.Width / 2), letterhead.Y + (letterhead.Height / 2)), Clicks: 2));
            MarkdownEditorHarness.PlaceCaret(shown, At(text, "letterhead</w:t>", 10));
            MarkdownEditorHarness.RaiseKey(shown, Avalonia.Input.Key.Enter);
            MarkdownEditorHarness.Type(shown, "New");

            var header = shown.Markdown[shown.Markdown.IndexOf("<w:hdr", StringComparison.Ordinal)..shown.Markdown.IndexOf("</w:hdr>", StringComparison.Ordinal)];
            StringAssert.Contains(header, "letterhead</w:t></w:r></w:p><w:p>", "Enter in a header ends the header's paragraph");
            StringAssert.Contains(header, "New", "and what is typed next goes on in the header's new paragraph");

            var drawn = MarkdownEditorHarness.Showing(shown).Split('\n');
            CollectionAssert.Contains(drawn, "New", $"and the page draws it, under the header's first line: {string.Join(" | ", drawn)}");
        }, language: "docx");
    });

    [TestMethod]
    public void APressInTheHeaderOfPageTwo_PutsTheCaretThere_AndTypingKeepsItThere() => UiThread.Run(() =>
    {
        const string Relationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var spaces = $"xmlns:w=\"{W}\" xmlns:r=\"{Relationships}\"";
        var text = DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
                   + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                   + $"<Relationship Id=\"rId1\" Type=\"{Relationships}/header\" Target=\"header1.xml\"/></Relationships>"
                   + DocxPackageText.Header("/word/header1.xml", DocxPartBytes.Utf8, first: false)
                   + $"<w:hdr {spaces}><w:p><w:r><w:t>letterhead</w:t></w:r></w:p></w:hdr>"
                   + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
                   + $"<w:document {spaces}><w:body><w:p><w:r><w:t>One</w:t></w:r></w:p><w:p><w:r><w:br w:type=\"page\"/><w:t>Two</w:t></w:r></w:p>"
                   + "<w:sectPr><w:headerReference w:type=\"default\" r:id=\"rId1\"/></w:sectPr></w:body></w:document>";
        MarkdownEditorHarness.Engine(text, shown =>
        {
            var header = At(text, "letterhead");
            var drawn = shown.Laid.Root.SelfAndDescendants()
                .Where(piece => piece.Words is not null && piece.Part is { } part && part.Start <= header && header < part.End()).OrderBy(piece => piece.Bounds.Y).ToList();
            Assert.AreEqual(2, drawn.Count, "precondition: the header is drawn on both pages");

            var second = drawn[1].Bounds;

            // Into the headers first, as in Word: two presses on one, since the body is what a document opens written in.
            shown.Engine.Input(new ContentPress(new LayoutPoint(second.X + (second.Width / 2), second.Y + (second.Height / 2)), Clicks: 2));
            shown.Engine.Input(new ContentRelease());
            shown.Engine.Input(new ContentPress(new LayoutPoint(second.X + (second.Width / 2), second.Y + (second.Height / 2))));
            shown.Engine.Input(new ContentRelease());

            bool OnPageTwo(LayoutRect caret) => caret.Y >= second.Y - 1 && caret.Y <= second.Bottom + 1;
            Assert.IsTrue(OnPageTwo(shown.Engine.CaretsShown()[0]), $"the caret stands where it was put, in page two's header: {shown.Engine.CaretsShown()[0]} for {second}");

            shown.Engine.Input(new ContentText("X"));
            Assert.IsTrue(shown.Reread(TimeSpan.FromSeconds(10)));
            Assert.IsTrue(OnPageTwo(shown.Engine.CaretsShown()[0]), $"and stays there as it is typed in: {shown.Engine.CaretsShown()[0]} for {second}");

            shown.Engine.Input(new ContentKey(EditingKey.Left, HeldKeys.None));
            Assert.IsTrue(OnPageTwo(shown.Engine.CaretsShown()[0]), $"and as it is moved along it: {shown.Engine.CaretsShown()[0]} for {second}");
        }, language: "docx");
    });

    [TestMethod]
    public void ShiftWithTheArrows_PicksOutLetters_AndWithControlWords() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t>Say Hello</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            MarkdownEditorHarness.PlaceCaret(shown, At(text, "Hello</w:t>", 5));
            shown.Engine.Input(new ContentKey(EditingKey.Left, HeldKeys.Shift));
    Assert.AreEqual("o", MarkdownEditorHarness.Picked(shown).Text, "Shift+Left picks out the letter before the caret");
            shown.Engine.Input(new ContentKey(EditingKey.Left, HeldKeys.Shift));
            Assert.AreEqual("lo", MarkdownEditorHarness.Picked(shown).Text, "and again, the one before that: what was picked out backwards grows at its start");

            MarkdownEditorHarness.PlaceCaret(shown, At(text, "Hello</w:t>", 5));
            shown.Engine.Input(new ContentKey(EditingKey.Left, HeldKeys.Shift | HeldKeys.Control));
            Assert.AreEqual("Hello", MarkdownEditorHarness.Picked(shown).Text, "Shift+Ctrl+Left picks out the word before it");
        }, language: "docx");
    });

    [TestMethod]
    public void TheWordsDrawn_AreWhatASearchReads_NotTheXml() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t>Say </w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>Hello</w:t><w:tab/></w:r></w:p><w:p><w:r><w:t>again</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            var words = shown.Engine.DrawnWords;
            Assert.AreEqual("Say Hello\t\nagain", words.Text, "each paragraph a line of what it draws, a tab as a tab");

            var found = words.Every(drawn => drawn.IndexOf("Hello", StringComparison.Ordinal) is var at and >= 0 ? [(at, 5)] : []);
            Assert.AreEqual("Hello", text.Substring(found.Single().Start, found.Single().Length), "found where it was written");
            Assert.AreEqual(0, words.Every(drawn => drawn.IndexOf("w:t", StringComparison.Ordinal) is var at and >= 0 ? [(at, 3)] : []).Count, "markup is never found");
        }, language: "docx");
    });

    [TestMethod]
    public void TheBarsSwitches_OverWordsPickedOut_TurnOnAndOffAgain_KeepingWhatIsPickedOut() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t xml:space=\"preserve\">Hello world here</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            MiniRibbonChoice Control(string id) => shown.Engine.RibbonAtCaret()!.Controls.OfType<MiniRibbonChoice>().Single(control => control.Id == id);

            void Press(string id, string option)
            {
                var ribbon = shown.Engine.RibbonAtCaret()!;
                var choice = ribbon.Controls.OfType<MiniRibbonChoice>().Single(control => control.Id == id);
                ribbon.Use(edit => choice.Chosen(edit, choice.Options.Single(each => each.Id == option)));
            }

            // Words the document held, and words typed into it after it was opened.
            foreach (var typed in new[] { false, true })
            {
                if (typed)
                {
                    var written = shown.Engine.EditedDocument.ToString();
                    MarkdownEditorHarness.PlaceCaret(shown, written.IndexOf("here", StringComparison.Ordinal) + 4);
    shown.Engine.Input(new ContentText(" more"));
                    Assert.IsTrue(shown.Reread(TimeSpan.FromSeconds(10)), "what was typed is laid before the reader picks it out");
                    for (var step = 0; step < 4; step++) shown.Engine.Input(new ContentKey(EditingKey.Left, HeldKeys.Shift));
                }
                else
                {
                    MarkdownEditorHarness.PlaceCaret(shown, At(text, "world"));
                    for (var step = 0; step < 5; step++) shown.Engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Shift));
                }

    var words = typed ? "more" : "world";
                Assert.AreEqual(words, Regex.Replace(MarkdownEditorHarness.Picked(shown).Text, "<[^>]*>", ""), "picked out with the arrows: " + shown.Engine.EditedDocument);
                foreach (var on in new[] { "on", (string?)null })
                    foreach (var (id, option) in new[] { ("docx-bold", "on"), ("docx-italic", "on"), ("docx-strike", "on"), ("docx-underline", "single") })
                    {
                        Press(id, option);
                        Assert.AreEqual(words, Regex.Replace(MarkdownEditorHarness.Picked(shown).Text, "<[^>]*>", ""), $"{id} keeps what is picked out");
                        Assert.AreEqual(on is null ? null : option, Control(id).Current, $"{id} {(on is null ? "off" : "on")} over '{words}'");
                    }
            }
        }, language: "docx");
    });

    [TestMethod]
    public void ARightClick_OffersTheEverydayControls_TheToolbarEveryOne() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t>Hello</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            MarkdownEditorHarness.PlaceCaret(shown, At(text, "Hello", 2));
            var word = shown.Laid.Root.SelfAndDescendants().First(piece => piece.Words is not null).Bounds;
            var clicked = shown.Engine.RibbonAt(new LayoutPoint(word.X + (word.Width / 2), word.Y + (word.Height / 2)))!.Controls.Select(control => control.Id).ToList();
            var docked = shown.Engine.RibbonAtCaret()!.Controls.Select(control => control.Id).ToList();

            foreach (var everyday in new[] { "docx-font", "docx-size", "docx-bold", "docx-italic", "docx-underline", "docx-color", "docx-highlight", "docx-style" })
            {
                CollectionAssert.Contains(clicked, everyday, "a right-click offers what is reached for most");
                CollectionAssert.Contains(docked, everyday);
            }

            foreach (var less in new[] { "docx-strike", "docx-script", "docx-clear", "docx-align", "docx-indent", "docx-outdent", "docx-spacing", "docx-page-break" })
            {
                CollectionAssert.DoesNotContain(clicked, less, "the rest stays on the toolbar");
                CollectionAssert.Contains(docked, less);
            }
        }, language: "docx");
    });

    [TestMethod]
    public void EveryArrowPress_MovesTheCaretWhereItIsSeenToMove_AcrossRunsAndOntoTheNextParagraph() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t>ab</w:t></w:r><w:r><w:rPr><w:b/></w:rPr><w:t>cd</w:t></w:r></w:p><w:p><w:r><w:t>ef</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            MarkdownEditorHarness.PlaceCaret(shown, At(text, "ab</w:t>"));
            var picked = new List<string>();
            for (var press = 0; press < 6; press++)
            {
                shown.Engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Shift));
                picked.Add(MarkdownEditorHarness.Picked(shown).Text);
            }

            // From one run into the next is one press, as it is in a word processor; the paragraph's end is one more, to the next one's start.
            CollectionAssert.AreEqual(new[] { "a", "ab", "abc", "abcd", "abcd", "abcde" }, picked.Select(stretch => Regex.Replace(stretch, "<[^>]*>", "")).ToArray(),
                                      string.Join(" | ", picked));
            StringAssert.Contains(picked[4], "</w:p>", "the fifth press crosses the paragraph's end");
        }, language: "docx");
    });

    [TestMethod]
    public void TypingOverASectionsEnd_JoinsTheParagraphs_IntoMarkupThatReads() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t xml:space=\"preserve\">ph</w:t></w:r></w:p>"
                           + "<w:p><w:pPr><w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/></w:sectPr></w:pPr></w:p>"
                           + "<w:p><w:r><w:lastRenderedPageBreak/><w:t xml:space=\"preserve\">This is</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            foreach (var letters in new[] { 1, 2, 3, 4, 5, 6 })
            {
                shown.Engine.EditedDocument = new EditedDocument(text);
                MarkdownEditorHarness.PlaceCaret(shown, At(text, "ph</w:t>", 1));
                for (var step = 0; step < letters; step++) shown.Engine.Input(new ContentKey(EditingKey.Right, HeldKeys.Shift));
    var picked = MarkdownEditorHarness.Picked(shown);
                Assert.AreEqual(picked.Text.Count(letter => letter == '<'), picked.Text.Count(letter => letter == '>'), $"{letters} step(s) along end between letters, never inside a tag: '{picked.Text}'");
                shown.Engine.Input(new ContentText("a b"));

                var edited = shown.Engine.EditedDocument.ToString();
                Assert.IsFalse(DocxParser.Parse(edited).SelfAndDescendants().Any(node => node.Trouble is not null),
                               $"{letters} letter(s) picked — '{picked.Text}' — typed over reads:\n{edited[edited.IndexOf("<w:body>", StringComparison.Ordinal)..]}");
            }
        }, language: "docx");
    });

    [TestMethod]
    public void TwoPressesOnAWord_PickItOut() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t>Say Hello there</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            var words = shown.Laid.Root.SelfAndDescendants().First(piece => piece.Words?.Glyphs.Text.Contains("Hello") == true);
            var hello = words.Words!.Glyphs.Text.IndexOf("Hello", StringComparison.Ordinal);
            var box = words.Words.Glyphs.Covers(default, hello, 5);
            var at = new LayoutPoint(words.Bounds.Left + box.X + (box.Width / 2), words.Bounds.Top + box.Y + (box.Height / 2));

            shown.Engine.Input(new ContentPress(at));
            shown.Engine.Input(new ContentPress(at, Clicks: 2));

            Assert.IsNull(shown.Engine.State.Raw, "a Word document is never shown as its markup");
            Assert.AreEqual("Hello", MarkdownEditorHarness.Picked(shown).Text, "two presses on a word pick it out — never open the document as its markup");
        }, language: "docx");
    });

    [TestMethod]
    public void TwoPressesOnAWordOfAFormula_PickItOut() => UiThread.Run(() =>
    {
        var text = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                   + $"<w:document xmlns:w=\"{W}\" xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><w:body>"
                   + "<w:p><m:oMath><m:r><m:t>hypotenuse</m:t></m:r></m:oMath></w:p></w:body></w:document>";
        MarkdownEditorHarness.Engine(text, shown =>
        {
            var drawn = shown.Laid.Root.SelfAndDescendants().Where(piece => piece.Words is not null && piece.Bounds.Width > 0).ToList();
            var middle = drawn[drawn.Count / 2].Bounds;
            var at = new LayoutPoint(middle.X + (middle.Width / 2), middle.Y + (middle.Height / 2));

            shown.Engine.Input(new ContentPress(at));
            shown.Engine.Input(new ContentPress(at, Clicks: 2));

            Assert.AreEqual((At(text, "hypotenuse"), At(text, "hypotenuse", 10)), (shown.Current.SelectionStart, shown.Current.SelectionStart + shown.Current.SelectionLength),
                $"two presses on a word of a formula pick out the word, as they do in a sentence; {drawn.Count} pieces drawn");
        }, language: "docx");
    });

    [TestMethod]
    public void TabEnterAndABreak_InAnEquationsWords_WriteNothing_WhereLettersStillGo()
    {
        var text = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                   + $"<w:document xmlns:w=\"{W}\" xmlns:m=\"http://schemas.openxmlformats.org/officeDocument/2006/math\"><w:body>"
                   + "<w:p><m:oMath><m:r><m:t>dS</m:t></m:r></m:oMath></w:p></w:body></w:document>";
        var at = At(text, "dS</m:t>", 1);

        foreach (var (kind, typed) in new[] { (EditKind.Tabbing, ""), (EditKind.Settling, "\n"), (EditKind.Breaking, "") })
            Assert.AreEqual(text, Edited(text, at, kind, typed), $"{kind} in an equation's words");

        StringAssert.Contains(Edited(text, at, EditKind.Typing, "x"), "<m:t>dxS</m:t>");
    }

    [TestMethod]
    public void ADragAcrossWords_PicksOutTheLettersItCrosses_AcrossParagraphs() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t>Say Hello there</w:t></w:r></w:p><w:p><w:r><w:t>Next line</w:t></w:r></w:p>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            // Just inside the leading or trailing edge of a letter of a word, where a press lands before or after it.
            LayoutPoint Edge(string word, int letter, bool trailing)
            {
                var piece = shown.Laid.Root.SelfAndDescendants().First(drawn => drawn.Words?.Glyphs.Text.Contains(word) == true);
                var box = piece.Words!.Glyphs.Covers(default, piece.Words.Glyphs.Text.IndexOf(word, StringComparison.Ordinal) + letter, 1);
                return new LayoutPoint(piece.Bounds.Left + (trailing ? box.Right - 1 : box.X + 1), piece.Bounds.Top + box.Y + (box.Height / 2));
            }

            (int Start, int End) Picked() => (shown.Current.SelectionStart, shown.Current.SelectionStart + shown.Current.SelectionLength);

            shown.Engine.Input(new ContentPress(Edge("Hello", 0, trailing: false)));
            shown.Engine.Input(new ContentDrag(Edge("there", 1, trailing: true)));
            shown.Engine.Input(new ContentRelease());
            Assert.AreEqual((At(text, "Hello"), At(text, "there", 2)), Picked(), "a drag picks out from the letter pressed to the letter let go over");

            // Pressed outside what is picked out — inside it, a drag carries it — a drag runs on into the next paragraph.
            shown.Engine.Input(new ContentPress(Edge("Say", 0, trailing: false)));
            shown.Engine.Input(new ContentDrag(Edge("line", 3, trailing: true)));
            shown.Engine.Input(new ContentRelease());
            Assert.AreEqual((At(text, "Say"), At(text, "line", 4)), Picked(), "and on into the next paragraph");
        }, language: "docx");
    });

    [TestMethod]
    public void Enter_LeavesTheSectionAParagraphEnds_WithItsSecondHalf()
    {
        var text = Package("<w:p><w:pPr><w:sectPr><w:cols w:num=\"2\"/></w:sectPr></w:pPr><w:r><w:t>Hello</w:t></w:r></w:p><w:p/>");
        var edited = Edited(text, At(text, "lo</w:t>"), EditKind.Settling, "\n");

        Assert.AreEqual(1, edited.Split("<w:sectPr>").Length - 1, "the section is ended once");
        Assert.IsTrue(edited.IndexOf("<w:sectPr>", StringComparison.Ordinal) > edited.IndexOf("Hel", StringComparison.Ordinal), "by the second half");
    }

    [TestMethod]
    public void Backspace_AtAParagraphsStart_JoinsIt_SetAsTheSecondWas()
    {
        var text = Package("<w:p><w:pPr><w:jc w:val=\"right\"/></w:pPr><w:r><w:t>One</w:t></w:r></w:p><w:p><w:pPr><w:jc w:val=\"center\"/></w:pPr><w:r><w:t>Two</w:t></w:r></w:p>");
        var edited = Edited(text, At(text, "Two"), EditKind.Erasing);

        Assert.AreEqual("OneTwo", Words(edited));
        StringAssert.Contains(edited, "center");
        Assert.IsFalse(edited.Contains("right", StringComparison.Ordinal), "what is left is set as the paragraph whose end it keeps");
    }

    [TestMethod]
    public void Backspace_TakesBackOneCharacter_AndAtTheStoryStartNothing()
    {
        var text = Package("<w:p><w:r><w:t>Hello</w:t></w:r></w:p>");

        Assert.AreEqual("Helo", Words(Edited(text, At(text, "lo</w:t>"), EditKind.Erasing)));
        Assert.AreEqual(text, Edited(text, At(text, "Hello"), EditKind.Erasing), "nothing comes before the first paragraph");
    }

    [TestMethod]
    public void TypingInAnEmptyParagraph_WritesARunOfItsOwn()
    {
        var text = Package("<w:p><w:r><w:t>One</w:t></w:r></w:p><w:p></w:p>");
        var edited = Edited(text, At(text, "</w:p></w:body>"), EditKind.Typing, "Two");

        Assert.AreEqual("One\nTwo", Words(edited));
    }

    [TestMethod]
    public void TypingInAParagraphWrittenAsOneTag_WritesItAgainWhole()
    {
        var text = Package("<w:p><w:r><w:t>One</w:t></w:r></w:p><w:p/>");
        var edited = Edited(text, At(text, "<w:p/>"), EditKind.Typing, "Two");

        Assert.AreEqual("One\nTwo", Words(edited));
    }

    [TestMethod]
    public void DeletingAParagraphsEnd_BeforeOneWrittenAsOneTag_TakesThatOne_AndKeepsTheEndTag()
    {
        var text = Package("<w:p><w:r><w:t>One</w:t></w:r></w:p><w:p w:rsidR=\"00A\"/><w:p><w:r><w:t>Two</w:t></w:r></w:p>");

        Assert.AreEqual("One\nTwo", Words(Edited(text, At(text, "One</w:t>", 3), EditKind.Deleting)));
    }

    [TestMethod]
    public void TypingOverParagraphEnds_OfEveryKind_LeavesOneParagraph_OpenedOnceAndClosedOnce()
    {
        // Words, an empty paragraph holding only bookmarks, one written as one tag, a section's end, and words again.
        var text = Package("<w:p><w:r><w:t>One</w:t></w:r></w:p>"
                           + "<w:p><w:bookmarkStart w:id=\"0\" w:name=\"x\"/><w:bookmarkEnd w:id=\"0\"/></w:p>"
                           + "<w:p/>"
                           + "<w:p><w:pPr><w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/></w:sectPr></w:pPr></w:p>"
                           + "<w:p><w:r><w:lastRenderedPageBreak/><w:t>Two</w:t></w:r></w:p>");

        Assert.AreEqual("OnXwo", Words(Edited(text, At(text, "One</w:t>", 2), EditKind.Typing, "X", to: At(text, "Two</w:t>", 1))));

        // Stopping in the paragraph before the section's end keeps that end — and the paragraph left is set as the one whose end is kept, the
        // section it ends with it.
        var kept = Edited(text, At(text, "One</w:t>", 2), EditKind.Typing, "X", to: At(text, "<w:p/>", 4));
        Assert.AreEqual("OnX\nTwo", Words(kept));
        StringAssert.Contains(kept, "<w:p><w:pPr><w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/></w:sectPr></w:pPr><w:r><w:t>OnX");
    }

    [TestMethod]
    public void APageBreak_InAParagraphWrittenAsOneTag_WritesItAgainWhole() => UiThread.Run(() =>
    {
        var text = Package("<w:p><w:r><w:t>One</w:t></w:r></w:p><w:p w:rsidR=\"00A\"/>");
        MarkdownEditorHarness.Engine(text, shown =>
        {
            MarkdownEditorHarness.PlaceCaret(shown, At(text, "<w:p w:rsidR", 4));
            var ribbon = shown.Engine.RibbonAtCaret()!;
            ribbon.Use(ribbon.Controls.OfType<MiniRibbonButton>().Single(button => button.Id == "docx-page-break").Pressed);

            var edited = shown.Engine.EditedDocument.ToString();
            StringAssert.Contains(edited, "<w:p w:rsidR=\"00A\"><w:r><w:br w:type=\"page\"/></w:r></w:p>");
            Assert.IsFalse(DocxParser.Parse(edited).SelfAndDescendants().Any(node => node.Trouble is not null), edited);
        }, language: "docx");
    });

    [TestMethod]
    public void ATab_IsWrittenAsTheTabElement()
    {
        var text = Package("<w:p><w:r><w:t>ab</w:t></w:r></w:p>");
        var edited = Edited(text, At(text, "b</w:t>"), EditKind.Tabbing, "\t");

        Assert.AreEqual("a\tb", Words(edited));
        StringAssert.Contains(edited, "<w:tab/>");
    }

    [TestMethod]
    public void CtrlB_SetsWhatIsPickedOutStrong_CuttingTheRunWhereItStartsAndEnds()
    {
        var text = Package("<w:p><w:r><w:t>Hello world</w:t></w:r></w:p>");
        var edited = Edited(text, At(text, "lo w"), EditKind.Emboldening, to: At(text, "lo w", 4));

        Assert.AreEqual("Hello world", Words(edited), "the words are as they were");
        StringAssert.Contains(edited, "<w:rPr><w:b/></w:rPr><w:t xml:space=\"preserve\">lo w</w:t>");

        var again = Edited(edited, At(edited, "lo w"), EditKind.Emboldening, to: At(edited, "lo w", 4));
        StringAssert.Contains(again, "<w:b w:val=\"0\"/>", "where all of it already is, it is set back");
    }

    [TestMethod]
    public void CtrlB_OverEveryWordOfARun_SetsItInPlace_LeavingNoEmptyRuns()
    {
        var text = Package("<w:p><w:r><w:t>Say</w:t></w:r><w:r><w:t xml:space=\"preserve\"> Hello</w:t></w:r></w:p>");
        var edited = Edited(text, At(text, " Hello</w:t>"), EditKind.Emboldening, to: At(text, " Hello</w:t>", 6));

        Assert.AreEqual("Say Hello", Words(edited));
        StringAssert.Contains(edited, "<w:r><w:rPr><w:b/></w:rPr><w:t xml:space=\"preserve\"> Hello</w:t></w:r>", "the run picked out whole is set in place");
        Assert.IsFalse(edited.Contains("<w:t xml:space=\"preserve\"></w:t>", StringComparison.Ordinal), $"no run is left holding nothing:\n{edited}");
    }

    [TestMethod]
    public void DeletingWhatIsPickedOutAcrossParagraphs_JoinsThem()
    {
        var text = Package("<w:p><w:r><w:t>One</w:t></w:r></w:p><w:p><w:r><w:t>Two</w:t></w:r></w:p>");
        var edited = Edited(text, At(text, "ne"), EditKind.Deleting, to: At(text, "Two", 1));

        Assert.AreEqual("Owo", Words(edited));
    }

    [TestMethod]
    public void TheAssistantReadsParagraphs_AndWritesOneAsAReaderWould()
    {
        var text = Package("<w:p><w:r><w:t>One</w:t></w:r></w:p><w:p><w:r><w:rPr><w:i/></w:rPr><w:t>Two</w:t></w:r></w:p>");
        var units = DocxParagraphUnits.Of(text);

        Assert.AreEqual(2, units.Count);
        Assert.AreEqual("One\nTwo", units.Text);

        var change = units.Written(1, 1, "Deux");
        Assert.IsNotNull(change);
        var edited = WrittenState.Of(text, 0).OnceWritten(change).Document.ToString();

        Assert.AreEqual("One\nDeux", Words(edited));
        StringAssert.Contains(edited, "<w:i/></w:rPr><w:t>Deux</w:t>", "set as the words it replaces");
    }
}
