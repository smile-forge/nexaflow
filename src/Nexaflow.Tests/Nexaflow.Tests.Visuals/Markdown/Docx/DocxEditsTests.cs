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
    private static string Edited(string text, int caret, EditKind kind, string typed = "", int? to = null)
    {
        var state = new EditState(text, caret);
        if (to is { } end) state = state.Select(Math.Min(caret, end), Math.Abs(end - caret));

        var root = Root(text);
        var change = DocxEdits.Instance.Edit(new ContentEdit(kind, typed, new Landing(state, Laid.Nothing(AvaloniaHandles.Medium), -1), default, root, root));
        Assert.IsNotNull(change, $"a Word document answers {kind}");

        var spelled = change.Writes.Any(write => write.Meant) ? DocxSpelling.Rewrite(change) : change;
        Assert.IsNotNull(spelled);

        var edited = state.Made(spelled).Document.ToString();
        Assert.AreEqual(edited, DocxParser.Parse(edited).Print(), "what an edit writes reads back as itself");
        Assert.IsFalse(DocxParser.Parse(edited).SelfAndDescendants().Any(node => node.Trouble is not null), $"what an edit writes is markup that reads:\n{edited}");
        return edited;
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
        var edited = new EditState(text, 0).Made(change).Document.ToString();

        Assert.AreEqual("One\nDeux", Words(edited));
        StringAssert.Contains(edited, "<w:i/></w:rPr><w:t>Deux</w:t>", "set as the words it replaces");
    }
}
