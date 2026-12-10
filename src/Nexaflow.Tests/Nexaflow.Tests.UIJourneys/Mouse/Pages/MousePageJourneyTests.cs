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
    /// Each of the ribbon's pages opened in turn — those on the ribbon by their buttons, those it has no room for from its More… — and
    /// the page that comes forward noted. A tab the click opened is closed by its ✕; one already open is left as it was.
    /// </summary>
    private void OpenFromTheRibbon(HashSet<string> opened)
    {
        foreach (var id in ButtonIds(RibbonPagePrefix))
            OpenThePage(opened, id, () => WaitForId(id, 3));

        if (WaitForId(OverflowId, 1) is null) return;
        ClickId(OverflowId);
        var overflowed = ButtonIds(OverflowPagePrefix);
        Check($"More… lists the pages the ribbon has no room for ({overflowed.Count})", () => overflowed.Count > 0);
        ClickId(OverflowId);   // put away again, so each page is reached as a user would, More… first

        foreach (var id in overflowed)
            OpenThePage(opened, id, () =>
            {
                if (WaitForId(id, 1) is null) ClickId(OverflowId);
                return WaitForId(id, 3);
            });
    }

    private const string RibbonPagePrefix = "Ribbon_", OverflowPagePrefix = "RibbonOverflow_", OverflowId = "Chrome_RibbonOverflow";

    /// <summary>The ids of the buttons on screen whose id starts with <paramref name="prefix"/>, in the order they stand.</summary>
    private List<string> ButtonIds(string prefix)
        => [.. MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
                         .Select(button => button.Properties.AutomationId.ValueOrDefault ?? "")
                         .Where(id => id.StartsWith(prefix, StringComparison.Ordinal))
                         .Distinct()];

    /// <summary>
    /// The page behind the button <paramref name="find"/> brings on screen opened by a click, and the page that comes forward noted. A
    /// tab the click opened — the strip holds one more — is closed by its ✕; one already open is left as it was. Tabs are counted, not
    /// told apart by id: every folder's tab is the file pane's.
    /// </summary>
    private void OpenThePage(HashSet<string> opened, string buttonId, Func<AutomationElement?> find)
    {
        var button = find();
        Check($"the ribbon's {buttonId} is on screen to click", () => button is not null);
        if (button is null) return;

        var count = Tabs().Count;
        var front = FrontTabId();
        button.Click();
        Wait.UntilInputIsProcessed();
        var came = Retry.WhileNull(() => FrontTabId() is { } id && (id != front || Tabs().Count != count) ? id : null,
                                   TimeSpan.FromSeconds(5)).Result;
        if (App.HasExited)
        {
            Check($"the app is still up after the ribbon's {buttonId}", () => false);
            return;
        }
        if (came is null) return;   // the page was already in front

        if (came.StartsWith(TabPrefix, StringComparison.Ordinal)) opened.Add(came[TabPrefix.Length..]);
        var added = Tabs().Count - count;
        Check($"the ribbon's {buttonId} opens one tab at most ({added})", () => added <= 1);
        if (added > 0) CloseByItsCross(came, count);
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

    /// <summary>
    /// The tab in front, carrying <paramref name="tabId"/>, closed by its ✕ — once it stands still, as a tab brought forward is drawn
    /// afresh at the front of the strip — the pointer brought over it first, as the ✕ shows only then; the strip is left holding
    /// <paramref name="count"/> tabs.
    /// </summary>
    private void CloseByItsCross(string tabId, int count)
    {
        var crossId = "CloseTab_" + tabId[TabPrefix.Length..];
        var still = Retry.WhileFalse(() =>
        {
            var first = WaitForId(tabId, 1)?.BoundingRectangle;
            Thread.Sleep(150);
            return first is { } at && WaitForId(tabId, 1)?.BoundingRectangle == at;
        }, TimeSpan.FromSeconds(5)).Result;
        Check($"the {tabId} tab stands still to be closed", () => still);

        if (WaitForId(tabId, 1) is { } tab) Mouse.MoveTo(CentreOf(tab));
        var cross = WaitForId(crossId, 3);
        Check($"the {tabId} tab carries its ✕", () => cross is not null);
        if (cross is null) return;

        cross.Click();
        Wait.UntilInputIsProcessed();
        var closed = Retry.WhileFalse(() => Tabs().Count == count, TimeSpan.FromSeconds(5)).Result;
        var left = string.Join(", ", Tabs().Select(item => item.Properties.AutomationId.ValueOrDefault));
        Check($"its ✕ closes the {tabId} tab (the strip holds {left})", () => closed);
    }

    private List<AutomationElement> Tabs()
        => [.. MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TabStrip"))
                         .SelectMany(strip => strip.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem)))];

    /// <summary>The id of the tab in front, or null when none is.</summary>
    private string? FrontTabId()
        => Tabs().FirstOrDefault(tab => tab.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true)
                 ?.Properties.AutomationId.ValueOrDefault;
}
