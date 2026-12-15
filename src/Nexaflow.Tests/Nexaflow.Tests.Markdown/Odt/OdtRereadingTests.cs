using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Odt;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Odt;

/// <summary>
/// An OpenDocument read again after a change is the document read from nothing — whether the change fell inside one element, which is read
/// again alone, across several, which are read again as the stretch they make, or anywhere else, a tag's own characters, a '&lt;' typed that
/// opens nothing — and a block a change did not reach is the very block it was.
/// </summary>
[TestClass]
[CoversNode("writing-odt")]
public class OdtRereadingTests
{
    private const string Namespaces =
        "xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" "
        + "xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" xmlns:table=\"urn:oasis:names:tc:opendocument:xmlns:table:1.0\"";

    /// <summary>A styles part, a content part with a paragraph, a list, a table and a heading, and a settings part — as the page hands them over.</summary>
    private static readonly string Sample =
        $"<office:document-styles {Namespaces}><office:styles><style:style style:name=\"Big\" style:family=\"paragraph\"/></office:styles></office:document-styles>\n"
        + $"<office:document-content {Namespaces}><office:body><office:text>"
        + "<text:p text:style-name=\"Big\">One &amp; two</text:p>"
        + "<text:list><text:list-item><text:p>Item</text:p></text:list-item></text:list>"
        + "<table:table><table:table-row><table:table-cell><text:p>In a cell<text:s/></text:p></table:table-cell></table:table-row></table:table>"
        + "<text:h text:outline-level=\"1\">Three<text:line-break/></text:h>"
        + "</office:text></office:body></office:document-content>\n"
        + "<office:document-settings xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\"><office:settings/></office:document-settings>";

    private static readonly string[] Typed = ["x", "<", ">", "&", "</text:p>", "</text:p><text:p>", "<text:p/>"];

    [TestMethod]
    public void EveryLetterTypedAnywhereReadsAsTheDocumentReadFromNothing()
    {
        for (var at = 0; at <= Sample.Length; at++)
            foreach (var typed in Typed)
                Same(Sample, Sample.Insert(at, typed), $"'{typed}' typed at {at}");
    }

    [TestMethod]
    public void EveryLetterTakenAwayAnywhereReadsAsTheDocumentReadFromNothing()
    {
        for (var at = 0; at < Sample.Length; at++)
        {
            Same(Sample, Sample.Remove(at, 1), $"the letter at {at} taken away");
            if (at + 12 <= Sample.Length) Same(Sample, Sample.Remove(at, 12), $"twelve letters from {at} taken away");
        }
    }

    [TestMethod]
    public void ReadInPlace_EveryChangeAnywhereReadsAsTheDocumentReadFromNothing()
    {
        var read = OdtParser.InPlace();
        var before = read(Whole(Sample)).Tree;

        for (var at = 0; at <= Sample.Length; at++)
        {
            foreach (var typed in Typed)
            {
                var after = Sample.Insert(at, typed);
                var again = read(Again(after, before, at, at, typed.Length)).Tree;
                Assert.AreEqual(Shape(OdtParser.Parse(after)), Shape(again), $"'{typed}' typed at {at}, read in place");
            }

            if (at == Sample.Length) continue;

            var taken = Sample.Remove(at, 1);
            var without = read(Again(taken, before, at, at + 1, -1)).Tree;
            Assert.AreEqual(Shape(OdtParser.Parse(taken)), Shape(without), $"the letter at {at} taken away, read in place");
        }
    }

    [TestMethod]
    public void TheSampleDocument_ReadAgainAfterAChangeAnywhere_IsTheDocumentReadFromNothing()
    {
        var sample = OdtTexts.Document;

        for (var at = 0; at <= sample.Length; at += 7)
        {
            Same(sample, sample.Insert(at, "q"), $"'q' typed at {at}");
            if (at < sample.Length) Same(sample, sample.Remove(at, 1), $"the letter at {at} taken away");
        }
    }

