using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Docx;

/// <summary>
/// A Word document read again after a change is the document read from nothing: whether the change fell inside one element, which is read
/// again alone, or anywhere else — a tag's own characters, a part's line, a '&lt;' typed that opens nothing — which reads the parts it reaches.
/// </summary>
[TestClass]
[CoversNode("docx-reading")]
public class DocxRereadingTests
{
    private const string Namespaces = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";

    private static readonly string Sample =
        DocxPackageText.Header("/word/styles.xml", DocxPartBytes.Utf8, first: true)
        + $"<w:styles {Namespaces}><w:style w:type=\"paragraph\" w:styleId=\"Big\"><w:rPr><w:sz w:val=\"36\"/></w:rPr></w:style></w:styles>"
        + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:document {Namespaces}><w:body>"
        + "<w:p><w:pPr><w:pStyle w:val=\"Big\"/></w:pPr><w:r><w:t>One &amp; two</w:t></w:r></w:p>"
        + "<w:tbl><w:tr><w:tc><w:p><w:r><w:t xml:space=\"preserve\">In a cell </w:t></w:r></w:p></w:tc></w:tr></w:tbl>"
        + "<w:p><w:r><w:t>Three</w:t></w:r><w:r><w:br/></w:r></w:p>"
        + "</w:body></w:document>";

    [TestMethod]
    public void EveryLetterTypedAnywhereReadsAsTheDocumentReadFromNothing()
    {
        for (var at = 0; at <= Sample.Length; at++)
            foreach (var typed in new[] { "x", "<", ">", "&", "</w:p>" })
                Same(Sample, Sample.Insert(at, typed), $"'{typed}' typed at {at}");
    }

    [TestMethod]
    public void EveryLetterTakenAwayAnywhereReadsAsTheDocumentReadFromNothing()
    {
        for (var at = 0; at < Sample.Length; at++)
            Same(Sample, Sample.Remove(at, 1), $"the letter at {at} taken away");
    }

    [TestMethod]
    public void ReadInPlace_EveryChangeAnywhereReadsAsTheDocumentReadFromNothing()
    {
        var read = DocxParser.InPlace();
        var before = read(Whole(Sample)).Tree;

        for (var at = 0; at <= Sample.Length; at++)
        {
            foreach (var typed in new[] { "x", "<", "</w:p>" })
            {
                var after = Sample.Insert(at, typed);
                var again = read(Again(after, before, at, at, typed.Length));
                Assert.AreEqual(Shape(DocxParser.Parse(after)), Shape(again.Tree), $"'{typed}' typed at {at}, read in place");
                Told(before, again, $"'{typed}' typed at {at}, read in place");
            }

            if (at == Sample.Length) continue;

            var taken = Sample.Remove(at, 1);
            var without = read(Again(taken, before, at, at + 1, -1));
            Assert.AreEqual(Shape(DocxParser.Parse(taken)), Shape(without.Tree), $"the letter at {at} taken away, read in place");
            Told(before, without, $"the letter at {at} taken away, read in place");
        }
    }

    /// <summary>The sample with the body's own section last, holding the section it was before a tracked change — a section written inside a section.</summary>
    private static readonly string Sections = Sample.Replace("</w:body>", "\n<w:sectPr><w:pgSz w:w=\"12240\"/><w:sectPrChange w:id=\"1\"><w:sectPr><w:pgSz w:w=\"11906\"/></w:sectPr></w:sectPrChange></w:sectPr>\n</w:body>", StringComparison.Ordinal);

    private static readonly string[] Stopped = [Sample, Sections, Sample.Replace("</w:body>", "<w:sectPr/></w:body>", StringComparison.Ordinal)];

