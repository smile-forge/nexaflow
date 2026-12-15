using System.Text.RegularExpressions;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine.Rtf;
using Nexaflow.Markdown.Rtf;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Markdown.Rtf;

/// <summary>
/// An RTF document as the assistant reads and edits it: the paragraphs it draws, and every edit of them written as a reader's would be —
/// through RTF's own edits — so the words go in set as those they replace and nothing this reader does not draw changes.
/// </summary>
[TestClass]
[CoversNode("writing-rtf")]
public class RtfParagraphUnitsTests
{
    private const string Letter = @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}}\pard Dear {\b Ada},\par The caf\'e9 opens.\par}";

    private const string Table = @"{\rtf1\ansi Before\par\trowd\cellx1000\cellx2000 \intbl one\cell two\cell\row\pard After\par}";

    private static string Made(string source, ContentChange? change)
    {
        Assert.IsNotNull(change, "the edit was asked for where it can be written");
        return WrittenState.Of(source, 0).OnceWritten(change).Document.ToString();
    }

    private static string[] Paragraphs(string source)
    {
        var units = RtfParagraphUnits.Of(source);
        return [.. Enumerable.Range(0, units.Count).Select(index => units[index])];
    }

    [TestMethod]
    public void ADocument_IsReadAParagraphToALine_AsTheWordsItDraws()
    {
        var units = RtfParagraphUnits.Of(Letter);

        CollectionAssert.AreEqual(new[] { "Dear Ada,", "The caf\u00E9 opens." }, Paragraphs(Letter), "no control word, no font name; an escape read as its letter");
        Assert.AreEqual("Dear Ada,\nThe caf\u00E9 opens.", units.Text);
        Assert.AreEqual(1, units.UnitAt(Letter.IndexOf("caf", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void ALineBrokenInAParagraph_IsReadAsALineSeparator_AndARowAsItsCellsATabApart()
    {
        Assert.AreEqual("one\u2028two", string.Join(" | ", Paragraphs(@"{\rtf1\ansi one\line two\par}")));
        Assert.AreEqual("Before | one\ttwo | After", string.Join(" | ", Paragraphs(Table)));
    }

    [TestMethod]
    public void AParagraphWrittenOver_IsSetAsItsFirstWords_AndTheMachineryRoundItStays()
    {
        const string source = @"{\rtf1\ansi {\b Bold} plain\par Second\par}";
        var edited = Made(source, RtfParagraphUnits.Of(source).Written(0, 0, "Written"));

        CollectionAssert.AreEqual(new[] { "Written", "Second" }, Paragraphs(edited));
        StringAssert.Contains(edited, @"{\b Written", "set bold, as the words it replaced began");
        Assert.AreEqual(edited.Count(letter => letter == '{'), edited.Count(letter => letter == '}'), "no group left open");
    }

    [TestMethod]
    public void EachLineWritten_IsAParagraph()
    {
        var edited = Made(Letter, RtfParagraphUnits.Of(Letter).Written(1, 1, "One.\nTwo."));

        CollectionAssert.AreEqual(new[] { "Dear Ada,", "One.", "Two." }, Paragraphs(edited));
        StringAssert.Contains(edited, @"{\fonttbl{\f0 Arial;}}", "what this reader does not draw is as it was");
    }

    [TestMethod]
    public void NothingWritten_TakesTheParagraphsAway()
    {
        CollectionAssert.AreEqual(new[] { "The caf\u00E9 opens." }, Paragraphs(Made(Letter, RtfParagraphUnits.Of(Letter).Written(0, 0, ""))));
        CollectionAssert.AreEqual(new[] { "Dear Ada," }, Paragraphs(Made(Letter, RtfParagraphUnits.Of(Letter).Written(1, 1, ""))));
    }

    [TestMethod]
    public void WrittenBeforeAParagraph_OrAfterTheLast_IsAParagraphOfItsOwn()
    {
        CollectionAssert.AreEqual(new[] { "Dear Ada,", "Between.", "The caf\u00E9 opens." }, Paragraphs(Made(Letter, RtfParagraphUnits.Of(Letter).Written(1, 0, "Between."))));
        CollectionAssert.AreEqual(new[] { "Dear Ada,", "The caf\u00E9 opens.", "After." }, Paragraphs(Made(Letter, RtfParagraphUnits.Of(Letter).Written(2, 1, "After."))));
    }

    [TestMethod]
    public void ATablesRow_IsNeverWrittenOver_ButItsWordsAreReplaced()
    {
        var units = RtfParagraphUnits.Of(Table);
        Assert.IsNull(units.Written(1, 1, "gone"), "a table stays a table");
        Assert.IsNull(units.Written(0, 2, "gone"));

        var (change, count) = units.Replaced(new Regex("two"), "2", 0, 2);
        Assert.AreEqual(1, count);
        Assert.AreEqual("Before | one\t2 | After", string.Join(" | ", Paragraphs(Made(Table, change))));
    }

    [TestMethod]
    public void Replaced_FindsTheWordsDrawn_NeverAControlWord_AndAnEscapeAsItsLetter()
    {
        var units = RtfParagraphUnits.Of(Letter);

        Assert.AreEqual((null, 0), units.Replaced(new Regex("par|ansi|Arial"), "x", 0, 1), "only what is drawn is found");

        var (change, count) = units.Replaced(new Regex("caf\u00E9"), "bar", 0, 1);
        Assert.AreEqual(1, count);

        var edited = Made(Letter, change);
        CollectionAssert.AreEqual(new[] { "Dear Ada,", "The bar opens." }, Paragraphs(edited));
        Assert.IsFalse(edited.Contains(@"\'e9", StringComparison.Ordinal), "the escape went with the letter it was");
        Assert.AreEqual("Dear Ada, The bar opens.", RtfParser.Text(edited).Replace('\n', ' '));
    }
}
