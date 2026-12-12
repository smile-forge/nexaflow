using System.Text;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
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
                var again = read(Again(after, before, at, at, typed.Length)).Tree;
                Assert.AreEqual(Shape(DocxParser.Parse(after)), Shape(again), $"'{typed}' typed at {at}, read in place");
            }

            if (at == Sample.Length) continue;

            var taken = Sample.Remove(at, 1);
            var without = read(Again(taken, before, at, at + 1, -1)).Tree;
            Assert.AreEqual(Shape(DocxParser.Parse(taken)), Shape(without), $"the letter at {at} taken away, read in place");
        }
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
        parse(before);
        var reread = parse(after).Tree;

        Assert.AreEqual(after, reread.Print(), what);
        Assert.AreEqual(Shape(DocxParser.Parse(after)), Shape(reread), what);
    }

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
