using System.IO;
using System.Text;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Writing.Rtf;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Search;

/// <summary>
/// A rich-text document's Writing page as a searchable page. The assistant's search reads the words the document draws — a control word
/// is never a match, and a letter written as an escape is found as the letter — numbered by paragraph, as the assistant reads them.
/// </summary>
[TestClass]
[CoversNode("rtf-find")]
public sealed class RtfSearchableTests : SearchableContentConformanceTests
{
    // "alpha42" appears only in lower case; "alpha\d+" matches it but never appears verbatim.
    private const string Document =
        @"{\rtf1\ansi\ansicpg1252\pard The importer was fixed in {\b alpha42}.\par The caf\'e9 is closed.\par}";

    private readonly List<string> _paths = [];

    protected override string LiteralTermInContent => "alpha42";
    protected override string RegexOnlyPattern => @"alpha\d+";

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>()).Returns(call => call.Arg<Func<Task<SearchOutcome>>>()());
        return shell;
    }

    protected override async Task<ISearchable> CreateAsync()
    {
        var path = Path.Combine(TestTemp.Root, $"nexasearch_{Guid.NewGuid():N}.rtf");
        File.WriteAllText(path, Document, Encoding.Latin1);
        _paths.Add(path);

        var vm = new WritingViewModel(new RtfWritingFormat(), path, Shell(), VirtualFileSystem.Instance);
        await vm.Loaded;
        return vm;
    }

    [TestCleanup]
    public void Cleanup()
    {
        foreach (var path in _paths)
            if (File.Exists(path)) File.Delete(path);
    }

    protected override string Snapshot(ISearchable page)
    {
        var vm = (WritingViewModel)page;
        return $"{vm.SearchMatchCount}|{vm.IsSearchActive}|{vm.CurrentSearchTerm}";
    }

    [TestMethod]
    public void AControlWordIsNeverAMatch() => WithPage(async page =>
    {
        var outcome = await page.SearchAsync(new SearchRequest("par"), display: false, default);

        Assert.AreEqual(0, outcome.MatchCount, "\\par breaks a paragraph; it is not a word the document says");
        Assert.IsFalse(outcome.Failed);
    });

    [TestMethod]
    public void ALetterWrittenAsAnEscapeIsFoundAsTheLetter() => WithPage(async page =>
    {
        var outcome = await page.SearchAsync(new SearchRequest("caf\u00E9"), display: false, default);

        Assert.AreEqual(1, outcome.MatchCount);
        Assert.AreEqual("paragraph 2", outcome.Hits.Single().Label, "hits are numbered as the assistant reads paragraphs");
    });
}
