using NSubstitute;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.Search;
using Nexaflow.Search;
using Nexaflow.Features.WindowsApps.Models;
using Nexaflow.Features.WindowsApps.Services;
using Nexaflow.Features.WindowsApps.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Search;

/// <summary>
/// The installed-apps list as a searchable page. Its old query handler could only ever do a literal
/// <c>Contains</c> — becoming <see cref="ISearchable"/> is what forced real regex support, and these
/// inherited conformance tests are what keep it.
/// </summary>
[TestClass]
[CoversNode("windowsapps-filter")]
public sealed class WindowsAppsSearchableTests : SearchableContentConformanceTests
{
    protected override string LiteralTermInContent => "alpha42";
    protected override string RegexOnlyPattern     => @"alpha\d+";

    protected override Task<ISearchable> CreateAsync()
    {
        // A shell whose background queue runs inline, over a source holding the seeded apps: the scan has landed by the time
        // the page is handed back.
        var shell = Substitute.For<IShellServices>();
        shell.When(s => s.QueueBackgroundTask(Arg.Any<IBackgroundTask>(), Arg.Any<Action<bool>>(), Arg.Any<CancellationToken>()))
             .Do(ci =>
             {
                 ci.Arg<IBackgroundTask>().RunAsync(CancellationToken.None).GetAwaiter().GetResult();
                 ci.Arg<Action<bool>>()?.Invoke(true);
             });

        var apps = new[] { "alpha42 Toolkit", "Beta Reader", "alpha42 Helper", "Gamma Suite" }
            .Select(name => new InstalledApp { Name = name, Publisher = "Test", Version = "1.0" })
            .ToList();
        var vm = new WindowsAppsViewModel(shell, new InstalledAppsService([new SeededSource(apps)]));

        return Task.FromResult<ISearchable>(vm);
    }

    private sealed class SeededSource(IReadOnlyList<InstalledApp> apps) : IInstalledAppSource
    {
        public AppSource Source => AppSource.Win32;
        public Task<IReadOnlyList<InstalledApp>> EnumerateAsync(CancellationToken ct) => Task.FromResult(apps);
        public Task<AppOperationResult> UninstallAsync(InstalledApp app, CancellationToken ct) => Task.FromResult(AppOperationResult.Ok);
    }

    protected override string Snapshot(ISearchable page) => ((WindowsAppsViewModel)page).FilterText;

    // ── Apps-specific behaviour beyond the shared contract ────────────────────

    [TestMethod]
    public void RegexSearch_MatchesAcrossSeveralApps() => WithPage(async page =>
    {
        var outcome = await page.SearchAsync(new SearchRequest(@"^alpha\d+", IsRegex: true), display: false, default);

        Assert.AreEqual(2, outcome.MatchCount);
        CollectionAssert.AreEquivalent(
            new[] { "alpha42 Toolkit", "alpha42 Helper" },
            outcome.Hits.Select(h => h.Id).ToArray());
    });

    [TestMethod]
    public void DisplayingSearch_PutsTheSyntaxBackInTheFilterBox() => WithPage(async page =>
    {
        var vm = (WindowsAppsViewModel)page;

        await vm.SearchAsync(new SearchRequest(@"alpha\d+", IsRegex: true), display: true, default);

        // Round-trips through SearchSyntax so the filter box shows what the user typed, and the list shows what it found.
        Assert.AreEqual(@"/alpha\d+/", vm.FilterText);
        CollectionAssert.AreEquivalent(new[] { "alpha42 Toolkit", "alpha42 Helper" }, vm.Rows.Select(a => a.Name).ToArray());
    });

    [TestMethod]
    public void TypingInTheFilterBox_DropsAnAiInstalledPattern() => WithPage(async page =>
    {
        var vm = (WindowsAppsViewModel)page;
        await vm.SearchAsync(new SearchRequest(@"alpha\d+", IsRegex: true), display: true, default);

        vm.FilterText = "Gamma";   // the user takes over

        // The stale regex must not keep filtering underneath a literal box the user is now driving.
        var outcome = await vm.SearchAsync(new SearchRequest("Gamma"), display: false, default);
        Assert.AreEqual(1, outcome.MatchCount);
        Assert.AreEqual("Gamma", vm.FilterText);
    });
}
