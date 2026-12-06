using System;
using System.Linq;
using System.Threading.Tasks;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.SystemInfo.Models;
using Nexaflow.Features.SystemInfo.ViewModels;
using Nexaflow.Search;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Search;

/// <summary>
/// The Environment Variables page answering <c>?</c> over a seeded list.
/// <para>
/// What is worth pinning beyond the shared contract: a variable matches on its name <em>or its value</em>
/// — "which one still has the old SDK path in it" is the question this page exists to answer — and the
/// typed box matches the same two fields, so the same string means the same thing wherever it is typed.
/// </para>
/// </summary>
[TestClass]
[CoversNode("sysinfo-envvars-search")]
public class EnvVarsSearchableTests : SearchableContentConformanceTests
{
    protected override string LiteralTermInContent => "alpha42";
    protected override string RegexOnlyPattern     => @"alpha\d+";

    private const string ByName  = "alpha42_home";   // matches on the variable name
    private const string ByValue = "PATH";           // carries the term in its VALUE only
    private const string Quiet   = "TEMP";

    private static IShellServices RunningShell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>())
             .Returns(ci => { ci.Arg<Action>()(); return Task.CompletedTask; });
        shell.RunOnUiAsync(Arg.Any<Func<Task<SearchOutcome>>>())
             .Returns(ci => ci.Arg<Func<Task<SearchOutcome>>>()());
        shell.RunOnUiAsync(Arg.Any<Func<Task<bool>>>())
             .Returns(ci => ci.Arg<Func<Task<bool>>>()());
        return shell;
    }

    private static EnvironmentVariablesViewModel Build()
    {
        // The substitute never runs the queued gather, so this machine's real environment never reaches
        // the page and the three rows below are the whole list.
        var vm = new EnvironmentVariablesViewModel(RunningShell());
        vm.Load(new EnvVarsBundle(
        [
            new EnvVarRow(ByName,  @"C:\tools",              EnvScope.User),
            new EnvVarRow(ByValue, @"C:\alpha42\bin;C:\bin", EnvScope.User),
            new EnvVarRow(Quiet,   @"C:\temp",               EnvScope.User),
        ], []));
        return vm;
    }

    protected override Task<ISearchable> CreateAsync() => Task.FromResult<ISearchable>(Build());

    protected override string Snapshot(ISearchable page)
    {
        var vm = (EnvironmentVariablesViewModel)page;
        return $"{vm.IsSearchActive}|{vm.SearchMatchCount}|{vm.CurrentSearchTerm}|{vm.FilterText}|" +
               string.Join(",", Visible(vm));
    }

    private static string[] Visible(EnvironmentVariablesViewModel vm) =>
        vm.VisibleVariables.Select(v => v.Name).ToArray();

    private static SearchRequest Query(string text) => SearchSyntax.ParseRequest(text);

    // ── Env-vars-specific behaviour beyond the shared contract ────────────────

    [TestMethod]
    public void AVariableMatchesOnItsName_OrOnItsValue() => WithPage(async page =>
    {
        var outcome = await page.SearchAsync(Query("alpha42"), display: false, default);

        CollectionAssert.AreEquivalent(new[] { ByName, ByValue }, outcome.Hits.Select(h => h.Id).ToArray(),
            "'which one still has the old path in it' is the question this page exists to answer, and " +
            "the names alone cannot");
    });

    [TestMethod]
    public void TheTypedBoxMatchesTheSameTwoFields_SoOneStringMeansOneThing() => WithPage(page =>
    {
        var vm = (EnvironmentVariablesViewModel)page;

        vm.FilterText = "alpha42";

        CollectionAssert.AreEquivalent(new[] { ByName, ByValue }, Visible(vm),
            "a box filtering by a narrower rule than \"?\" would give the same string two different answers");
        return Task.CompletedTask;
    });

    [TestMethod]
    public void TheHitPreviewCarriesTheValue_SoAValueMatchExplainsItself() => WithPage(async page =>
    {
        var outcome = await page.SearchAsync(Query("alpha42"), display: false, default);

        var byValue = outcome.Hits.Single(h => h.Id == ByValue);
        StringAssert.Contains(byValue.Preview ?? "", @"C:\alpha42\bin",
            "a row whose value matched looks like any other in a list of names");
    });

    [TestMethod]
    public void DisplayingSearch_DrivesTheBoxThePageAlreadyHad() => WithPage(async page =>
    {
        var vm = (EnvironmentVariablesViewModel)page;

        await vm.SearchAsync(Query("alpha42"), display: true, default);

        CollectionAssert.AreEquivalent(new[] { ByName, ByValue }, Visible(vm));
        Assert.AreEqual("alpha42", vm.FilterText,
            "the query is shown in the box it filtered by, so an AI-run search is visible and dismissible");
        Assert.AreEqual(2, vm.SearchMatchCount);
    });

    [TestMethod]
    public void TypingInTheBox_DropsThePatternBehindIt() => WithPage(async page =>
    {
        var vm = (EnvironmentVariablesViewModel)page;
        await vm.SearchAsync(new SearchRequest(@"alpha\d+", IsRegex: true), display: true, default);
        Assert.IsTrue(vm.IsSearchActive);

        vm.FilterText = "temp";

        Assert.IsFalse(vm.IsSearchActive, "the chip goes with it — the box says what is being filtered by");
        CollectionAssert.AreEqual(new[] { Quiet }, Visible(vm));
    });

    [TestMethod]
    public void SwitchingScope_DropsTheSearch_RatherThanDescribingRowsThatAreGone() => WithPage(async page =>
    {
        var vm = (EnvironmentVariablesViewModel)page;
        await vm.SearchAsync(Query("alpha42"), display: true, default);
        Assert.IsTrue(vm.IsSearchActive);

        vm.SelectedScope = EnvScope.Machine;

        Assert.IsFalse(vm.IsSearchActive, "the page shows one scope at a time");
        Assert.AreEqual(string.Empty, vm.FilterText);
    });

    [TestMethod]
    public void ClearSearch_EmptiesTheBox_AndPutsEveryVariableBack() => WithPage(async page =>
    {
        var vm = (EnvironmentVariablesViewModel)page;
        await vm.SearchAsync(Query("alpha42"), display: true, default);

        vm.ClearSearchCommand.Execute(null);

        Assert.IsFalse(vm.IsSearchActive);
        Assert.AreEqual(string.Empty, vm.FilterText);
        Assert.AreEqual(3, Visible(vm).Length);
    });

    [TestMethod]
    public void ShowResults_PinsTheListToTheChosenVariables() => WithPage(async page =>
    {
        var vm = (EnvironmentVariablesViewModel)page;

        var narrowed = await vm.ShowResultsAsync([new SearchHit(Quiet, Quiet)], default);

        Assert.IsTrue(narrowed);
        CollectionAssert.AreEqual(new[] { Quiet }, Visible(vm));
        Assert.AreEqual(1, vm.SearchMatchCount);
    });
}