    [TestMethod]
    public void ReadAStretchOfBlocksAtATime_TheBlocksReadBeforeKept_ItIsTheDocumentReadWhole()
    {
        var read = OdtParser.InPlace();
        var whole = Shape(OdtParser.Parse(Sample));

        for (var stretch = 1; stretch < Sample.Length; stretch += 5)
        {
            var first = read(Stopping(Sample, stretch));
            if (stretch < 40) Assert.IsNotNull(first.ReadTo, $"read {stretch} characters of blocks, the reading stops short");

            var (tree, readTo) = (first.Tree, first.ReadTo);
            while (readTo is { } to)
            {
                var on = read(new ContentStretch(ContentDocument.Of(Sample), 0, Sample.Length, ends: true, softMaxLength: stretch) { ReadingOn = (tree, to) });
                Assert.IsNotNull(on.Change, "reading on says what it added");
                Assert.IsTrue(on.ReadTo is null || on.ReadTo > to, "reading on reads further");

                var (before, after) = (Blocks(tree), Blocks(on.Tree));
                for (var block = 0; block < before.Count; block++) Assert.AreSame(before[block], after[block], "a block read before is the block it was");

                (tree, readTo) = (on.Tree, on.ReadTo);
            }

            Assert.AreEqual(Sample, tree.Print(), $"read {stretch} characters of blocks at a time");
            Assert.AreEqual(whole, Shape(tree), $"read {stretch} characters of blocks at a time");
        }
    }

    [TestMethod]
    public void ReadOnlySoFar_ThenChangedAnywhere_ReadsOnAsTheDocumentReadFromNothing()
    {
        var read = OdtParser.InPlace();
        var first = read(Stopping(Sample, 30));
        Assert.IsNotNull(first.ReadTo);

        for (var at = 0; at <= Sample.Length; at++)
        {
            foreach (var typed in Typed)
            {
                var after = Sample.Insert(at, typed);
                var again = read(Again(after, first.Tree, at, at, typed.Length));
                if (at > first.ReadTo) Assert.AreEqual(first.ReadTo, again.ReadTo, $"'{typed}' typed past where the reading stopped reads nothing");

                Assert.AreEqual(Shape(OdtParser.Parse(after)), Shape(ReadToTheEnd(read, after, again)), $"'{typed}' typed at {at}, read on");
            }

            if (at + 6 > Sample.Length) continue;

            var taken = Sample.Remove(at, 6);
            var without = read(Again(taken, first.Tree, at, at + 6, -6));
            Assert.AreEqual(Shape(OdtParser.Parse(taken)), Shape(ReadToTheEnd(read, taken, without)), $"six letters from {at} taken away, read on");
        }
    }

    /// <summary>All of <paramref name="text"/> handed to a reading that stops once it has read <paramref name="stretch"/> characters of the text's blocks.</summary>
    private static ContentStretch Stopping(string text, int stretch) => new(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: stretch);

    /// <summary><paramref name="read"/>, a reading of <paramref name="text"/>, read on a stretch of blocks at a time to its end.</summary>
    private static ContentNode ReadToTheEnd(Func<ContentStretch, ContentParse> parse, string text, ContentParse read)
    {
        while (read.ReadTo is { } to)
            read = parse(new ContentStretch(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: 30) { ReadingOn = (read.Tree, to) });

        return read.Tree;
    }

    /// <summary>All of <paramref name="text"/> as the engine hands it to its parser the first time: where its characters are held.</summary>
    private static ContentStretch Whole(string text) => new(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: int.MaxValue);

    /// <summary>All of <paramref name="text"/> read again after a change: what it was read as, and where the change wrote.</summary>
    private static ContentStretch Again(string text, ContentNode before, int from, int to, int by) =>
        new(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: int.MaxValue) { ReadBefore = before, WrittenSince = (from, to, by) };