    [TestMethod]
    public void ReadAStretchOfBlocksAtATime_TheBlocksReadBeforeKept_ItIsTheDocumentReadWhole()
    {
        foreach (var sample in Stopped)
        {
            var whole = Shape(DocxParser.Parse(sample));

            for (var stretch = 1; stretch < sample.Length; stretch += 5)
            {
                var read = DocxParser.InPlace();
                var first = read(Stopping(sample, stretch));
                if (stretch < 40) Assert.IsNotNull(first.ReadTo, $"read {stretch} characters of blocks, the reading stops short");
                Assert.AreEqual(sample, first.Tree.Print(), "what is not read stands for its characters");

                var (tree, readTo) = (first.Tree, first.ReadTo);
                while (readTo is { } to)
                {
                    var on = read(new ContentStretch(ContentDocument.Of(sample), 0, sample.Length, ends: true, softMaxLength: stretch) { ReadingOn = (tree, to) });
                    Assert.IsNotNull(on.Change, "reading on says what it added");
                    Assert.IsTrue(on.ReadTo is null || on.ReadTo > to, "reading on reads further");

                    var after = new HashSet<ContentNode>(Blocks(on.Tree), ReferenceEqualityComparer.Instance);
                    foreach (var block in Blocks(tree)) Assert.IsTrue(after.Contains(block), "a block read before is the block it was");

                    (tree, readTo) = (on.Tree, on.ReadTo);
                }

                Assert.AreEqual(sample, tree.Print(), $"read {stretch} characters of blocks at a time");
                Assert.AreEqual(whole, Shape(tree), $"read {stretch} characters of blocks at a time");
            }
        }
    }

    [TestMethod]
    public void ReadOnlySoFar_ThenChangedAnywhere_ReadsOnAsTheDocumentReadFromNothing()
    {
        var read = DocxParser.InPlace();
        var first = read(Stopping(Sections, 30));
        Assert.IsNotNull(first.ReadTo);

        var end = first.ReadTo + DocxReadingUnread(first.Tree);
        for (var at = 0; at <= Sections.Length; at++)
        {
            foreach (var typed in new[] { "x", "<", "</w:p>" })
            {
                var after = Sections.Insert(at, typed);
                var again = read(Again(after, first.Tree, at, at, typed.Length));
                if (at > first.ReadTo && at <= end) Assert.AreEqual(first.ReadTo, again.ReadTo, $"'{typed}' typed in what is not read reads nothing");

                Assert.AreEqual(Shape(DocxParser.Parse(after)), Shape(ReadToTheEnd(read, after, again)), $"'{typed}' typed at {at}, read on");
            }

            if (at + 6 > Sections.Length) continue;

            var taken = Sections.Remove(at, 6);
            var without = read(Again(taken, first.Tree, at, at + 6, -6));
            Assert.AreEqual(Shape(DocxParser.Parse(taken)), Shape(ReadToTheEnd(read, taken, without)), $"six letters from {at} taken away, read on");
        }
    }

    /// <summary>How many characters what a reading that stopped has not read stands for.</summary>
    private static int DocxReadingUnread(ContentNode tree) => tree.SelfAndDescendants().First(node => node.Kind == Kinds.Unreached).Width;

    /// <summary>All of <paramref name="text"/> handed to a reading that stops once it has read <paramref name="stretch"/> characters of the body's blocks.</summary>
    private static ContentStretch Stopping(string text, int stretch) => new(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: stretch);

    /// <summary><paramref name="read"/>, a reading of <paramref name="text"/>, read on a stretch of blocks at a time to its end.</summary>
    private static ContentNode ReadToTheEnd(Func<ContentStretch, ContentParse> parse, string text, ContentParse read)
    {
        while (read.ReadTo is { } to)
            read = parse(new ContentStretch(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: 30) { ReadingOn = (read.Tree, to) });

        return read.Tree;
    }

    /// <summary>All of <paramref name="text"/> as the engine hands a reading read whole to its parser the first time: where its characters are held.</summary>
    private static ContentStretch Whole(string text) => new(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: int.MaxValue);

    /// <summary>All of <paramref name="text"/> read again after a change: what it was read as, and where the change wrote.</summary>
    private static ContentStretch Again(string text, ContentNode before, int from, int to, int by) =>
        new(ContentDocument.Of(text), 0, text.Length, ends: true, softMaxLength: int.MaxValue) { ReadBefore = before, WrittenSince = (from, to, by) };

    [TestMethod]
    public void ChangesOneAfterAnotherKeepReadingAsTheDocumentDoes()
    {
        var parse = DocxParser.Parsing();
        var text = Sample;
        parse(text);

        var middle = text.IndexOf("Three", StringComparison.Ordinal);
        for (var letter = 0; letter < 8; letter++)
        {
            text = text.Insert(middle + letter, "y");
            Assert.AreEqual(Shape(DocxParser.Parse(text)), Shape(parse(text).Tree), $"after {letter + 1} letter(s)");
        }
    }

