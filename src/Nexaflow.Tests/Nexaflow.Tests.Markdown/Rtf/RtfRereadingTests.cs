using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Rtf;

/// <summary>
/// An RTF document read again after a change reads again only from the nearest block before it that a reading can start at, and joins on to
/// what it was read as where it reads on as it did: whatever was written, wherever, it reads exactly as the document read from nothing, and
/// every block the change did not reach is the very block it was.
/// </summary>
[TestClass]
[CoversNode("rtf-drawing")]
public class RtfRereadingTests
{
    private const string Sample =
        @"{\rtf1\ansi\ansicpg1252\deff0{\fonttbl{\f0\fswiss Arial;}{\f1\fmodern Courier New;}}{\colortbl ;\red0\green0\blue128;\red200\green0\blue0;}" + "\n" +
        @"\f0\fs24 \pard\sa120{\b First} paragraph with \i italic\i0  words.\par" + "\n" +
        @"\pard\qc Centred {\cf1 blue} and caf\'e9 and 荤? euro.\par" + "\n" +
        @"{\field{\*\fldinst HYPERLINK ""https://example.com""}{\fldrslt a link}} after the link.\par" + "\n" +
        @"\trowd\cellx2000\cellx4000\intbl One\cell Two\cell\row" + "\n" +
        @"\trowd\cellx2000\cellx4000\intbl Three\cell Four\cell\row" + "\n" +
        @"\pard After the table.\par" + "\n" +
        @"{\b Bold across\par paragraphs\par}" + "\n" +
        @"Before a page\page After a page.\par" + "\n" +
        @"\tab Tabbed\line broken\par" + "\n" +
        @"Last words}";

    private static readonly string[] Typed = ["x", " ", "\\", "{", "}", "\\par ", "\\b ", "\\'e9", "\\cell "];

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
            if (at + 7 <= Sample.Length) Same(Sample, Sample.Remove(at, 7), $"seven letters from {at} taken away");
        }
    }

    [TestMethod]
    public void ChangesOneAfterAnotherKeepReadingAsTheDocumentDoes()
    {
        var parse = RtfParser.Parsing();
        var text = Sample;
        parse(text);

        var middle = text.IndexOf("Centred", StringComparison.Ordinal);
        for (var letter = 0; letter < 10; letter++)
        {
            text = letter == 5 ? text.Insert(middle + letter, "\\par ") : letter == 8 ? text.Remove(middle, 3) : text.Insert(middle + letter, "y");
            var read = parse(text);

            Assert.IsNotNull(read.Change, $"after {letter + 1} change(s), it says what it read again");
            Assert.AreEqual(Shape(RtfParser.Parse(text)), Shape(read.Tree), $"after {letter + 1} change(s)");
        }
    }

    [TestMethod]
    public void ABlockTheChangeDidNotReachIsTheBlockItWas()
    {
        var parse = RtfParser.Parsing();
        var before = parse(Sample).Tree;
        var read = parse(Sample.Insert(Sample.IndexOf("Centred", StringComparison.Ordinal) + 3, "x"));
        var after = read.Tree;

        Assert.AreEqual(before.Children.Count, after.Children.Count);
        Assert.AreSame(before.Children[0], after.Children[0], "the paragraph before the change is the block it was");
        Assert.AreNotSame(before.Children[1], after.Children[1], "the paragraph written in is read again");
        for (var at = 2; at < before.Children.Count; at++)
            Assert.AreSame(before.Children[at], after.Children[at], $"block {at}, after the change, is an origin moved along: the block it was");

        Assert.IsNotNull(read.Change);
        Assert.AreSame(before, read.Change.Before);
        Assert.AreEqual(1, read.Change.Children.Count);
        Assert.AreEqual((1, 1, 1), (read.Change.Children[0].At, read.Change.Children[0].Removed, read.Change.Children[0].Inserted),
                        "it says it read again the one block written in");
    }

    [TestMethod]
    public void ALetterTypedInATablesCell_ReadsTheTableAgain_AndEveryBlockAfterItIsTheBlockItWas()
    {
        var parse = RtfParser.Parsing();
        var before = parse(Sample).Tree;
        var after = parse(Sample.Insert(Sample.IndexOf("Three", StringComparison.Ordinal), "x")).Tree;

        var table = Enumerable.Range(0, before.Children.Count).First(at => before.Children[at].Kind == Nexaflow.Markdown.Prose.MarkdownKinds.Table);

        Assert.AreEqual(before.Children.Count, after.Children.Count);
        Assert.AreNotSame(before.Children[table], after.Children[table], "the table written in is read again");
        for (var at = table + 2; at < before.Children.Count; at++)
            Assert.AreSame(before.Children[at], after.Children[at], $"block {at}, past the paragraph that closed the table, is the block it was");
    }

    [TestMethod]
    public void AUnitReadAgainInPlace_StopsWhereItDid_MovedAlong_InWhatItStoppedIn()
    {
        var read = RtfParser.Windowed();
        var first = read(Stretch(Sample, softMaxLength: Sample.IndexOf("After the table", StringComparison.Ordinal)));
        Assert.IsNotNull(first.Stopped, "the first unit stops part-way");

        var at = Sample.IndexOf("Centred", StringComparison.Ordinal);
        var typed = Sample.Insert(at, "xyz");
        var again = read(Stretch(typed, first.Stopped.Value + 3));
        var inPlace = read(new ContentStretch(ContentDocument.Of(typed), 0, typed.Length, ends: true, softMaxLength: first.Stopped.Value + 3)
        {
            ReadBefore = first.Tree,
            WrittenSince = (at, at, 3),
        });

        Assert.AreEqual(first.Stopped + 3, inPlace.Stopped, "it stops where it did, moved along");
        Assert.AreEqual(first.Resume, inPlace.Resume, "in what it stopped in");
        Assert.IsNotNull(inPlace.Change, "and says what it read again");
        Assert.AreEqual(Shape(again.Tree), Shape(inPlace.Tree), "reading as the unit read from nothing");
    }

    /// <summary>All of <paramref name="text"/>, handed to a windowed reading asked to stop past <paramref name="softMaxLength"/> characters.</summary>
    private static ContentStretch Stretch(string text, int softMaxLength) =>
        new(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: softMaxLength);

    private static void Same(string before, string after, string what)
    {
        var parse = RtfParser.Parsing();
        parse(before);
        var reread = parse(after);

        Assert.IsNotNull(reread.Change, $"{what}: it says what it read again");
        Assert.AreEqual(after, reread.Tree.Print(), what);
        Assert.AreEqual(Shape(RtfParser.Parse(after)), Shape(reread.Tree), what);
    }

    /// <summary>What a reading says about every piece of it: its kind, role, whether it is an origin, where it stands, how wide it is, what is wrong with it, a leaf's text, what was worked out.</summary>
    private static string Shape(ContentNode tree)
    {
        var said = new StringBuilder();
        void Walk(ContentNode node, int depth)
        {
            said.Append(' ', depth).Append(node.Kind).Append('|').Append(node.Role).Append('|').Append(node.IsOrigin).Append('|').Append(node.Offset)
                .Append('|').Append(node.Width).Append('|').Append(node.Trouble).Append('|').Append(node.Held);
            if (node.IsLeaf) said.Append('|').Append(node.Text);
            said.Append('\n');
            foreach (var child in node.Children) Walk(child, depth + 1);
        }

        Walk(tree, 0);
        return said.ToString();
    }
}
