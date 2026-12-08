using System;
using System.Collections.Generic;
using System.Linq;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.WindowsSearch;
using Nexaflow.Features.WindowsSearch.Models;
using Nexaflow.Features.WindowsSearch.Services;
using Nexaflow.Features.WindowsSearch.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.WindowsSearch;

/// <summary>
/// What a search decides in no view: where it looks and what that scope grants and is called; how a refinement joins the
/// query and when the index's answer still has to be judged; how a result set stands; what the assistant is told about a
/// folder's index coverage — and, through the page, what opening a result opens and which question the banner asks.
/// </summary>
[TestClass]
public class SearchModelTests
{
    // ── The scope ─────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("search-scope-root")]
    public void AFolderScope_SearchesAndScansThatFolder_AndIsNamedByIt()
    {
        var scope = new SearchScope(@"C:\work", []);

        Assert.IsTrue(scope.CanSearch);
        Assert.IsFalse(scope.IsAcrossDrives, "a folder is asked of the index as one scope");
        CollectionAssert.AreEqual(new[] { @"C:\work" }, scope.ScanRoots.ToArray());
        Assert.AreEqual(@"C:\work", scope.SecurityContext);
        Assert.AreEqual(@"C:\work", scope.Label);
        Assert.AreEqual("'C:\\work'", scope.Description);
        CollectionAssert.AreEqual(new[] { @"C:\work" }, scope.Grant.Folders.ToArray());
    }