    [TestMethod]
    public void ABlockAfterAChangeIsTheBlockItWas()
    {
        var parse = DocxParser.Parsing();
        var before = parse(Sample).Tree;
        var after = parse(Sample.Insert(Sample.IndexOf("One", StringComparison.Ordinal), "Zero ")).Tree;

        var blocksBefore = Blocks(before);
        var blocksAfter = Blocks(after);

        Assert.AreEqual(blocksBefore.Count, blocksAfter.Count);
        Assert.AreNotSame(blocksBefore[0], blocksAfter[0], "the block written in is read again");
        for (var at = 1; at < blocksBefore.Count; at++)
            Assert.AreSame(blocksBefore[at], blocksAfter[at], "a block after it is an origin following the piece before it, so it is the block it was");
    }

    [TestMethod]
    public void AParagraphInACellBesideTheOneWrittenIn_IsTheParagraphItWas()
    {
        var sample = DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
                     + $"<w:document {Namespaces}><w:body><w:tbl><w:tr>"
                     + "<w:tc><w:p><w:r><w:t>Left</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Right</w:t></w:r></w:p></w:tc>"
                     + "</w:tr><w:tr><w:tc><w:p><w:r><w:t>Below</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:body></w:document>";
        var parse = DocxParser.Parsing();
        var before = parse(sample).Tree;
        var written = sample.Insert(sample.IndexOf("Left", StringComparison.Ordinal), "Top ");
        var after = parse(written).Tree;

        Assert.AreEqual(Shape(DocxParser.Parse(written)), Shape(after), "read as the document read from nothing");
        Assert.AreSame(Paragraph(before, "Right"), Paragraph(after, "Right"), "a paragraph in a cell is a block of its own, so the one beside the change is the block it was");
        Assert.AreSame(Paragraph(before, "Below"), Paragraph(after, "Below"), "and so is one in the row below");
        Assert.AreNotSame(Paragraph(before, "Left"), Paragraph(after, "Top Left"), "the one written in is read again");

        static ContentNode Paragraph(ContentNode tree, string words) =>
            tree.SelfAndDescendants().Single(node => node.IsOrigin && node.Print().StartsWith("<w:p>", StringComparison.Ordinal) && node.Print().Contains($">{words}<", StringComparison.Ordinal));
    }

    /// <summary>The body's blocks: the origins in the main part, which the sample holds last.</summary>
    private static List<ContentNode> Blocks(ContentNode tree) => [.. tree.Children[^1].SelfAndDescendants().Where(node => node.IsOrigin && node.Kind == DocxKinds.Element)];

    private static void Same(string before, string after, string what)
    {
        var parse = DocxParser.Parsing();
        var was = parse(before).Tree;
        var reread = parse(after);

        Assert.AreEqual(after, reread.Tree.Print(), what);
        Assert.AreEqual(Shape(DocxParser.Parse(after)), Shape(reread.Tree), what);
        Told(was, reread, what);
    }

    /// <summary>
    /// What a parse read again says it changed is what changed: every child it names nothing of is the child that stood there before — the very
    /// node, or one moved along that prints as it did — every run it says it made again leaves as many children as it says, and a run it says
    /// only characters were written in held and holds only characters.
    /// </summary>
    private static void Told(ContentNode before, ContentParse read, string what)
    {
        if (read.Change is not { } change) return;

        Assert.AreSame(before, change.Before, $"{what}: told of the tree read before");
        Within(before, read.Tree, change.Children);

        void Within(ContentNode was, ContentNode now, IReadOnlyList<ChildChange> changes)
        {
            Assert.AreEqual(was.Children.Count + changes.Sum(made => made.Inserted - made.Removed), now.Children.Count, $"{what}: as many children as told");

            var grown = 0;
            foreach (var made in changes)
            {
                if (made.Kind is DocxChange.Characters)
                {
                    for (var at = 0; at < made.Removed; at++) Assert.IsTrue(Characters(was.Children[made.At - grown + at]), $"{what}: only characters were written over");
                    for (var at = 0; at < made.Inserted; at++) Assert.IsTrue(Characters(now.Children[made.At + at]), $"{what}: only characters were written");
                }

                grown += made.Inserted - made.Removed;
            }

            for (var at = 0; at < now.Children.Count; at++)
            {
                var reached = SyntaxChange.At(changes, at);
                if (reached is { Within: null }) continue;

                var old = was.Children[SyntaxChange.Was(changes, at)];
                if (reached is { Within: { } inner }) Within(old, now.Children[at], inner);
                else if (!ReferenceEquals(old, now.Children[at])) Assert.AreEqual(old.Print(), now.Children[at].Print(), $"{what}: a child the change did not reach is what it was");
            }
        }

        static bool Characters(ContentNode node) => node.Kind is DocxKinds.Text or DocxKinds.Reference or DocxKinds.CData;
    }

