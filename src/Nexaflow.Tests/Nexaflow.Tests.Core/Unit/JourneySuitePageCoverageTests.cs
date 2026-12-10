using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Core.Unit;

/// <summary>
/// The pages a user opens without a file — the feature manager's ribbon catalog, what the ribbon editor and the slash palette offer
/// — against what the mouse and keyboard journeys open (<see cref="JourneySuiteLedger"/>). The rest of each suite's ledger is held in
/// the architecture suite's <c>JourneySuiteCoverageTests</c>; the pages are here because only the feature manager can say which
/// they are.
/// </summary>
[TestClass]
[NoCoverage("journey suite ledger")]
public class JourneySuitePageCoverageTests
{
    [TestMethod]
    public void Every_page_opened_without_a_file_is_opened_by_the_mouse_journeys_or_still_to_cover() => AssertLedger(JourneySuite.Mouse);

    [TestMethod]
    public void Every_page_opened_without_a_file_is_opened_by_the_keyboard_journeys_or_still_to_cover() => AssertLedger(JourneySuite.Keyboard);

    private static void AssertLedger(JourneySuite suite)
    {
        var pages = TestRuntimes.Features.GetRibbonCatalogPages(TestRuntimes.Unstarted())
                                         .Select(page => "page:" + page.PageKind)
                                         .ToHashSet(StringComparer.Ordinal);
        Assert.IsTrue(pages.Count > 10, $"only {pages.Count} page(s) in the ribbon catalog; the catalog was not read");

        var problems = JourneySuiteLedger.Problems(suite, "page", pages);
        Assert.AreEqual(0, problems.Count, $"The {suite} suite's pages:\n  " + string.Join("\n  ", problems));
    }
}