    [TestMethod]
    public void ChangesOneAfterAnotherKeepReadingAsTheDocumentDoes()
    {
        var parse = OdtParser.Parsing();
        var text = Sample;
        parse(text);

        var middle = text.IndexOf("Item", StringComparison.Ordinal);
        for (var letter = 0; letter < 8; letter++)
        {
            text = text.Insert(middle + letter, letter == 4 ? "</text:p><text:p>" : "y");
            Assert.AreEqual(Shape(OdtParser.Parse(text)), Shape(parse(text).Tree), $"after {letter + 1} change(s)");
        }
    }

    [TestMethod]
    public void ABlockAfterAChangeIsTheBlockItWas()
    {
        var parse = OdtParser.Parsing();
        var before = parse(Sample).Tree;
        var after = parse(Sample.Insert(Sample.IndexOf("One", StringComparison.Ordinal), "Zero ")).Tree;

        var blocksBefore = Blocks(before);
        var blocksAfter = Blocks(after);

        Assert.AreEqual(4, blocksBefore.Count);
        Assert.AreEqual(blocksBefore.Count, blocksAfter.Count);
        Assert.AreNotSame(blocksBefore[0], blocksAfter[0], "the block written in is read again");
        for (var at = 1; at < blocksBefore.Count; at++)
            Assert.AreSame(blocksBefore[at], blocksAfter[at], "a block after it is an origin following the piece before it, so it is the block it was");

        Assert.AreSame(before.Children[0], after.Children[0], "the styles part before the change is the part it was");
        Assert.AreSame(before.Children[^1], after.Children[^1], "the settings part after the change is an origin moved along, the part it was");
    }

    [TestMethod]
    public void AParagraphSplitInTwo_IsReadAsTheTwoParagraphs_TheBlocksRoundThemKept()
    {
        var parse = OdtParser.Parsing();
        var before = parse(Sample).Tree;
        var split = Sample.IndexOf("&amp;", StringComparison.Ordinal);
        var after = parse(Sample.Insert(split, "</text:p><text:p text:style-name=\"Big\">")).Tree;

        var blocksBefore = Blocks(before);
        var blocksAfter = Blocks(after);

        Assert.AreEqual(blocksBefore.Count + 1, blocksAfter.Count);
        for (var at = 1; at < blocksBefore.Count; at++) Assert.AreSame(blocksBefore[at], blocksAfter[at + 1]);
    }

    /// <summary>The text's blocks: the origins three inside the content part.</summary>
    private static List<ContentNode> Blocks(ContentNode tree)
    {
        var content = tree.Children.First(part => part.Kind == OdtKinds.Element && Named(part) == "office:document-content");
        var text = Element(Element(content, "office:body"), "office:text");

        return [.. text.Children.Where(node => node.Kind == OdtKinds.Element)];
    }

    private static ContentNode Element(ContentNode holder, string name) => holder.Children.First(node => node.Kind == OdtKinds.Element && Named(node) == name);

    private static string Named(ContentNode element) => element.Children[0].Part(Roles.Name)?.Text ?? string.Empty;

    private static void Same(string before, string after, string what)
    {
        var parse = OdtParser.Parsing();
        parse(before);
        var reread = parse(after).Tree;

        Assert.AreEqual(after, reread.Print(), what);
        Assert.AreEqual(Shape(OdtParser.Parse(after)), Shape(reread), what);
    }

    /// <summary>What a reading says about every piece of it: its kind, role, whether it is an origin, where it stands, how wide it is, what is wrong with it, a leaf's text.</summary>
    private static string Shape(ContentNode tree)
    {
        var said = new StringBuilder();
        void Walk(ContentNode node, int depth)
        {
            said.Append(' ', depth).Append(node.Kind).Append('|').Append(node.Role).Append('|').Append(node.IsOrigin).Append('|').Append(node.Offset)
                .Append('|').Append(node.Width).Append('|').Append(node.Trouble);
            if (node.IsLeaf) said.Append('|').Append(node.Text);
            said.Append('\n');
            foreach (var child in node.Children) Walk(child, depth + 1);
        }

        Walk(tree, 0);
        return said.ToString();
    }
}
