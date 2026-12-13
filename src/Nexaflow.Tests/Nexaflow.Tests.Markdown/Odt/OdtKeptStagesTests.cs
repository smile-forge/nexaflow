using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Odt;

/// <summary>
/// The OpenDocument stages keep what they made of every block the parser hands back as the very block it was (<see cref="OdtKept"/>): worked
/// over change after change with what they kept, a document is what it is worked over from nothing — its notes counted, its lists numbered, its
/// headings promoted and its styles set as they are now — and a block no change reached is worked over as the block it was.
/// </summary>
[TestClass]
[CoversNode("writing-odt")]
public class OdtKeptStagesTests
{
    private const string Namespaces =
        "xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" "
        + "xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\" "
        + "xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\"";

    /// <summary>A document with what is counted through it: footnotes, a list, headings — and an automatic style its blocks are set in.</summary>
    private static readonly string Sample =
        OdtTexts.Styles + "\n"
        + $"<office:document-content {Namespaces}><office:automatic-styles>"
        + "<style:style style:name=\"T1\" style:family=\"text\"><style:text-properties fo:font-weight=\"bold\"/></style:style>"
        + "</office:automatic-styles><office:body><office:text>"
        + "<text:h text:outline-level=\"1\">First heading</text:h>"
        + "<text:p>Opening words<text:note text:note-class=\"footnote\"><text:note-citation/><text:note-body><text:p>One</text:p></text:note-body></text:note></text:p>"
        + "<text:list><text:list-item><text:p>Apples</text:p></text:list-item><text:list-item><text:p>Pears</text:p></text:list-item></text:list>"
        + "<text:p>A <text:span text:style-name=\"T1\">bold</text:span> word<text:note text:note-class=\"footnote\"><text:note-citation/><text:note-body><text:p>Two</text:p></text:note-body></text:note></text:p>"
        + "<table:table><table:table-column/><table:table-row><table:table-cell><text:p>In a cell<text:note text:note-class=\"endnote\"><text:note-citation/><text:note-body><text:p>End</text:p></text:note-body></text:note></text:p></table:table-cell></table:table-row></table:table>"
        + "<text:h text:outline-level=\"2\">Second heading</text:h>"
        + "<text:list><text:list-item><text:p>Plums</text:p></text:list-item></text:list>"
        + "<text:p>Last <text:span text:style-name=\"T1\">words</text:span></text:p>"
        + "</office:text></office:body></office:document-content>";

    /// <summary>Changes made one after another, each saying what it does.</summary>
    private static readonly (string What, Func<string, string> Change)[] Changes =
    [
        ("letters typed into the opening words", text => text.Replace("Opening words", "Opening wordsxyz")),
        ("a footnote added before every other, so every later note is counted on by one",
            text => text.Replace("<text:h text:outline-level=\"1\">First heading</text:h>",
                "<text:h text:outline-level=\"1\">First heading</text:h><text:p>New<text:note text:note-class=\"footnote\"><text:note-citation/><text:note-body><text:p>Zero</text:p></text:note-body></text:note></text:p>")),
        ("an item added to the first list", text => text.Replace("<text:p>Pears</text:p></text:list-item>", "<text:p>Pears</text:p></text:list-item><text:list-item><text:p>Figs</text:p></text:list-item>")),
        ("the first heading made a paragraph", text => text.Replace("<text:h text:outline-level=\"1\">First heading</text:h>", "<text:p>First heading</text:p>")),
        ("a paragraph split in two", text => text.Replace("A <text:span", "A </text:p><text:p><text:span")),
        ("the two joined again", text => text.Replace("A </text:p><text:p><text:span", "A <text:span")),
        ("the automatic style every bold word is set in changed", text => text.Replace("fo:font-weight=\"bold\"", "fo:font-style=\"italic\"")),
        ("a letter typed into the last words", text => text.Replace("Last ", "Lastly ")),
        ("a letter typed into a list's item", text => text.Replace("Apples", "Applesx")),
        ("a letter typed into a note", text => text.Replace("<text:p>One</text:p>", "<text:p>Ones</text:p>")),
        ("a letter typed into a heading", text => text.Replace("Second heading", "Second headings")),
        ("a letter typed into a table's cell", text => text.Replace("In a cell", "In a cellx")),
        ("an item taken out of the first list", text => text.Replace("<text:list-item><text:p>Pears</text:p></text:list-item>", string.Empty)),
        ("a heading put in before the second", text => text.Replace("<text:h text:outline-level=\"2\">", "<text:h text:outline-level=\"1\">Put in</text:h><text:h text:outline-level=\"2\">")),
        ("a note taken out", text => text.Replace("word<text:note text:note-class=\"footnote\"><text:note-citation/><text:note-body><text:p>Two</text:p></text:note-body></text:note>", "word")),
    ];

    private static IAstStage[] Stages(StageMemory? memory) =>
    [
        new ResolveNames(memory), new ResolveStyles(memory), new ReadSpaces(memory), new NumberLists(memory), new PromoteHeadings(memory),
        new FindPictures(null, memory), new ReadChanges(memory),
    ];

