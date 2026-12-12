using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Odt;
using Nexaflow.Markdown.Odt.Stages;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.Markdown.Ast;

namespace Nexaflow.Tests.Markdown.Odt;

/// <summary>
/// The OpenDocument language's reading: XML read as written, whole or half-typed, every character where it was read from — and what its
/// stages work out of it: names by their namespaces, the styles each paragraph and span are set in, the spaces a paragraph draws, the labels
/// lists and the outline give, and the headings promoted into the outline.
/// </summary>
[TestClass]
[CoversNode("writing-odt")]
public class OdtParserTests : ContentParserContract
{
    protected override ContentNode Parse(string? source) => OdtParser.Parse(source);

    protected override IEnumerable<IAstStage> Stages(ContentNode tree, bool holes) =>
    [
        new ResolveNames(), new ResolveStyles(), new ReadSpaces(), new NumberLists(), new PromoteHeadings(), new FindPictures(null), new ReadChanges(),
    ];

    protected override IEnumerable<(string What, string Source)> Blocks =>
    [
        ("an element", "<text:p>words</text:p>"),
        ("an empty element", "<text:s/>"),
        ("attributes in both quotes", "<a b='1' c=\"two\"/>"),
        ("references", "<a b=\"&amp;&#x41;\">&lt;&#233;&gt;</a>"),
        ("a comment, an instruction, CDATA", "<?xml version=\"1.0\"?><!-- note --><a><![CDATA[<x>]]></a>"),
        ("a doctype", "<!DOCTYPE a><a/>"),
        ("an element never closed", "<text:p>unfinished"),
        ("a tag closing nothing", "</text:p>after"),
        ("a tag closing what holds it", "<a><b>inner</a>"),
        ("an ampersand naming nothing", "<p>salt & pepper</p>"),
        ("a tag never finished", "<text:p text:style-name=\"P1"),
        ("an attribute with no value", "<a b>x</a>"),
        ("a stray angle", "<p>1 < 2</p>"),
        ("the sample document", OdtTexts.Document),
    ];

    protected override IEnumerable<string> DocumentedBlocks => [OdtTexts.Document];

    [TestMethod]
    public void AnElementIsNamedByItsNamespace_NotByThePrefixWritten()
    {
        var tree = Worked("<o:document-content xmlns:o=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:t=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\"><o:body><o:text><t:p>hi</t:p></o:text></o:body></o:document-content>");
        var paragraph = tree.SelfAndDescendants().OfType<OdtElementNode>().Single(element => element.Name.Local == "p");

        Assert.AreEqual(OdtNames.Text.P, paragraph.Name);
        Assert.AreEqual("text:p", paragraph.Name.ToString());
    }

    [TestMethod]
    public void AParagraphDrawsOneSpaceForARunOfThem_NoneAtItsEdges_AndWhatTextSSays()
    {
        var tree = Worked(Wrapped("<text:p>  one   two <text:s text:c=\"2\"/>three  </text:p>"));
        var paragraph = tree.SelfAndDescendants().OfType<OdtElementNode>().Single(element => element.Is(OdtNames.Text.P));

        Assert.AreEqual("one two   three", OdtWords.Of(paragraph));
    }

    [TestMethod]
    public void AParagraphIsSetInItsStyle_DownItsParents_AndASpanInItsOwnOverIt()
    {
        var tree = Worked(OdtTexts.Document);
        var elements = tree.SelfAndDescendants().OfType<OdtElementNode>().ToList();

        var heading = (OdtParagraphLook)elements.First(element => element.Is(OdtNames.Text.H)).Worked!;
        Assert.AreEqual(18, heading.Run.Size, 0.01, "the heading's own size");
        Assert.AreEqual(700, heading.Run.Weight);
        Assert.AreEqual("Liberation Serif", heading.Run.Font, "its font, from the default style beneath it");

        var centred = (OdtParagraphLook)elements.First(element => element.Is(OdtNames.Text.P) && element[OdtNames.Text.StyleName] == "P1").Worked!;
        Assert.AreEqual(OdtAlign.Centre, centred.Align);
        Assert.AreEqual(0.247 * 72 / 2.54, centred.Box.MarginBottom, 0.01, "its parent's room below it");

        var red = (OdtRunLook)elements.First(element => element.Is(OdtNames.Text.Span) && element[OdtNames.Text.StyleName] == "T1").Worked!;
        Assert.AreEqual(0xFFC00000u, red.Ink);
        Assert.AreEqual(700, red.Weight);
        Assert.AreEqual(12, red.Size, 0.01, "the paragraph's size, beneath the span's own");
    }

    [TestMethod]
    public void AListLabelsItsItemsAsItsLevelsSay_AndTheOutlineNumbersItsHeadings()
    {
        var tree = Worked(OdtTexts.Document);
        var labels = tree.SelfAndDescendants().OfType<OdtElementNode>()
            .Where(element => element.Worked is OdtParagraphLook { Label: not null })
            .Select(element => ((OdtParagraphLook)element.Worked!).Label!.Text)
            .ToList();

        CollectionAssert.AreEqual(new[] { "1.", "•", "•", "a)", "b)" }, labels);
    }

    [TestMethod]
    public void AHeadingIsPromotedIntoTheOutline_ByItsLevelAndWords()
    {
        var tree = Worked(OdtTexts.Document);
        var marks = tree.SelfAndDescendants().Select(OutlineMark.Of).OfType<OutlineMark>().ToList();

        Assert.AreEqual(1, marks.Count);
        Assert.AreEqual(1, marks[0].Rank);
        Assert.AreEqual("Quarterly report", marks[0].Title);
        Assert.AreEqual("quarterly-report", marks[0].Called);
    }

    [TestMethod]
    public void TheStyleSheetKeepsEachPartsAutomaticStylesApart()
    {
        const string Both =
            "<office:document-styles xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\"><office:automatic-styles><style:style style:name=\"P1\" style:family=\"paragraph\"><style:paragraph-properties fo:text-align=\"end\"/></style:style></office:automatic-styles></office:document-styles>"
            + "<office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:style=\"urn:oasis:names:tc:opendocument:xmlns:style:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\" xmlns:fo=\"urn:oasis:names:tc:opendocument:xmlns:xsl-fo-compatible:1.0\"><office:automatic-styles><style:style style:name=\"P1\" style:family=\"paragraph\"><style:paragraph-properties fo:text-align=\"center\"/></style:style></office:automatic-styles><office:body><office:text><text:p text:style-name=\"P1\">x</text:p></office:text></office:body></office:document-content>";

        var paragraph = Worked(Both).SelfAndDescendants().OfType<OdtElementNode>().Single(element => element.Is(OdtNames.Text.P));

        Assert.AreEqual(OdtAlign.Centre, ((OdtParagraphLook)paragraph.Worked!).Align, "the content part's own P1, not the styles part's");
    }

    /// <summary><paramref name="body"/> as the text of a content part binding the usual namespaces.</summary>
    private static string Wrapped(string body) =>
        "<office:document-content xmlns:office=\"urn:oasis:names:tc:opendocument:xmlns:office:1.0\" xmlns:text=\"urn:oasis:names:tc:opendocument:xmlns:text:1.0\"><office:body><office:text>"
        + body + "</office:text></office:body></office:document-content>";
}
