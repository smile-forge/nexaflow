using Nexaflow.Features.Writing.Markdown;
using Nexaflow.IO.Documents;
using Nexaflow.IO.Documents.Writing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Writing.Markdown;

/// <summary>What the Markdown sub-feature tells the Writing page a Markdown document is.</summary>
[TestClass]
[CoversNode("writing-markdown")]
public class MarkdownWritingFormatTests
{
    private readonly MarkdownWritingFormat _markdown = new();

    [TestMethod]
    public void ADocument_IsWrittenInMarkdown_AndATune_InItsOwnNotation()
    {
        Assert.AreEqual(ContentLanguages.MarkdownLanguage, _markdown.WrittenIn(@"C:\notes\readme.md"), "Markdown is what a document is written in where nothing names a language");
        Assert.AreEqual("abc", _markdown.WrittenIn(@"C:\tunes\reel.abc"));
        Assert.AreEqual("lilypond", _markdown.WrittenIn(@"C:\tunes\air.ly"));
    }

    [TestMethod]
    public void SaveAs_OffersAPackageFirst_AndATuneOnlyItsOwnType()
    {
        CollectionAssert.AreEqual(new[] { MarkdownPackage.Extension, ".md" },
            _markdown.SaveTypesFor(@"C:\notes\readme.md").Select(type => type.Extension).ToArray(), "a package first, its attachments in it");
        CollectionAssert.AreEqual(new[] { ".abc" },
            _markdown.SaveTypesFor(@"C:\tunes\reel.abc").Select(type => type.Extension).ToArray(), "a tune stays a tune");
    }

    [TestMethod]
    public void ADocument_HasEveryView_AndAnOutline_ItsLinesEachALineFeedWhileOpen()
    {
        Assert.AreEqual(WritingViews.Rendered | WritingViews.Source | WritingViews.Split, _markdown.Views);
        Assert.IsTrue(_markdown.HasOutline);
        Assert.IsTrue(_markdown.WritesAsTyped, "its source is what the writer types");
        Assert.AreEqual(WritingLineEnds.LineFeeds, _markdown.LineEnds);
        Assert.IsNotNull(_markdown.Package);
        Assert.IsTrue(_markdown.Package.Names(@"C:\notes\pets.mdz"));
        CollectionAssert.IsSubsetOf(new[] { ".md", ".markdown", ".mdz", ".abc", ".ly" }, _markdown.Extensions.ToArray());
    }
}
