using System.Linq;

using Nexaflow.Interaction;
using Nexaflow.IO.Documents;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Export;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Markdown.Export;

/// <summary>
/// A document written as RTF, and read back by the app's own RTF reader: what is worth asserting is that what was written reads as
/// the document it was — the same words, set the same way, in the same blocks — since a reader that agrees is the check that the
/// RTF is well formed, and WordPad and Word read what that reader reads.
/// </summary>
[TestClass]
[CoversNode("rtf-copy")]
public class RtfDocumentWriterTests
{
    private static string Written(params ExportBlock[] blocks) => new RtfDocumentWriter().Written(new ExportDocument(blocks));

    private static ContentNode Read(string rtf) => RtfParser.Parse(rtf);

    private static string Words(string rtf) => DrawnText.Of(Read(rtf)).Text;

    /// <summary>How each run read back that says how it looks is set, with the words it holds.</summary>
    private static (string Words, TextLook Look)[] Looks(string rtf)
    {
        var root = Read(rtf);
        var drawn = DrawnText.Of(root);

        return [.. ContentPart.Of(root).SelfAndDescendants()
            .Where(part => part.Kind == MarkdownKinds.Styled && part.Node.HeldAs(MarkdownRoles.Typeset) is TextLook)
            .Select(part => (Within(drawn, part), (TextLook)part.Node.HeldAs(MarkdownRoles.Typeset)!))];
    }

    /// <summary>The words drawn from <paramref name="part"/>'s stretch of the document.</summary>
    private static string Within(DrawnText drawn, ContentPart part) => drawn.Within(part.Start, part.Length).Trim('\n');

    [TestMethod]
    public void WordsSetAsTheyLook_ReadBackSetTheSameWay()
    {
        var rtf = Written(new ExportParagraph(
        [
            new ExportText("Plain "),
            new ExportStyled(ExportStyle.Strong, [new ExportText("bold")]),
            new ExportText(" and "),
            new ExportLooked(new TextLook { Font = "Georgia", Ink = 0xFFFF0000, Italic = true }, [new ExportText("red")]),
        ]));

        StringAssert.StartsWith(rtf, @"{\rtf1\ansi");
        StringAssert.Contains(Words(rtf), "Plain bold and red");

        var looks = Looks(rtf);
        Assert.IsTrue(looks.Any(run => run.Words == "bold" && run.Look.Bold), "the strong words are bold");
        Assert.IsTrue(looks.Any(run => run.Words == "red" && run.Look is { Italic: true, Ink: 0xFFFF0000, Font: "Georgia" }),
                      "the run keeps its face, its colour and its slant — each named once in the document's tables");
    }

    [TestMethod]
    public void WordsRtfWouldReadAsItsOwn_AndWordsPastAscii_ReadBackAsTheyWere()
    {
        const string said = @"a {brace} \ slash, café — 😀";

        var rtf = Written(new ExportParagraph([new ExportText(said)]));

        Assert.IsTrue(rtf.All(c => c < 128), "RTF is written in ASCII, whatever it spells");
        StringAssert.Contains(Words(rtf), said);
    }

    [TestMethod]
    public void ParagraphsHeadingsAndBreaks_ReadBackAsTheParagraphsTheyWere()
    {
        var rtf = Written(
            new ExportHeading(1, null, [new ExportText("Title")]),
            new ExportParagraph([new ExportText("one"), new ExportBreak(Hard: true), new ExportText("two")]),
            new ExportParagraph([new ExportText("three")], new ParagraphLook { Align = ParagraphAlign.Centre }));

        var root = Read(rtf);
        var drawn = DrawnText.Of(root);
        var paragraphs = ContentPart.Of(root).SelfAndDescendants()
            .Where(part => part.Kind == MarkdownKinds.Paragraph && Within(drawn, part).Length > 0).ToList();

        CollectionAssert.AreEqual(new[] { "Title", "one\ntwo", "three" }, paragraphs.Select(part => Within(drawn, part)).ToArray(), rtf);
        Assert.AreEqual(ParagraphAlign.Centre, (paragraphs[2].Node.HeldAs(MarkdownRoles.Typeset) as ParagraphLook)?.Align);
        Assert.IsTrue(Looks(rtf).Any(run => run.Words == "Title" && run.Look.Bold && run.Look.Scale > 1) || rtf.Contains(@"\b\fs40 "),
                      "a heading is set large and bold");
    }

