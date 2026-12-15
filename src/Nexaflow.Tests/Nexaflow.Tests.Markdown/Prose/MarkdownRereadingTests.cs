using System.Text;

using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Stages;
using Nexaflow.Markdown.Layout;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Markdown.Prose;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Prose;

/// <summary>
/// A markdown document read again after a change reads again only from the nearest block before it that a reading can start at, and joins on to
/// what it was read as where it reads on as it did: whatever was written, wherever, it reads exactly as the document read from nothing, and
/// every block the change did not reach is the very block it was. Its stages, told what changed, make of it what they make of the document read
/// from nothing.
/// </summary>
[TestClass]
[CoversNode("markdown-laid-again")]
public class MarkdownRereadingTests
{
    private const string Sample = """
        ---
        title: Front
        ---

        # Title

        Some *words* with a [link][ref] and an ![image](pic.png) and HTML.

        Setext heading
        --------------

        > A quote with **bold**
        > > and a nested one
        >
        > - item one
        > - item two

        1. first
        2. second
           - nested
             continued

        ```python
        def x():
            return 1
        ```

        | a | b |
        |---|---|
        | c | d |

        $$
        x^2
        $$

        <div>
        raw
        </div>

        [ref]: https://example.com "Title"
        *[HTML]: HyperText Markup Language

        Last paragraph.

        """;

    private static readonly string[] Typed = ["x", " ", "\n", "#", "-", "`", "```\n", ">", "*", "|", "$$", "[", "]: /y\n", "---\n", "    "];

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
        var parse = MarkdownParser.Parsing();
        var text = Sample;
        parse(text);

