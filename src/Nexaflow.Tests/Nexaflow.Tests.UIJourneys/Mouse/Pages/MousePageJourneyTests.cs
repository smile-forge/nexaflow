using System.Reflection;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.MouseJourneys;

/// <summary>
/// A user who works with the mouse opens every page the app offers without a file: the ribbon's own, then every page the ribbon
/// editor's catalogue offers, put on the ribbon with Add and opened from there. Each comes forward in a tab, a tab it opened is
/// closed by its ✕, and nothing crashes. The pages it says it covers are held to the pages it saw open.
/// </summary>
[TestClass]
[CoversNode("core-ux")]
public class MousePageJourneyTests : UiJourneyTestBase
{
    private const string TabPrefix = "TabItem_";

    [TestMethod]
    [JourneyCovers("page:Artist")]
    [JourneyCovers("page:FileSystem")]
    [JourneyCovers("page:Font")]
    [JourneyCovers("page:Html")]
    [JourneyCovers("page:Network")]
    [JourneyCovers("page:Processes")]
    [JourneyCovers("page:Scratchpad")]
    [JourneyCovers("page:Serial")]
    [JourneyCovers("page:Solver")]
    [JourneyCovers("page:SystemEnvVars")]
    [JourneyCovers("page:SystemInfo")]
    [JourneyCovers("page:SystemServices")]
    [JourneyCovers("page:UsbProbe")]
    [JourneyCovers("page:WindowsApps")]
    [JourneyCovers("page:WindowsRegistry")]
    public void A_mouse_user_opens_every_page_from_the_ribbon()
    {
        var opened = new HashSet<string>(StringComparer.Ordinal);
        RunStep("the ribbon's own pages open, and the ✕ of each tab they open closes it", () => OpenFromTheRibbon(opened));
        RunStep("the ribbon editor adds every page its catalogue offers, and Done puts them on the ribbon", AddEveryCataloguedPage);
        RunStep("the pages added open from the ribbon, and the ✕ of each tab they open closes it", () => OpenFromTheRibbon(opened));

        foreach (var kind in Claimed())
            Check($"the {kind} page was opened", () => opened.Contains(kind));
        AssertJourney();
    }

    /// <summary>The page kinds this journey says it opens.</summary>
    private static IEnumerable<string> Claimed()
        => typeof(MousePageJourneyTests).GetMethod(nameof(A_mouse_user_opens_every_page_from_the_ribbon))!
                                        .GetCustomAttributes<JourneyCoversAttribute>()
                                        .Select(covers => covers.Key)
                                        .Where(key => key.StartsWith("page:", StringComparison.Ordinal))
                                        .Select(key => key["page:".Length..]);

    /// <summary>
    /// Each of the ribbon's page buttons clicked in turn, and the page that comes forward noted. A tab the click opened is closed by
    /// its ✕; one already open is left as it was. The ribbon is found again for every button: a tab opened or closed redraws it.
    /// </summary>
    private void OpenFromTheRibbon(HashSet<string> opened)
    {
        var count = RibbonPageButtons().Count();
        for (var i = 0; i < count; i++)
        {
            if (RibbonPageButtons().ElementAtOrDefault(i) is not { } button) break;
            var label = button.Name;
            var before = TabIds();
            var front = FrontTabId();

            button.Click();
            Wait.UntilInputIsProcessed();
            var came = Retry.WhileNull(() => FrontTabId() is { } id && (id != front || !before.Contains(id)) ? id : null,
                                       TimeSpan.FromSeconds(5)).Result;
            if (App.HasExited)
            {
                Check($"the app is still up after the ribbon's '{label}'", () => false);
                return;
            }
            if (came is null) continue;   // a ribbon item that runs a command rather than opening a page

            if (came.StartsWith(TabPrefix, StringComparison.Ordinal)) opened.Add(came[TabPrefix.Length..]);
            if (!before.Contains(came)) CloseByItsCross(came);
        }
    }

    private void AddEveryCataloguedPage()
    {
        ClickId("Chrome_RibbonEdit");
        Check("the ribbon editor opens", () => WaitForId("Chrome_RibbonEditor", 5) is not null);

        // The catalogue holds what the ribbon lacks, the next page chosen for Add after every one added.
        var added = 0;
        while (added < 60 && WaitForId("RibbonEditor_PageCatalog", 2) is { } catalogue && catalogue.AsComboBox().SelectedItem is not null)
        {
            ClickId("RibbonEditor_AddPage");
            added++;
        }
        Check($"the catalogue's pages were added ({added})", () => added > 0);

        ClickId("RibbonEditor_Done");
        Check("Done puts the editor away", () => WaitForGone("Chrome_RibbonEditor", 5));
    }

    /// <summary>The tab carrying <paramref name="tabId"/> closed by its ✕, the pointer brought over it first, as the ✕ shows only then.</summary>
    private void CloseByItsCross(string tabId)
    {
        var tab = Tabs().FirstOrDefault(item => item.Properties.AutomationId.ValueOrDefault == tabId);
        var close = tab?.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button));
        Check($"the {tabId} tab carries its ✕", () => close is not null);
        if (close is null) return;

        Mouse.MoveTo(CentreOf(tab!));
        close.Click();
        Wait.UntilInputIsProcessed();
        Check($"its ✕ closes the {tabId} tab", () => Retry.WhileFalse(() => !TabIds().Contains(tabId), TimeSpan.FromSeconds(5)).Result);
    }

    private List<AutomationElement> Tabs()
        => [.. MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TabStrip"))
                         .SelectMany(strip => strip.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem)))];

    private HashSet<string> TabIds()
        => Tabs().Select(tab => tab.Properties.AutomationId.ValueOrDefault ?? "").ToHashSet(StringComparer.Ordinal);

    /// <summary>The id of the tab in front, or null when none is.</summary>
    private string? FrontTabId()
        => Tabs().FirstOrDefault(tab => tab.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true)
                 ?.Properties.AutomationId.ValueOrDefault;
}
