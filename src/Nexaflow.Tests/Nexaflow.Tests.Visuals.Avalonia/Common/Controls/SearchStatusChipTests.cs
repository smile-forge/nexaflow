using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Localization;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Controls;
using static Nexaflow.Tests.Visuals.Avalonia.Common.Controls.Carriers;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Controls;

/// <summary>
/// The one search chip every <c>ISearchable</c> page shows. It binds by CONVENTION rather than through an
/// interface, so nothing at compile time proves it still reaches a page's search state — these tests are
/// that proof. They also pin the composed AutomationIds, which UI automation addresses.
/// </summary>
[TestClass]
[DoNotParallelize]
[NoCoverage("Nexaflow.Visuals.Avalonia.Common has no node in the product tree")]
public class SearchStatusChipTests
{
    /// <summary>Stands in for a page ViewModel: exactly the member names the chip binds by convention.
    /// If a rename ever breaks that shape, these tests fail where a silent empty chip would not.</summary>
    private sealed class FakePage : ObservableObject
    {
        private bool _isSearchActive;
        private int _searchMatchCount;
        private string _currentSearchTerm = string.Empty;

        public FakePage()
        {
            FindNextMatchCommand     = new RelayCommand(() => Nexts++);
            FindPreviousMatchCommand = new RelayCommand(() => Previouses++);
            ClearSearchCommand       = new RelayCommand(() => Clears++);
        }

        public bool IsSearchActive { get => _isSearchActive; set => SetProperty(ref _isSearchActive, value); }

        public int SearchMatchCount
        {
            get => _searchMatchCount;
            set { if (SetProperty(ref _searchMatchCount, value)) OnPropertyChanged(nameof(HasSearchMatches)); }
        }

        public string CurrentSearchTerm { get => _currentSearchTerm; set => SetProperty(ref _currentSearchTerm, value); }

        public bool HasSearchMatches => SearchMatchCount > 0;

        public int Nexts, Previouses, Clears;

        public IRelayCommand FindNextMatchCommand { get; }
        public IRelayCommand FindPreviousMatchCommand { get; }
        public IRelayCommand ClearSearchCommand { get; }
    }

    private static void WithChip(Action<SearchStatusChip, FakePage, Action> test) => AvaloniaSession.Run(() =>
    {
        var page = new FakePage();
        var chip = new SearchStatusChip { PagePrefix = "Log", DataContext = page };
        // A hidden chip is never laid out, so its parts only exist once a search shows it and the window lays it out.
        Themed.Showing(new Border { Child = chip }, window => test(chip, page, () => Themed.Settle(window)), width: 1000, height: 100);
    });

    [TestMethod]
    public void AutomationIds_ComposeFromThePagePrefix() => WithChip((chip, page, settle) =>
    {
        Assert.AreEqual("Log_SearchStatus", chip.AutomationIdStatus);
        Assert.AreEqual("Log_SearchMatchCount", chip.AutomationIdMatchCount);
        Assert.AreEqual("Log_SearchPrevious", chip.AutomationIdPrevious);
        Assert.AreEqual("Log_SearchNext", chip.AutomationIdNext);
        Assert.AreEqual("Log_SearchClear", chip.AutomationIdClear);

        page.IsSearchActive = true;
        page.SearchMatchCount = 1;
        settle();

        // …and they actually reach the elements, not just the properties — elements UI Automation can see.
        foreach (var id in new[] { "Log_SearchStatus", "Log_SearchMatchCount", "Log_SearchPrevious", "Log_SearchNext", "Log_SearchClear" })
        {
            var carrier = Carrying(chip, id);
            Assert.IsNotNull(ControlAutomationPeer.CreatePeerForElement(carrier),
                             $"{id} is on a {carrier.GetType().Name}, which UI Automation does not see");
        }
    });

    [TestMethod]
    public void ChangingThePrefix_RecomposesEveryId() => WithChip((chip, page, settle) =>
    {
        page.IsSearchActive = true;
        chip.PagePrefix = "Tabular";
        settle();
        Assert.AreEqual("Tabular_SearchStatus", chip.AutomationIdStatus);
        Assert.AreEqual("Tabular_SearchClear", chip.AutomationIdClear);
        Assert.IsNotNull(ById(chip, "Tabular_SearchClear"), "the element follows the new id");
    });

    [TestMethod]
    public void TheChipIsHidden_UntilASearchIsActive() => WithChip((chip, page, settle) =>
    {
        Assert.IsFalse(chip.IsVisible, "nothing searched yet");

        page.IsSearchActive = true;
        settle();
        Assert.IsTrue(chip.IsVisible);
    });

    [TestMethod]
    public void WithNoPageBehindIt_TheChipIsNotShown() => AvaloniaSession.Run(() =>
    {
        var chip = new SearchStatusChip { PagePrefix = "Log" };
        Themed.Showing(chip, _ => Assert.IsFalse(chip.IsVisible));
    });

    [TestMethod]
    public void ZeroMatches_StillShowsTheChip_ButOffersNoStepping() => WithChip((chip, page, settle) =>
    {
        // "no matches for X" is a result worth showing — the page sets IsSearchActive even at zero — but
        // there is nothing to step through, so only dismiss stays available.
        page.IsSearchActive = true;
        page.SearchMatchCount = 0;
        page.CurrentSearchTerm = "alpha42";
        settle();

        Assert.IsTrue(Carrying(chip, "Log_SearchStatus").IsVisible);
        Assert.IsFalse(Carrying(chip, "Log_SearchPrevious").IsVisible);
        Assert.IsFalse(Carrying(chip, "Log_SearchNext").IsVisible);
        Assert.IsTrue(Carrying(chip, "Log_SearchClear").IsVisible);
    });

    [TestMethod]
    public void WithMatches_TheCountAndTermAreShown_AndSteppingAppears() => WithChip((chip, page, settle) =>
    {
        page.IsSearchActive = true;
        page.SearchMatchCount = 7;
        page.CurrentSearchTerm = "alpha42";
        settle();

        Assert.AreEqual(Str.Format("Common.SearchChip.Matches", 7), ((TextBlock)Carrying(chip, "Log_SearchMatchCount")).Text);
        Assert.IsTrue(Carrying(chip, "Log_SearchPrevious").IsVisible);
        Assert.IsTrue(Carrying(chip, "Log_SearchNext").IsVisible);

        // The term is rendered beside the count so "7 match(es) for alpha42" reads as one sentence.
        var term = chip.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == Str.Format("Common.SearchChip.For", "alpha42"));
        Assert.IsNotNull(term, "the searched term is not shown");
    });

    [TestMethod]
    public void SuffixText_MarksATruncatedCount() => WithChip((chip, page, settle) =>
    {
        // A page that stopped scanning at a cap sets this, so a floor never reads as an exact total.
        page.IsSearchActive = true;
        page.SearchMatchCount = 5000;
        chip.SuffixText = "+";
        settle();

        Assert.IsNotNull(chip.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == "+"));
    });

    [TestMethod]
    public void TheButtons_DriveThePagesOwnCommands() => WithChip((chip, page, settle) =>
    {
        page.IsSearchActive = true;
        page.SearchMatchCount = 3;
        settle();

        ((Button)Carrying(chip, "Log_SearchNext")).Command!.Execute(null);
        ((Button)Carrying(chip, "Log_SearchPrevious")).Command!.Execute(null);
        ((Button)Carrying(chip, "Log_SearchClear")).Command!.Execute(null);

        Assert.AreEqual(1, page.Nexts);
        Assert.AreEqual(1, page.Previouses);
        Assert.AreEqual(1, page.Clears);
    });
}