        var middle = text.IndexOf("Some", StringComparison.Ordinal);
        for (var letter = 0; letter < 10; letter++)
        {
            text = letter == 5 ? text.Insert(middle + letter, "\n\n# ") : letter == 8 ? text.Remove(middle, 3) : text.Insert(middle + letter, "y");
            var read = parse(text);

            Assert.IsNotNull(read.Change, $"after {letter + 1} change(s), it says what it read again");
            Assert.AreEqual(Shape(MarkdownParser.Parsing()(text).Tree), Shape(read.Tree), $"after {letter + 1} change(s)");
        }
    }

    [TestMethod]
    public void ABlockTheChangeDidNotReachIsTheBlockItWas()
    {
        var parse = MarkdownParser.Parsing();
        var before = parse(Sample).Tree;
        var read = parse(Sample.Insert(Sample.IndexOf("Some", StringComparison.Ordinal) + 3, "x"));
        var after = read.Tree;
        var written = Block(before, "Some");

        Assert.IsNotNull(read.Change);
        Assert.AreSame(before, read.Change.Before);
        Assert.AreEqual(1, read.Change.Children.Count);

        // Written on the paragraph's first line, which can make the block before it something else, it is read again from that block — but the
        // heading, and the space either side of the paragraph, read as they did and are what they were: it says it read again the paragraph alone.
        var (from, removed, inserted) = (read.Change.Children[0].At, read.Change.Children[0].Removed, read.Change.Children[0].Inserted);
        Assert.AreEqual((written, 1, 1), (from, removed, inserted), "it says it read again the one block written in");
        Assert.AreNotSame(before.Children[written], after.Children[written], "the paragraph written in is read again");

        Assert.AreEqual(before.Children.Count, after.Children.Count);
        for (var at = 0; at < before.Children.Count; at++)
            if (at < from || at >= from + removed)
                Assert.AreSame(before.Children[at], after.Children[at], $"block {at}, which the change did not reach, is the block it was");
    }

    [TestMethod]
    public void AUnitReadAgainInPlace_StopsWhereItDid_MovedAlong_InWhatItStoppedIn()
    {
        var read = MarkdownParser.Windowed();
        var first = read(Stretch(Sample, softMaxLength: Sample.IndexOf("1. first", StringComparison.Ordinal)));
        Assert.IsNotNull(first.Stopped, "the first unit stops part-way");

        var at = Sample.IndexOf("Some", StringComparison.Ordinal);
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

    [TestMethod]
    public void StagesToldWhatChanged_MakeWhatTheyMakeOfTheDocumentReadFromNothing()
    {
        var pictures = new Dictionary<string, LayoutPicture>(StringComparer.Ordinal) { ["pic.png"] = new SomePicture() };
        LayoutPicture? Find(string name) => pictures.GetValueOrDefault(name);

        var parse = MarkdownParser.Parsing();
        var memory = new StageMemory();
        var targets = new LinkTargets();
        var told = new AstPipeline(new WithTargets(targets, memory), new WithReferences(targets, memory), new WithOutline(memory), new WithImages(Find, memory));

        var text = Sample;
        var previous = told.Run(parse(text).Tree, null).Tree;

        // Each change, and what it does to what the document says elsewhere: nothing, a definition, an abbreviation, a heading, a picture.
        (string What, Func<string, string> Edit, Action? Aside)[] changes =
        [
            ("typed in the last paragraph", now => now.Insert(now.IndexOf("Last", StringComparison.Ordinal), "More "), null),
            ("a definition goes somewhere else", now => now.Replace("https://example.com", "https://example.org"), null),
            ("an abbreviation defined again", now => now.Replace("HyperText Markup", "Hyper Text Markup"), null),
            ("a heading renamed", now => now.Replace("# Title", "# Titles"), null),
            ("a heading added", now => now.Insert(now.IndexOf("Last", StringComparison.Ordinal), "## Late\n\n"), null),
            ("a picture found as another", now => now.Insert(now.IndexOf("Last", StringComparison.Ordinal), "z"), () => pictures["pic.png"] = new SomePicture()),
            ("a link named for nothing defined", now => now.Insert(now.IndexOf("Last", StringComparison.Ordinal), "[none][] "), null),
            ("a definition taken away", now => now.Replace("[ref]: https://example.org \"Title\"\n", ""), null),
            ("lines taken away", now => now.Remove(now.IndexOf("1. first", StringComparison.Ordinal), 9), null),
        ];

        foreach (var (what, edit, aside) in changes)
        {
            text = edit(text);
            aside?.Invoke();

            var read = parse(text);
            var staged = told.Run(read.Tree, read.Change);

            var fresh = new LinkTargets();
            var whole = new AstPipeline(new WithTargets(fresh), new WithReferences(fresh), new WithOutline(), new WithImages(Find)).Run(MarkdownParser.Parsing()(text).Tree);

            Assert.AreEqual(text, staged.Tree.Print(), what);
            Assert.AreEqual(Shape(whole), Shape(staged.Tree), what);
            CollectionAssert.AreEqual(fresh.Targets.Select(Said).ToList(), targets.Targets.Select(Said).ToList(), $"{what}: the document defines the same");

            previous = staged.Tree;
        }

        // Typed where nothing else is said, the blocks before it are what the stages made of them before.
        text = text.Insert(text.IndexOf("Last", StringComparison.Ordinal), "w");
        var typed = parse(text);
        var after = told.Run(typed.Tree, typed.Change).Tree;

        Assert.AreSame(previous.Children[Block(previous, "# Titles")], after.Children[Block(after, "# Titles")], "the heading the change did not reach is what the stages made of it");
        Assert.AreSame(previous.Children[Block(previous, "Some")], after.Children[Block(after, "Some")], "and so is the paragraph naming a link");
    }

    /// <summary>A picture standing for nothing but itself, so a picture found as another is found as a different one.</summary>
    private sealed class SomePicture : LayoutPicture
    {
        public override double Width => 1;

        public override double Height => 1;

        public override LayoutPixels? Pixels(double widest) => null;
    }

    /// <summary>What a definition says, wherever it stands.</summary>
    private static string Said(LinkTarget target) => $"{target.Kind}|{target.Name}|{target.Meaning}|{target.Title}|{target.At}";

    /// <summary>Which of a reading's own pieces prints starting with <paramref name="text"/>.</summary>
    private static int Block(ContentNode tree, string text)
    {
        for (var at = 0; at < tree.Children.Count; at++)
            if (tree.Children[at].Print().StartsWith(text, StringComparison.Ordinal)) return at;

        throw new AssertFailedException($"no block starts '{text}'");
    }

    /// <summary>All of <paramref name="text"/>, handed to a windowed reading asked to stop past <paramref name="softMaxLength"/> characters.</summary>
    private static ContentStretch Stretch(string text, int softMaxLength) =>
        new(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: softMaxLength);

    private static void Same(string before, string after, string what)
    {
        var parse = MarkdownParser.Parsing();
        parse(before);
        var reread = parse(after);

        Assert.IsNotNull(reread.Change, $"{what}: it says what it read again");
        Assert.AreEqual(after, reread.Tree.Print(), what);
        Assert.AreEqual(Shape(MarkdownParser.Parsing()(after).Tree), Shape(reread.Tree), what);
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
