using System.IO;
using System.Text;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Rtf.Model;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Rtf;

/// <summary>
/// The rich-text document as the page holds it, with no page around it: the RTF kept as the file holds it, the words it draws beside it,
/// what it counts, the paragraphs it is read by, and the agent's search over them — and a file that is not RTF held as one, with no words.
/// </summary>
[TestClass]
[CoversNode("rtf-file-reading")]
public class RtfDocumentTests
{
    private const string Letter = @"{\rtf1\ansi\ansicpg1252{\fonttbl{\f0 Arial;}}\pard Dear {\b Ada},\par The caf\'e9 opens at nine.\par}";

    [TestMethod]
    public void ADocumentKeepsItsRtf_AndTheWordsItDraws()
    {
        var document = RtfDocument.Of(Letter);

        Assert.IsTrue(document.IsRtf);
        Assert.AreEqual(Letter, document.Source);
        Assert.AreEqual("Dear Ada,\nThe café opens at nine.", document.Words);
        Assert.AreEqual(Letter.Length, document.Bytes);
    }

    [TestMethod]
    [CoversNode("rtf-viewer-footer")]
    public void ItCountsWordsAndParagraphs_AsTheFooterGivesThem()
    {
        var document = RtfDocument.Of(Letter);

        Assert.AreEqual(7, document.WordCount);
        Assert.AreEqual(2, document.ParagraphCount);
        CollectionAssert.AreEqual(new[] { "Dear Ada,", "The café opens at nine." }, document.Paragraphs.ToArray());
    }

    [TestMethod]
    [CoversNode("rtf-viewer-error")]
    public void AFileThatDoesNotOpenAsRtf_IsHeldWithNoWords()
    {
        var document = RtfDocument.Of("Just some words, saved with the wrong name.");

        Assert.IsFalse(document.IsRtf);
        Assert.AreEqual(string.Empty, document.Words);
        Assert.AreEqual(0, document.WordCount);
        Assert.AreEqual(0, document.Paragraphs.Count);
        Assert.AreEqual(43, document.Bytes, "its size is still the file's");
    }

    [TestMethod]
    public void NothingReadYet_IsEmpty()
    {
        Assert.AreEqual(0, RtfDocument.Empty.WordCount);
        Assert.AreEqual(0, RtfDocument.Empty.ParagraphCount);
        Assert.AreEqual(0, RtfDocument.Empty.Paragraphs.Count);
    }

    [TestMethod]
    public async Task ItIsReadThroughTheFileSystem_AByteToACharacter()
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("rtfdocument").FullName, "letter.rtf");
        File.WriteAllBytes(path, [.. Encoding.ASCII.GetBytes(@"{\rtf1\ansi\ansicpg1251\pard "), 0xE4, .. Encoding.ASCII.GetBytes(@"\par}")]);

        var document = await RtfDocument.ReadAsync(VirtualFileSystem.Instance, path);

        Assert.AreEqual('ä', document.Source[^6], "one character per byte, undecoded");
        Assert.AreEqual("д", document.Words, "decoded by the reader in the code page the document names");
    }

    [TestMethod]
    [CoversNode("rtf-find")]
    public void TheAgentsSearch_NamesEachParagraphHoldingAMatch_ByItsNumber_UpToTheCap()
    {
        var body = string.Concat(Enumerable.Range(1, 5).Select(i => $@"Ada line {i}\par "));
        var document = RtfDocument.Of(@"{\rtf1\ansi\pard " + body + "}");
        Assert.IsTrue(TextSearchMatcher.TryCreate(new SearchRequest("Ada"), out var matcher, out _));

        var outcome = document.Search(matcher, cap: 3, CancellationToken.None);

        Assert.AreEqual(5, outcome.MatchCount, "every one counted");
        CollectionAssert.AreEqual(new[] { "paragraph 1", "paragraph 2", "paragraph 3" }, outcome.Hits.Select(h => h.Label).ToArray(), "no more than the cap handed back");
    }

    [TestMethod]
    [CoversNode("rtf-find")]
    public void ASearchThatFindsNothing_SaysSo()
    {
        Assert.IsTrue(TextSearchMatcher.TryCreate(new SearchRequest("par"), out var matcher, out _));

        var outcome = RtfDocument.Of(Letter).Search(matcher, cap: 200, CancellationToken.None);

        Assert.AreEqual(0, outcome.MatchCount, "\\par is a control word, not a word the document says");
    }
}
