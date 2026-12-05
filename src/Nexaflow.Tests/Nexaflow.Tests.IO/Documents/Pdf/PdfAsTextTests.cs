using System.Text.RegularExpressions;
using Nexaflow.IO.Documents.Pdf;
using Nexaflow.Tests.Fixtures;
using UglyToad.PdfPig.Tokens;

namespace Nexaflow.Tests.IO.Documents.Pdf;

/// <summary>
/// A PDF written out as the text the engine reads: the objects its pages draw with, the shared first and each page after, what
/// is drawn decoded and what is data held back.
/// </summary>
[TestClass]
[CoversNode("pdf-document-ast")]
public class PdfAsTextTests
{
    [TestMethod]
    public void APageIsItsObjectThenTheOperatorsItIsDrawnWith()
    {
        var read = Read("text.pdf");
        var page = Pages(read.Text)[0];

        Assert.IsTrue(read.Text.StartsWith($"{PdfAsText.Header}\n{PdfAsText.Shared}\n", StringComparison.Ordinal), "a header, then the shared");
        StringAssert.Contains(page, "/Type /Page");
        StringAssert.Contains(page, "/MediaBox", "what it inherits, said on it");
        StringAssert.Contains(page, "BT", "its operators");
        StringAssert.Contains(page, "\nstream\n");
        Assert.IsFalse(page.Contains("/Parent", StringComparison.Ordinal), "and nothing of the tree it hung in");
        Assert.IsFalse(page.Contains("/Filter", StringComparison.Ordinal), "its contents decoded");
    }

    [TestMethod]
    public void APageDrawnFromAnArrayHeldApart_NamesItsStreamsItself()
    {
        var page = Pages(Read("contents-array.pdf").Text)[0];

        StringAssert.Contains(page, "/Contents [4 0 R]", "the streams named on the page, not through an array no object of the text holds");
        StringAssert.Contains(page, PdfSamples.BodyNeedle, "and written with it");
    }

    [TestMethod]
    public void APictureIsHeld_ItsDataLeftInTheDocument()
    {
        var read = Read("image-only.pdf");
        var pictures = Objects(read.Text).Where(found => found.Said.Contains("/Subtype /Image", StringComparison.Ordinal)).ToList();

        Assert.AreEqual(1, pictures.Count);
        Assert.IsTrue(read.Held.Contains(pictures[0].Number), "held");
        StringAssert.Contains(pictures[0].Said, $"/{PdfAsText.HeldKey} true");
        Assert.IsFalse(pictures[0].Said.Contains("stream", StringComparison.Ordinal), "with none of its data");
    }

    [TestMethod]
    public void APictureEveryPageDrawsIsWrittenOnce_AmongTheShared()
    {
        var read = Read("repeated-image.pdf");
        var firstPage = read.Text.IndexOf($"{PdfAsText.Page}1\n", StringComparison.Ordinal);
        var pictures = Objects(read.Text).Where(found => found.Said.Contains("/Subtype /Image", StringComparison.Ordinal)).ToList();

        Assert.AreEqual(2, read.Pages);
        Assert.AreEqual(2, Pages(read.Text).Count);
        Assert.AreEqual(1, pictures.Count, "one picture, however many pages draw it");
        Assert.IsTrue(pictures[0].At < firstPage, "written before any page");
    }

    [TestMethod]
    public void EveryReferenceNamesAnObjectWritten_OrAPage()
    {
        var read = Read("repeated-image.pdf");
        var written = Objects(read.Text).Select(found => found.Number).ToHashSet();

        foreach (Match reference in Regex.Matches(read.Text, @"(\d+) (\d+) R\b"))
            Assert.IsTrue(written.Contains(long.Parse(reference.Groups[1].Value)), $"{reference.Value} is written");
    }

    [TestMethod]
    public void ValuesAreWrittenInPdfsOwnSyntax()
    {
        Assert.AreEqual("3", PdfSyntax.Number(3));
        Assert.AreEqual("-1.5", PdfSyntax.Number(-1.5));
        Assert.AreEqual("0.0000001", PdfSyntax.Number(1e-7), "never in exponent form");

        Assert.AreEqual("/A#20B", Written(NameToken.Create("A B")), "a space in a name, spelled");
        Assert.AreEqual(@"(a\(b\)\\)", Written(new StringToken(@"a(b)\")), "brackets and backslashes escaped");
        Assert.AreEqual("<00FF>", Written(new HexToken("00FF".ToCharArray())));
        Assert.AreEqual("[1 /N true]", Written(new ArrayToken([new NumericToken(1), NameToken.Create("N"), BooleanToken.True])));
        Assert.AreEqual("<< /K 2 0 R >>", Written(new DictionaryToken(new Dictionary<NameToken, IToken>
        {
            [NameToken.Create("K")] = new IndirectReferenceToken(new UglyToad.PdfPig.Core.IndirectReference(2, 0)),
        })));
    }

    private static PdfTextDocument Read(string sample)
    {
        using var document = PdfOpening.TryOpen(File.OpenRead(TestSampleData.Path("pdf", sample)), default);
        Assert.IsNotNull(document, $"{sample} should open");

        return PdfAsText.Read(document, default);
    }

    private static string Written(IToken token)
    {
        var text = new System.Text.StringBuilder();
        PdfSyntax.Write(token, text);
        return text.ToString();
    }

    /// <summary>The text of each page, from its opening line to the next's.</summary>
    private static List<string> Pages(string text) =>
        Regex.Split(text, $@"(?m)^(?={Regex.Escape(PdfAsText.Page)}\d+$)").Skip(1).ToList();

    /// <summary>Every object written: its number, where it starts, and what it says up to its data or its end.</summary>
    private static IEnumerable<(long Number, int At, string Said)> Objects(string text)
    {
        foreach (Match found in Regex.Matches(text, @"(?m)^(\d+) \d+ obj\n"))
        {
            var from = found.Index + found.Length;
            var end = text.IndexOf("\nendobj", from, StringComparison.Ordinal);
            var stream = text.IndexOf("\nstream\n", from, StringComparison.Ordinal);
            var said = text[from..(stream >= 0 && stream < end ? stream : end)];

            yield return (long.Parse(found.Groups[1].Value), found.Index, said + (stream >= 0 && stream < end ? "\nstream" : ""));
        }
    }
}