    private static ContentNode Worked(ContentNode read, StageMemory? memory) => new AstPipeline(Stages(memory)).Run(read);

    [TestMethod]
    public void EveryChangeInTurn_WorkedOverWithWhatWasKept_IsTheDocumentWorkedOverFromNothing()
    {
        var parse = OdtParser.Parsing();
        var memory = new StageMemory();
        var text = Sample;

        Assert.AreEqual(Shape(Worked(OdtParser.Parse(text), null)), Shape(Worked(parse(text).Tree, memory)), "the document as first read");

        foreach (var (what, change) in Changes)
        {
            var changed = change(text);
            Assert.AreNotEqual(text, changed, $"{what} changes nothing: the sample no longer holds what it changes");
            text = changed;

            Assert.AreEqual(Shape(Worked(OdtParser.Parse(text), null)), Shape(Worked(parse(text).Tree, memory)), what);
        }
    }

    [TestMethod]
    public void EveryChangeInTurn_EachStageToldWhatChanged_IsTheDocumentWorkedOverFromNothing()
    {
        var parse = OdtParser.Parsing();
        var memory = new StageMemory();
        var text = Sample;

        Told(parse(text), memory);

        foreach (var (what, change) in Changes)
        {
            text = change(text);
            var told = Told(parse(text), memory);

            // A letter typed changes what every stage made only in the block it was typed in, so each says so to the next, down to the builder.
            if (what.StartsWith("a letter typed", StringComparison.Ordinal)) Assert.IsNotNull(told.Change, $"{what}: what changed is told through every stage");

            Assert.AreEqual(text, told.Tree.Print(), $"{what}: prints as written");
            Assert.AreEqual(Shape(Worked(OdtParser.Parse(text), null)), Shape(told.Tree), what);
        }
    }

    [TestMethod]
    public void ABlockAfterALetterTyped_EachStageToldWhatChanged_IsTheBlockItWas()
    {
        var parse = OdtParser.Parsing();
        var memory = new StageMemory();

        var before = Blocks(Told(parse(Sample), memory).Tree);
        var after = Blocks(Told(parse(Sample.Replace("Opening words", "Opening wordsxyz")), memory).Tree);

        Assert.AreEqual(before.Count, after.Count);
        for (var at = 0; at < before.Count; at++)
            if (at == 1) Assert.AreNotSame(before[at], after[at], "the block written in is worked over again");
            else Assert.AreSame(before[at], after[at], $"block {at}, its notes and lists counted from what they were, is the block it was");
    }

    /// <summary>What the stages make of what a parse read, each told what the one before it changed — as the engine runs them.</summary>
    private static StagedTree Told(ContentParse read, StageMemory memory)
    {
        var staged = new StagedTree(read.Tree, read.Change);
        foreach (var stage in Stages(memory)) staged = stage.Run(staged.Tree, staged.Change);
        return staged;
    }

    [TestMethod]
    public void ABlockNoChangeReached_IsWorkedOverAsTheBlockItWas()
    {
        var parse = OdtParser.Parsing();
        var memory = new StageMemory();

        var before = Blocks(Worked(parse(Sample).Tree, memory));
        var after = Blocks(Worked(parse(Sample.Replace("Last ", "Lastly ")).Tree, memory));

        Assert.AreEqual(before.Count, after.Count);
        for (var at = 0; at < before.Count - 1; at++) Assert.AreSame(before[at], after[at], $"block {at}, before the change");
        Assert.AreNotSame(before[^1], after[^1], "the block written in");
    }

    /// <summary>The text's blocks, as the stages worked them over.</summary>
    private static List<ContentNode> Blocks(ContentNode worked) => [.. ((OdtDocumentNode)worked).Body!.Children.Where(node => node is OdtElementNode)];

    /// <summary>
    /// What a worked-over reading says about every piece of it: its kind, role, where it stands, how wide it is, what is wrong with it, a leaf's text —
    /// and what the stages worked out: an element's name and how it is set, and what a derived piece holds.
    /// </summary>
    private static string Shape(ContentNode tree)
    {
        var said = new StringBuilder();
        void Walk(ContentNode node, int depth)
        {
            said.Append(' ', depth).Append(node.GetType().Name).Append('|').Append(node.Kind).Append('|').Append(node.Role).Append('|').Append(node.IsOrigin)
                .Append('|').Append(node.Offset).Append('|').Append(node.Width).Append('|').Append(node.Trouble);
            if (node.IsLeaf) said.Append('|').Append(node.Text);
            if (node is OdtElementNode element) said.Append('|').Append(element.Name).Append('|').Append(element.Worked);
            if (node.Held is { } held) said.Append('|').Append(held);
            said.Append('\n');
            foreach (var child in node.Children) Walk(child, depth + 1);
        }

        Walk(tree, 0);
        return said.ToString();
    }
}
