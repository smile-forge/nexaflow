using System.IO;
using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.Writing.ViewModels;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Surface;
using Nexaflow.IO.Common;
using Nexaflow.Markdown.Engine;
using Nexaflow.Features.Writing.Markdown;

namespace Nexaflow.Tests.Features.Search;

/// <summary>
/// The markdown editor as a searchable page. It searches whatever surface is showing and never switches the
/// view: source-box search selects in the source; rendered search is delegated to the view. The agent's
/// non-display search reads the document source.
/// </summary>
[TestClass]
[CoversNode("markdown-find")]
public sealed class MarkdownSearchableTests : SearchableContentConformanceTests
{
    // "alpha42" appears only in lower case; "alpha\d+" matches it but never appears verbatim.
    private const string Document = """
        # Release notes

        The alpha42 build fixes the importer.

        ## Known issues

        Nothing to report.

        Tracking alpha42 until the next drop.
        """;

    private string? _path;

    protected override string LiteralTermInContent => "alpha42";
    protected override string RegexOnlyPattern     => @"alpha\d+";

    /// <summary>A shell whose RunOnUiAsync runs the action inline — the display path marshals through it.</summary>
    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>())
             .Returns(ci => ci.Arg<Func<Task<SearchOutcome>>>()());
        return shell;
    }

    protected override async Task<ISearchable> CreateAsync()
    {
        _path = Path.Combine(TestTemp.Root, "nexasearch_" + Guid.NewGuid().ToString("N") + ".md");
        File.WriteAllText(_path, Document);
        var vm = new WritingViewModel(new MarkdownWritingFormat(), _path, Shell(), VirtualFileSystem.Instance);
        await vm.Loaded;
        return vm;
    }

    [TestCleanup]
    public void Cleanup()
    {
        if (_path is not null && File.Exists(_path)) File.Delete(_path);
    }

    protected override string Snapshot(ISearchable page)
    {
        var vm = (WritingViewModel)page;
        return $"{vm.SearchMatchCount}|{vm.IsSearchActive}|{vm.CurrentSearchTerm}|{vm.ViewMode}";
    }

    // ── Agent (non-display) reads the source, never touches the view ──────────

    [TestMethod]
    public void AgentSearch_ReadsSource_RegardlessOfViewMode() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Rendered;   // rendered view is showing

        var outcome = await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: false, default);

        Assert.AreEqual(2, outcome.MatchCount, "the document source has two 'alpha42' lines");
        Assert.IsFalse(vm.IsSearchActive, "a non-display search changes nothing on screen");
        Assert.IsTrue(outcome.Hits.All(h => int.TryParse(h.Id, out _)), "ids are source line numbers");
    });

    // ── Source mode: match and select in the source box ───────────────────────

    [TestMethod]
    public void DisplayingInSourceMode_SelectsInTheSourceBox() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Source;

        (int Offset, int Length)? span = null;
        vm.SourceSelectionRequested += (o, l) => span ??= (o, l);

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);

        Assert.AreEqual(2, vm.SearchMatchCount);
        Assert.IsTrue(vm.IsSearchActive);
        Assert.AreEqual(WritingViewMode.Source, vm.ViewMode, "the search never switches the view");
        Assert.IsNotNull(span, "the first match is selected in the source box");
        Assert.AreEqual(LiteralTermInContent, vm.Source.Substring(span!.Value.Offset, span.Value.Length),
            "the box is told to select the match itself");
    });

    [TestMethod]
    public void DisplayingSearch_NeverSwitchesTheView() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Rendered;      // rendered
        vm.FindInRendered = (_, _) => [new RenderedMatch(0, "The alpha42 build fixes the importer.")];

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);

        Assert.AreEqual(WritingViewMode.Rendered, vm.ViewMode, "a rendered-mode search stays in the rendered view");
        Assert.AreEqual(1, vm.SearchMatchCount, "the rendered surface's own match count is used");
    });

    // ── Rendered mode: delegated to the view ──────────────────────────────────

    [TestMethod]
    public void DisplayingInRenderedMode_DelegatesToTheRenderedSurface() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Rendered;

        TextSearchMatcher? handed = null;
        vm.FindInRendered = (m, _) => { handed = m; return [new RenderedMatch(0, "preview")]; };

        var outcome = await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);

        Assert.IsNotNull(handed, "the rendered surface is asked to run the search");
        Assert.AreEqual(1, outcome.MatchCount);
    });

    [TestMethod]
    public void SwitchingToRendered_CarriesTheSearchOn_FromTheMatchTheReaderWasOn() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Source;

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);
        vm.FindNextMatchCommand.Execute(null);   // on to the second of them

        int? from = null;
        vm.FindInRendered = (_, at) => { from = at; return [new RenderedMatch(0, "a"), new RenderedMatch(1, "b")]; };

        vm.ViewMode = WritingViewMode.Rendered;   // slid back to the rendered view
        Assert.IsTrue(vm.IsSearchActive, "the search is the reader's, not the surface's");

        vm.CarrySearchToShownSurface();             // what the view does once the rendered surface is laid out

        Assert.AreEqual(vm.Source.LastIndexOf(LiteralTermInContent, StringComparison.Ordinal), from, "taken up at the second match");
        Assert.AreEqual(2, vm.SearchMatchCount, "and counted on the surface now showing");
    });

    [TestMethod]
    public void SwitchingToSource_CarriesTheSearchOn_FromTheMatchTheReaderWasOn() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Rendered;

        var second = vm.Source.LastIndexOf(LiteralTermInContent, StringComparison.Ordinal);
        vm.FindInRendered = (_, _) => [new RenderedMatch(0, "a"), new RenderedMatch(1, "b")];
        vm.RenderedFound = () => ([(second, LiteralTermInContent.Length)], 0);   // the reader stepped on to the second

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);

        (int Offset, int Length)? selected = null;
        vm.SourceSelectionRequested += (offset, length) => selected = (offset, length);

        vm.ViewMode = WritingViewMode.Source;
        vm.CarrySearchToShownSurface();

        Assert.IsTrue(vm.IsSearchActive);
        Assert.AreEqual((second, LiteralTermInContent.Length), selected, "the raw box selects the match the reader was on");
    });

    [TestMethod]
    public void ASearchClearedBeforeTheNewSurfaceIsLaidOut_IsNotTakenUpOnIt() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Source;
        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);

        vm.ViewMode = WritingViewMode.Rendered;
        vm.ClearSearchCommand.Execute(null);

        var asked = false;
        vm.FindInRendered = (_, _) => { asked = true; return []; };
        vm.CarrySearchToShownSurface();

        Assert.IsFalse(asked, "nothing is searched for");
        Assert.IsFalse(vm.IsSearchActive);
    });

    // ── Both halves of the split, and the marks beside them ──────────────────

    [TestMethod]
    public void InTheSourceView_EveryMatchIsWashed_AndSteppingMovesTheOneLookedAt() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Source;

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);

        Assert.AreEqual(2, vm.SourceSearch.Places.Count, "every match, not only the one selected");
        Assert.AreEqual(0, vm.SourceSearch.At);

        vm.FindNextMatchCommand.Execute(null);
        Assert.AreEqual(1, vm.SourceSearch.At, "the next one is the one looked at");
    });

    [TestMethod]
    public void InTheSourceView_TheSearchGoesOn_AsTheDocumentIsWrittenIn_WithoutPickingAnythingOut() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Source;

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);
        vm.FindNextMatchCommand.Execute(null);   // on to the second of them

        var picked = 0;
        vm.SourceSelectionRequested += (_, _) => picked++;

        vm.Document.WriteWhole($"Also {LiteralTermInContent} here.\n\n" + vm.Source);

        Assert.AreEqual(3, vm.SearchMatchCount, "the one written in is found too");
        Assert.AreEqual(2, vm.SourceSearch.At, "and the one looked at is still the one it was, third now");
        Assert.AreEqual(0, picked, "nothing is picked out under the reader while they write");
    });

    [TestMethod]
    public void InTheSplit_TheRawHalfWashesWhatTheRenderedHalfFound_AndFollowsItsSteps() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Split;

        IReadOnlyList<(int Start, int Length)> places = [(10, 7), (90, 7)];
        var at = 0;
        vm.FindInRendered = (_, _) => [new RenderedMatch(0, "a"), new RenderedMatch(1, "b")];
        vm.RenderedFound = () => (places, at);
        vm.StepRendered = delta => at = (at + delta + places.Count) % places.Count;

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);

        CollectionAssert.AreEqual(places.ToArray(), vm.SourceSearch.Places.ToArray(), "the one search, shown in both halves");
        Assert.AreEqual(0, vm.SourceSearch.At);

        vm.FindNextMatchCommand.Execute(null);
        Assert.AreEqual(1, vm.SourceSearch.At, "a step in the rendered half moves the one looked at in the raw half too");
    });

    [TestMethod]
    public void WithTheRenderedViewAlone_TheRawHalfWashesNothing() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Rendered;
        vm.FindInRendered = (_, _) => [new RenderedMatch(0, "a")];
        vm.RenderedFound = () => ([(10, 7)], 0);

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);

        Assert.AreEqual(0, vm.SourceSearch.Places.Count, "it is not showing");
    });

    [TestMethod]
    public void TheMarks_AreReadAgain_WhenTheRenderedSurfaceIsLaidOutAgain() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Rendered;

        IReadOnlyList<double> marks = [0.1];
        vm.FindInRendered = (_, _) => [new RenderedMatch(0, "a"), new RenderedMatch(1, "b")];
        vm.RenderedMarkPositions = () => marks;

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);
        CollectionAssert.AreEqual(new[] { 0.1 }, vm.MiniMapMarks.ToArray());

        marks = [0.1, 0.6];   // a section opened, and the second match is on the page now
        vm.RenderedLaidOut();

        CollectionAssert.AreEqual(new[] { 0.1, 0.6 }, vm.MiniMapMarks.ToArray(), "the strip follows the page");
    });

    [TestMethod]
    public void InTheSourceView_TheMarksAreWhereTheSourceBoxStandsThem_AndAreReadAgainWhenItIsLaidOutAgain() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Source;

        IReadOnlyList<double> marks = [0.2, 0.3];
        (IReadOnlyList<(int Offset, int Length)> Places, int At)? washed = null;
        vm.SourceMarkPositions = () => washed is { Places.Count: > 0 } ? marks : [];
        vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(WritingViewModel.SourceSearch)) washed = vm.SourceSearch; };

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);
        CollectionAssert.AreEqual(new[] { 0.2, 0.3 }, vm.MiniMapMarks.ToArray(), "the marks are read once the box has what it washes");

        marks = [0.2, 0.9];   // laid further down, the second stands lower than its line said
        vm.SourceLaidOut();

        CollectionAssert.AreEqual(new[] { 0.2, 0.9 }, vm.MiniMapMarks.ToArray(), "the strip follows the box's page");
    });

    [TestMethod]
    public void ClearingSearch_LeavesTheViewModeUntouched() => WithPage(async page =>
    {
        var vm = (WritingViewModel)page;
        vm.ViewMode = WritingViewMode.Rendered;
        vm.FindInRendered = (_, _) => [new RenderedMatch(0, "x")];

        await vm.SearchAsync(new SearchRequest(LiteralTermInContent), display: true, default);
        vm.ClearSearchCommand.Execute(null);

        Assert.IsFalse(vm.IsSearchActive);
        Assert.AreEqual(WritingViewMode.Rendered, vm.ViewMode, "clearing a search does not change the view mode");
    });
}
