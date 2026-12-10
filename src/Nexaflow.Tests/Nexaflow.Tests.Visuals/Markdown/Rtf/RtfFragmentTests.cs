using System.Linq;

using Nexaflow.Markdown.Export;
using Nexaflow.Markdown.Prose;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Markdown.Rtf;

/// <summary>
/// Words written into an RTF document as a paste is: what its head names read so the paste uses the same numbers, and what the paste
/// names besides added to its tables — or tables of their own, where it has none — with every one of the document's own left as it was.
/// </summary>
[TestClass]
[CoversNode("rtf-paste")]
public class RtfFragmentTests
{
    private const string Headed = @"{\rtf1\ansi\deff0{\fonttbl{\f0\fswiss Arial;}{\f3\fmodern Courier New;}}{\colortbl ;\red255\green0\blue0;}\f0 Hello\par}";

    [TestMethod]
    public void AHead_IsReadForItsFontsByNumber_ItsColoursByPlace_AndWhereEachTableCloses()
    {
        var header = RtfHeader.Read(Headed);

        CollectionAssert.AreEqual(new[] { (0, "Arial"), (3, "Courier New") }, header.Fonts.ToArray());
        CollectionAssert.AreEqual(new uint?[] { null, 0xFFFF0000 }, header.Colours.ToArray());
        Assert.AreEqual('}', Headed[header.FontsEnd!.Value]);
        Assert.AreEqual(Headed.IndexOf(@";}\f0", StringComparison.Ordinal) + 1, header.ColoursEnd);
    }

    [TestMethod]
    public void AHeadWithNoTables_SaysWhereTheyGo()
    {
        const string bare = @"{\rtf1\ansi Hello\par}";
        var header = RtfHeader.Read(bare);

        Assert.AreEqual(0, header.Fonts.Count);
        Assert.IsNull(header.FontsEnd);
        Assert.IsNull(header.ColoursEnd);
        Assert.AreEqual(bare.IndexOf("Hello", StringComparison.Ordinal), header.TablesAt, "after the words naming the format");
    }

    [TestMethod]
    public void AFragment_UsesTheDocumentsNumbers_AndAddsOnlyWhatItLacks()
    {
        var pasted = new ExportDocument(
        [
            new ExportParagraph([new ExportLooked(new TextLook { Font = "arial", Ink = 0xFFFF0000 }, [new ExportText("same")]),
                                 new ExportLooked(new TextLook { Font = "Georgia", Ink = 0xFF00FF00 }, [new ExportText("new")])]),
        ]);

        var fragment = new RtfWriter().Fragment(pasted, RtfHeader.Read(Headed));

        StringAssert.Contains(fragment.Words, @"\f0\cf1 same", "a face and a colour the document names, by its own numbers");
        StringAssert.Contains(fragment.Words, @"\f4\cf2 new", "a face it lacks numbered past its highest; a colour past its last");
        Assert.AreEqual(2, fragment.Named.Count);
        StringAssert.Contains(fragment.Named[0].Text, "Georgia;");
        Assert.AreEqual(@"\red0\green255\blue0;", fragment.Named[1].Text);
    }

    [TestMethod]
    public void AFragmentOfSeveralBlocks_IsAParagraphEachInAGroupOfItsOwn()
    {
        var pasted = new ExportDocument(
        [
            new ExportHeading(1, null, [new ExportText("Title")]),
            new ExportParagraph([new ExportText("one "), new ExportStyled(ExportStyle.Strong, [new ExportText("two")])]),
            new ExportList([new ExportItem([new ExportParagraph([new ExportText("item")])], "•")], null, Loose: false),
        ]);

        var words = new RtfWriter().Fragment(pasted, RtfHeader.Read(Headed)).Words;
        var document = Headed.Replace(@"Hello\par}", words + @"\par}");
        var read = Nexaflow.Markdown.Engine.DrawnText.Of(RtfParser.Parse(document)).Text;

        StringAssert.Contains(read, "Title\none two\n•\titem");
        Assert.AreEqual(words.Count(c => c == '{'), words.Count(c => c == '}'), "every group it opens, it closes");
    }
}
