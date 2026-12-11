using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Docx;

/// <summary>
/// A document's stages keeping their own work (<see cref="StageMemory"/>) work it over as they would from nothing: after every change —
/// a letter typed, an item taken out of a list and put back, so every item after it counts again — what they come to is what the same
/// text worked over from nothing comes to, and a block the change did not reach is the very block it was.
/// </summary>
[TestClass]
[CoversNode("docx-reading")]
public class DocxKeptStagesTests
{
    private const string W = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
    private const string Item = "<w:pPr><w:numPr><w:ilvl w:val=\"0\"/><w:numId w:val=\"1\"/></w:numPr></w:pPr>";

    private static string Package(string body) =>
        DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: true)
        + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
        + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/numbering\" Target=\"numbering.xml\"/>"
        + "</Relationships>"
        + DocxPackageText.Header("/word/numbering.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:numbering {W}><w:abstractNum w:abstractNumId=\"0\"><w:lvl w:ilvl=\"0\"><w:start w:val=\"1\"/><w:numFmt w:val=\"decimal\"/>"
        + "<w:lvlText w:val=\"%1.\"/></w:lvl></w:abstractNum><w:num w:numId=\"1\"><w:abstractNumId w:val=\"0\"/></w:num></w:numbering>"
        + DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false)
        + $"<w:document {W}><w:body>{body}</w:body></w:document>";

    private static readonly string Sample = Package(
        $"<w:p>{Item}<w:r><w:t>One</w:t></w:r></w:p>"
        + $"<w:p>{Item}<w:r><w:t>Two</w:t></w:r></w:p>"
        + "<w:p><w:r><w:t>Between</w:t></w:r></w:p>"
        + $"<w:p>{Item}<w:r><w:t>Three</w:t></w:r></w:p>"
        + "<w:p><w:r><w:t>Last</w:t></w:r></w:p>");

    /// <summary>The docx language's own stages, in its order — keeping their work in <paramref name="memory"/>, where there is one.</summary>
    private static IAstStage[] Stages(StageMemory? memory) =>
    [
        new DocxNaming(memory), new DocxReadPackage(memory), new DocxFormatting(memory), new DocxDrawings(null),
        DocxFields.Instance, DocxNotes.Instance, new DocxBlocks(memory),
    ];

    [TestMethod]
    public void EveryChange_WorkedOverKeepingWhatWasMade_IsTheTextWorkedOverFromNothing()
    {
        var memory = new StageMemory();
        var parse = DocxParser.Parsing();
        var text = Sample;

        var changes = new (string What, Func<string, string> Change)[]
        {
            ("a letter typed in the first item", now => now.Replace("One", "Ones")),
            ("the second item taken out of the list", now => now.Replace($"<w:p>{Item}<w:r><w:t>Two", "<w:p><w:r><w:t>Two")),
            ("a letter typed between", now => now.Replace("Between", "Betweens")),
            ("the second item put back", now => now.Replace("<w:p><w:r><w:t>Two", $"<w:p>{Item}<w:r><w:t>Two")),
            ("a letter typed in the last", now => now.Replace("Last", "Lasts")),
        };

        Worked(parse(text).Tree, memory);

        foreach (var (what, change) in changes)
        {
            text = change(text);
            var kept = Worked(parse(text).Tree, memory);
            var fresh = Worked(DocxParser.Parse(text), null);

            Assert.AreEqual(text, kept.Print(), $"{what}: prints as written");
            Assert.IsTrue(fresh.Same(kept), $"{what}: the same tree as worked over from nothing");
            CollectionAssert.AreEqual(Labels(fresh), Labels(kept), $"{what}: every item counted as from nothing");
            CollectionAssert.AreEqual(WorkedOut(fresh), WorkedOut(kept), $"{what}: everything worked out of every block as from nothing");
        }
    }

    [TestMethod]
    public void ABlockAChangeDidNotReach_IsTheBlockItWasWorkedOverAs()
    {
        var memory = new StageMemory();
        var parse = DocxParser.Parsing();

        var before = Worked(parse(Sample).Tree, memory);
        var after = Worked(parse(Sample.Replace("Between", "Betweens")).Tree, memory);

        var last = Paragraph(before, "Last");
        Assert.AreSame(last, Paragraph(after, "Last"), "a block after the change, reached by nothing it changed, is the very block it was");
        Assert.AreSame(Paragraph(before, "Three"), Paragraph(after, "Three"), "an item after it, counted from the same counts, is too");
        Assert.AreNotSame(Paragraph(before, "Between"), Paragraph(after, "Betweens"), "the block written in is worked over again");
    }

    [TestMethod]
    public void AnItemAfterAChangeToTheCounts_IsCountedAgain()
    {
        var memory = new StageMemory();
        var parse = DocxParser.Parsing();

        var before = Worked(parse(Sample).Tree, memory);
        var after = Worked(parse(Sample.Replace($"<w:p>{Item}<w:r><w:t>Two", "<w:p><w:r><w:t>Two")).Tree, memory);

        Assert.AreEqual("3.", Label(before, "Three"));
        Assert.AreEqual("2.", Label(after, "Three"), "the counts before it changed, so it is counted again");
    }

    private static ContentNode Worked(ContentNode tree, StageMemory? memory)
    {
        foreach (var stage in Stages(memory)) tree = stage.Run(tree);
        return tree;
    }

    private static ContentNode Paragraph(ContentNode tree, string words) =>
        tree.Children.Single(block => block is DocxParagraph && block.Print().Contains($">{words}<", StringComparison.Ordinal));

    private static string? Label(ContentNode tree, string words) => ((DocxParagraph)Paragraph(tree, words)).Label?.Text;

    private static List<string?> Labels(ContentNode tree) => [.. tree.Children.OfType<DocxParagraph>().Select(paragraph => paragraph.Label?.Text)];

    private static List<object?> WorkedOut(ContentNode tree) =>
        [.. tree.Children.Select(block => block.Children.FirstOrDefault(child => child.Role == DocxBlocks.WorkedOut)?.Held)];
}