    [TestMethod]
    [CoversNode("search-scope-root")]
    public void AThisPcScope_SearchesEveryDrive_AndIsNamedThisPc()
    {
        var scope = new SearchScope(string.Empty, SearchScope.DrivesFrom(@"C:\;D:\"));

        Assert.IsTrue(scope.CanSearch);
        Assert.IsTrue(scope.IsAcrossDrives);
        Assert.IsTrue(scope.CanScan, "a whole-machine scan can be chosen — it is only ever offered, never started");
        CollectionAssert.AreEqual(new[] { @"C:\", @"D:\" }, scope.ScanRoots.ToArray());
        Assert.AreEqual("search:this-pc", scope.SecurityContext);
        Assert.AreEqual(Str.Get("WindowsSearch.Breadcrumb.ThisPc"), scope.Label);
        Assert.AreEqual(@"C:\;D:\", scope.DrivesParameter, "the drives go back out as the parameter they came in as");
    }

    [TestMethod]
    [CoversNode("search-scope-root")]
    public void AScopeWithNeitherFolderNorDrives_HasNowhereToSearch()
    {
        var scope = new SearchScope(string.Empty, SearchScope.DrivesFrom(null));

        Assert.IsFalse(scope.CanSearch);
        Assert.IsFalse(scope.CanScan);
        Assert.AreEqual(Str.Get("WindowsSearch.Breadcrumb.Search"), scope.Label);
    }

    [TestMethod]
    [CoversNode("search-scope-root")]
    public void AFolderThatIsNotThere_CannotBeScanned()
    {
        var scope = new SearchScope(System.IO.Path.Combine(TestTemp.Root, $"gone_{Guid.NewGuid():N}"), []);

        Assert.IsTrue(scope.CanSearch, "the index may still know it");
        Assert.IsFalse(scope.CanScan, "there is nothing to walk");
    }

    // ── The query ─────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("search-refine")]
    public void ARefinement_IsAddedAfterWhatWasAsked_TermByTerm()
    {
        var asked   = SearchSyntax.ParseRequest("report");
        var narrows = SearchSyntax.ParseRequest("/q[1-4]/");

        var combined = QueryRefinement.Combine(asked, narrows);

        CollectionAssert.AreEqual(asked.Terms.Concat(narrows.Terms).ToArray(), combined.Terms.ToArray());
        Assert.AreSame(narrows, QueryRefinement.Combine(null, narrows), "with nothing asked yet, the refinement is the query");
    }

    [TestMethod]
    [CoversNode("search-refine")]
    public void OnlyAQueryTheIndexAnswersExactly_GoesUnjudged()
    {
        Assert.IsNull(QueryRefinement.PostFilterFor(SearchSyntax.ParseRequest("report")), "one plain term: the index's answer is the answer");

        var pattern = SearchSyntax.ParseRequest("/ma(ths|gic)/");
        Assert.AreSame(pattern, QueryRefinement.PostFilterFor(pattern), "a pattern widens the index query, so its rows are judged");

        var twoTerms = QueryRefinement.Combine(SearchSyntax.ParseRequest("report"), SearchSyntax.ParseRequest("budget"));
        Assert.IsTrue(QueryRefinement.NeedsPostFilter(twoTerms), "several terms are judged against all of them");
    }

    // ── The results ───────────────────────────────────────────────────────────

    private static SearchResultEntry Row(SearchHitState state) => new()
    {
        FileName = "f.txt", FilePath = @"C:\work\f.txt", Directory = string.Empty, State = state,
    };

    [TestMethod]
    [CoversNode("search-verify")]
    public void ATally_CountsTheRowsAsTheyStand()
    {
        var rows = new[]
        {
            Row(SearchHitState.Verified), Row(SearchHitState.Verified), Row(SearchHitState.Candidate),
            Row(SearchHitState.Unreadable), Row(SearchHitState.Uncertain), Row(SearchHitState.Rejected),
        };

        Assert.AreEqual(new ResultTally(Verified: 2, Pending: 1, Unreadable: 1, Uncertain: 1), ResultTally.Of(rows));

        rows[2].State = SearchHitState.Verified;
        Assert.AreEqual(3, ResultTally.Of(rows).Verified, "counted again from the rows, so a row settled twice counts once");
    }

    [TestMethod]
    [CoversNode("search-verify")]
    public void RowsSortByHowSureWeAreOfThem()
    {
        var order = new[] { SearchHitState.Rejected, SearchHitState.Unreadable, SearchHitState.Candidate, SearchHitState.Uncertain, SearchHitState.Verified }
            .Select(Row).OrderBy(r => r.ConfidenceRank).Select(r => r.State).ToArray();

        CollectionAssert.AreEqual(
            new[] { SearchHitState.Verified, SearchHitState.Uncertain, SearchHitState.Candidate, SearchHitState.Unreadable, SearchHitState.Rejected },
            order);
    }

    // ── Index coverage, for the assistant ─────────────────────────────────────

    [TestMethod]
    [CoversNode("win-search-coverage")]
    public void ACoverageReport_GivesItsVerdict_AndTheRulesBehindIt()
    {
        var none = IndexCoverageReport.For(@"C:\work", IndexCoverageKind.None, []);
        Assert.AreEqual(@"'C:\work' is not indexed by Windows.", none.Summary);
        StringAssert.Contains(none.Detail, "indexer's defaults", "with no rule naming it, the defaults decide");

        var partial = IndexCoverageReport.For(@"C:\work", IndexCoverageKind.Partial,
            [new IndexScopeRule(@"file:///C:/work/", true, false), new IndexScopeRule(@"file:///C:/work/bin/", false, false)]);
        StringAssert.StartsWith(partial.Detail, partial.Summary);
        StringAssert.Contains(partial.Detail, "include file:///C:/work/");
        StringAssert.Contains(partial.Detail, "exclude file:///C:/work/bin/");
    }

    // ── The page acting on them ───────────────────────────────────────────────

    [TestMethod]
    [CoversNode("search-open-location")]
    public void OpeningAFolderResult_OpensItInAFilesTab_AndAFileResultOpensNoTab()
    {
        var shell  = Substitute.For<IShellServices>();
        var opened = new List<Dictionary<string, string>>();
        shell.When(s => s.OpenTab("FileSystem", Arg.Any<Dictionary<string, string>>()))
             .Do(ci => opened.Add(ci.Arg<Dictionary<string, string>>()));
        var vm = new SearchViewModel("report", @"C:\work", [], shell);

        vm.OpenResultCommand.Execute(new SearchResultEntry
        {
            FileName = "reports", FilePath = @"C:\work\reports", Directory = string.Empty, Kind = "File folder",
        });
        vm.OpenResultCommand.Execute(new SearchResultEntry
        {
            FileName = "gone.txt", FilePath = System.IO.Path.Combine(TestTemp.Root, $"nexasearch_missing_{Guid.NewGuid():N}.txt"),
            Directory = TestTemp.Root,
        });

        Assert.AreEqual(@"C:\work\reports", opened.Single()["path"], "the folder itself, not the one holding it");
        Assert.AreEqual("reports", opened.Single()["label"]);
    }

    [TestMethod]
    [CoversNode("search-verify")]
    public void TheBanner_AsksTheQuestionItsPhaseRaises()
    {
        var vm = new SearchViewModel("report", @"C:\work", [], Substitute.For<IShellServices>());
        Assert.IsFalse(vm.IsBannerShown);

        vm.VerificationPhase = VerifyPhase.Prompt;
        Assert.IsTrue(vm.IsBannerShown && vm.IsAskingToVerify && !vm.IsOfferingScan);

        vm.VerificationPhase = VerifyPhase.Done;
        Assert.IsFalse(vm.CanScanAgain, "a finished pass offers nothing more");
        vm.CanRescan = true;
        Assert.IsTrue(vm.CanScanAgain, "a stopped scan offers itself again");
    }

    [TestMethod]
    [CoversNode("win-search-ui")]
    public void AnOpenedTab_IsTitledAndTrailedByItsModel()
    {
        var page = new SearchTabRegistration(Substitute.For<IShellServices>())
            .CreatePageDefinition(new() { ["query"] = "*.cs", ["root"] = string.Empty, ["drives"] = @"C:\;D:\" });

        Assert.AreEqual("*.cs", page.Title);
        Assert.AreEqual(Str.Get("WindowsSearch.Breadcrumb.ThisPc"), page.Breadcrumbs[0].Label);
        Assert.AreEqual(Str.Format("WindowsSearch.Breadcrumb.QueryFormat", "*.cs"), page.Breadcrumbs[1].Label);
        Assert.AreEqual(@"C:\;D:\", page.PageParams!["drives"], "a reopened tab is rebuilt with its drives");
    }
}
