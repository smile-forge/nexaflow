using System.Text.RegularExpressions;

using Nexaflow.Markdown.Editing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Editing;

/// <summary>
/// A document whose source is what its writer types, as the assistant reads and edits it: lines of the source, each edit written as lines
/// ended as the document ends its own.
/// </summary>
[TestClass]
[CoversNode("writing-ai-act")]
public class LineUnitsTests
{
    private static string Made(string source, ContentChange? change)
    {
        Assert.IsNotNull(change, "the edit was asked for where it can be written");
        return WrittenState.Of(source, 0).OnceWritten(change).Document.ToString();
    }

    [TestMethod]
    public void TheSource_IsReadALineAtATime_AndAPlaceInItIsInItsLine()
    {
        var units = new LineUnits("# Title\r\n\r\nBody\r\n");

        Assert.AreEqual(4, units.Count, "a document ending its last line has an empty line after it");
        Assert.AreEqual("# Title", units[0], "a line is read without its end");
        Assert.AreEqual("Body", units[2]);
        Assert.AreEqual("# Title\r\n\r\nBody\r\n", units.Text, "read whole, it is the source");
        Assert.AreEqual(2, units.UnitAt("# Title\r\n\r\nBo".Length));
        Assert.AreEqual(0, units.UnitAt(0));
    }

    [TestMethod]
    public void Written_TakesThePlaceOfTheLines_EachLineEndedAsTheDocumentEndsItsOwn()
    {
        const string source = "one\r\ntwo\r\nthree\r\n";

        Assert.AreEqual("one\r\n2a\r\n2b\r\nthree\r\n", Made(source, new LineUnits(source).Written(1, 1, "2a\n2b")));
        Assert.AreEqual("A\r\n", Made(source, new LineUnits(source).Written(0, 2, "A")));
    }

    [TestMethod]
    public void NothingWritten_TakesTheLinesAway_WithTheirEnds()
    {
        const string source = "one\ntwo\nthree";

        Assert.AreEqual("one\nthree", Made(source, new LineUnits(source).Written(1, 1, "")));
        Assert.AreEqual("one\ntwo", Made(source, new LineUnits(source).Written(2, 2, "")), "the last line goes with the end of the one before it");
    }

    [TestMethod]
    public void WrittenBeforeALine_OrAfterTheLast_IsLinesOfTheirOwn()
    {
        const string source = "one\ntwo";

        Assert.AreEqual("zero\none\ntwo", Made(source, new LineUnits(source).Written(0, -1, "zero")));
        Assert.AreEqual("one\ntwo\nthree", Made(source, new LineUnits(source).Written(2, 1, "three")));
    }

    [TestMethod]
    public void LinesThatAreNotThere_AreNotWritten()
    {
        var units = new LineUnits("one\ntwo");

        Assert.IsNull(units.Written(2, 2, "x"));
        Assert.IsNull(units.Written(-1, 0, "x"));
        Assert.IsNull(units.Written(1, 0 - 1, "x"));
    }

    [TestMethod]
    public void Replaced_WritesWhatIsFound_InTheLinesAskedOnly_AndCountsIt()
    {
        const string source = "alpha\nalpha beta alpha\nalpha";
        var (change, count) = new LineUnits(source).Replaced(new Regex("alph(a)"), "A$1", 1, 1);

        Assert.AreEqual(2, count);
        Assert.AreEqual("alpha\nAa beta Aa\nalpha", Made(source, change));
        Assert.AreEqual((null, 0), new LineUnits(source).Replaced(new Regex("gamma"), "x", 0, 2));
    }
}