    [TestMethod]
    public void ATable_ReadsBackAsItsRowsAndCells()
    {
        var rtf = Written(new ExportTable(
        [
            new ExportRow([new ExportCell([new ExportWords([new ExportText("a")])]), new ExportCell([new ExportWords([new ExportText("b")])])], Head: true),
            new ExportRow([new ExportCell([new ExportWords([new ExportText("c")])]), new ExportCell([new ExportWords([new ExportText("d")])])], Head: false),
        ], Columns: 2));

        var root = Read(rtf);
        var drawn = DrawnText.Of(root);
        var read = ContentPart.Of(root).SelfAndDescendants().ToList();

        Assert.AreEqual(2, read.Count(part => part.Kind == MarkdownKinds.Row), rtf);
        CollectionAssert.AreEqual(new[] { "a", "b", "c", "d" },
                                  read.Where(part => part.Kind == MarkdownKinds.Cell).Select(cell => Within(drawn, cell).Trim()).ToArray());
    }

    [TestMethod]
    public void ALink_IsAFieldThatGoesWhereItWent()
    {
        var rtf = Written(new ExportParagraph([new ExportText("see "), new ExportLink("https://example.com/a b", null, [new ExportText("here")])]));

        StringAssert.Contains(rtf, @"HYPERLINK ""https://example.com/a b""");
        Assert.IsTrue(ContentPart.Of(Read(rtf)).SelfAndDescendants().Any(part => part.Kind == Kinds.Link), "read back as a link");
        StringAssert.Contains(Words(rtf), "see here");
    }

    [TestMethod]
    public void WordsPickedOutOfAnRtfDocument_AreCopiedAsTheDocumentTheyAre() => UiThread.Run(() =>
    {
        const string source = @"{\rtf1\ansi Hello {\b bold} world\par}";
        var shown = new ShownEngine(source, RtfParser.Language);
        var from = source.IndexOf("bold", StringComparison.Ordinal);
        var to = source.IndexOf("rld", StringComparison.Ordinal);
        shown.Engine.Apply(shown.Current.Select(from, to - from), notify: false);

        Assert.IsTrue(shown.Engine.Copied());

        var copy = shown.Copied.Single();
        Assert.AreEqual("bold wo", ContentClipboard.PlainWords(copy));

        var rich = ContentClipboard.RichText(copy);
        StringAssert.Contains(Words(rich), "bold wo", "only the words picked out");
        Assert.IsFalse(Words(rich).Contains("Hello"), "not the words round them");
        Assert.IsTrue(Looks(rich).Any(run => run.Words == "bold" && run.Look.Bold), "set as they were");
        Assert.IsTrue(ContentClipboard.Payload(copy).Contains(DragKinds.Rtf), "on the clipboard as rich text");
    });

    [TestMethod]
    public void AWholeRtfDocumentCopied_IsItsWords_NotWhatItsHeadNames() => UiThread.Run(() =>
    {
        const string source = @"{\rtf1\ansi{\fonttbl{\f0\fswiss Arial;}}{\colortbl;\red255\green0\blue0;}{\info{\title Secret}}\f0 Hello {\cf1 red}\par}";
        var shown = new ShownEngine(source, RtfParser.Language);
        shown.Engine.Apply(shown.Current.Select(0, source.Length), notify: false);

        Assert.IsTrue(shown.Engine.Copied());

        var read = Words(ContentClipboard.RichText(shown.Copied.Single()));
        StringAssert.Contains(read, "Hello red");
        Assert.IsFalse(read.Contains("Arial") || read.Contains("Secret"), read);
    });

    [TestMethod]
    public void MarkdownCopied_GoesOnTheClipboardAsRichTextToo() => UiThread.Run(() =>
    {
        var shown = new ShownEngine("Some **strong** words\n");
        shown.Engine.Apply(shown.Current.Select(0, shown.Current.Document.Length), notify: false);

        Assert.IsTrue(shown.Engine.Copied());

        var rich = ContentClipboard.RichText(shown.Copied.Single());
        Assert.IsTrue(Looks(rich).Any(run => run.Words == "strong" && run.Look.Bold), rich);
    });
}
