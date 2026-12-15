using Microsoft.VisualStudio.TestTools.UnitTesting;

using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Editing;

/// <summary>What a source comes to, as its parser counts it: carried through each change it writes, the same as counting afresh.</summary>
[TestClass]
public sealed class SourceStatsTests
{
    [TestMethod]
    [CoversNode("markdown-doc-stats")]
    public void TheWordsAndLines_CarriedThroughEachWrite_AreWhatCountingAfreshGives()
    {
        var parser = Parser("# Title\n\nBody text here.\n");
        Assert.AreEqual("5 words, 3 lines", Said(parser), "the trailing newline ends the third line rather than starting a fourth");

        // A word split in two, a line broken, a word joined back, a whole line taken away: each counted by what it touched.
        foreach (var (start, length, text) in new[] { (11, 0, " "), (16, 0, "\n"), (11, 1, ""), (0, 8, "") })
        {
            Assert.IsNotNull(parser.Rewrite(ContentChange.Write(start, length, text), start));
            Assert.AreEqual(Said(Parser(parser.Source.ToString())), Said(parser), $"after writing '{text}' at {start}");
        }
    }

    [TestMethod]
    [CoversNode("markdown-doc-stats")]
    public void NothingWritten_IsNoLines_NotOneBlankOne() => Assert.AreEqual("0 words, 0 lines", Said(Parser(string.Empty)));

    private static SourceParser Parser(string text)
    {
        var language = ContentLanguages.Markdown;
        var source = ContentDocument.Of(text);
        var reading = new SourceReading(language, "markdown", int.MaxValue, int.MaxValue);
        return language.Source!.Invoke(source, reading);
    }

    private static string Said(SourceParser parser)
    {
        var said = parser.Stats(0).Said;
        return $"{said[0].Count} words, {said[1].Count} lines";
    }
}