    private static readonly string Rows =
        DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true)
        + $"<w:document {Namespaces}><w:body><w:tbl>"
        + "<w:tr><w:tc><w:p><w:r><w:t>One</w:t></w:r></w:p></w:tc></w:tr>"
        + "<w:tr><w:tc><w:p><w:r><w:t>Two</w:t></w:r></w:p></w:tc></w:tr>"
        + "<w:tr><w:tc><w:p><w:r><w:t>Three</w:t></w:r></w:p></w:tc></w:tr>"
        + "</w:tbl></w:body></w:document>";

    [TestMethod]
    public void ALetterTypedInACell_IsToldAsCharactersWrittenThere_AndTheOtherRowsAreTheRowsTheyWere()
    {
        var parse = DocxParser.Parsing();
        var before = parse(Rows).Tree;
        var read = parse(Rows.Insert(Rows.IndexOf("Two", StringComparison.Ordinal), "x"));

        Told(before, read, "a letter typed in a cell");
        var deepest = Deepest(read.Change!.Children);
        Assert.AreEqual(DocxChange.Characters, deepest.Kind, "only characters were written");
        Assert.AreSame(Table(before).Children[1], Table(read.Tree).Children[1], "the row above is the row it was");
        Assert.AreSame(Table(before).Children[3], Table(read.Tree).Children[3], "and so is the row below");
    }

    [TestMethod]
    public void ARowPutInBetweenTwo_IsToldAsOneRowInsertedInTheTable()
    {
        // Read in place, as the editor reads it: told where the row was written, which comparing the two texts could not say — the row put in
        // starts as the one after it does.
        var parse = DocxParser.InPlace();
        var before = parse(Whole(Rows)).Tree;
        var row = "<w:tr><w:tc><w:p><w:r><w:t>Between</w:t></w:r></w:p></w:tc></w:tr>";
        var at = Rows.IndexOf("<w:tr><w:tc><w:p><w:r><w:t>Two", StringComparison.Ordinal);
        var read = parse(Again(Rows.Insert(at, row), before, at, at, row.Length));

        Told(before, read, "a row put in");
        Assert.AreEqual(new ChildChange(2, 0, 1), Deepest(read.Change!.Children), "one row inserted, at the table's third child — its start tag the first");
    }

    [TestMethod]
    public void ARowTakenAway_IsToldAsOneRowRemovedFromTheTable()
    {
        var parse = DocxParser.InPlace();
        var before = parse(Whole(Rows)).Tree;
        var row = "<w:tr><w:tc><w:p><w:r><w:t>Two</w:t></w:r></w:p></w:tc></w:tr>";
        var at = Rows.IndexOf(row, StringComparison.Ordinal);
        var read = parse(Again(Rows.Remove(at, row.Length), before, at, at + row.Length, -row.Length));

        Told(before, read, "a row taken away");
        Assert.AreEqual(new ChildChange(2, 1, 0), Deepest(read.Change!.Children), "one row removed");
    }

    /// <summary>The innermost change told: followed down through each child changed within.</summary>
    private static ChildChange Deepest(IReadOnlyList<ChildChange> changes)
    {
        var change = changes.Single();
        return change.Within is { } inner ? Deepest(inner) : change;
    }

    /// <summary>The one table of a document.</summary>
    private static ContentNode Table(ContentNode tree) =>
        tree.SelfAndDescendants().First(node => node.Kind == DocxKinds.Element && node.Print().StartsWith("<w:tbl>", StringComparison.Ordinal));

    /// <summary>What a reading says about every piece of it: its kind, role, where it stands, how wide it is, what is wrong with it, a leaf's text.</summary>
    private static string Shape(ContentNode tree)
    {
        var said = new StringBuilder();
        void Walk(ContentNode node, int depth)
        {
            said.Append(' ', depth).Append(node.Kind).Append('|').Append(node.Role).Append('|').Append(node.Offset).Append('|').Append(node.Width)
                .Append('|').Append(node.Trouble);
            if (node.IsLeaf) said.Append('|').Append(node.Text);
            said.Append('\n');
            foreach (var child in node.Children) Walk(child, depth + 1);
        }

        Walk(tree, 0);
        return said.ToString();
    }
}
