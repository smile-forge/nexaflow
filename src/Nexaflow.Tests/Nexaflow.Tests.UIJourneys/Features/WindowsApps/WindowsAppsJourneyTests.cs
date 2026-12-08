using System;
using System.Linq;
using System.Threading;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.WindowsApps.UI;

/// <summary>
/// The one UI journey for the Installed Apps tab — the integration test registered at the feature's UI node. It opens from
/// --openTab (there is no file to double-click), waits for the discovery scan to fill the list, then exercises everything
/// that only reads: Refresh, the column headers, the filter box, the row menu (opened by a row's ⋯ and by a right-click),
/// and a Store app's Advanced options pane, reached both from "Advanced options" and from "Move…".
/// <para>
/// No entry of the row menu that changes the machine is ever pressed: Uninstall and Open Location are asserted present and
/// the menu is dismissed. Terminate / Repair / Reset / Move are asserted present, never invoked. Their behaviour is covered
/// headlessly at their own leaf nodes, where the confirmation gate can be declined and the package backend faked.
/// </para>
/// The row menu drops in a popup window of its own, so its entries are looked for in every window of the app, and pressed
/// with a click where they offer UI Automation no Invoke pattern.
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("windowsapps")]
public class WindowsAppsJourneyTests : UiJourneyTestBase
{
    protected override string? LaunchTabKind => "WindowsApps";

    /// <summary>The list and Refresh, its headers, the filter, the row menu, then the Advanced options pane on a Store app.</summary>
    [TestMethod]
    [CoversNode("windowsapps-ui")]
    [CoversNode("windowsapps-advanced")]
    public void WindowsApps_Journey()
    {
        RunStep("the app list and Refresh", ListAndRefresh);
        RunStep("the column headers sort the list", HeadersSort);
        RunStep("the filter box narrows the list and its clear gives it back", FilterBox);
        RunStep("a row's menu offers its actions, from ⋯ and from a right-click", RowMenu);
        RunStep("a Store app's Advanced options pane opens and closes", AdvancedOptionsPane);
        RunStep("Move… opens the same pane", MovePane);
        AssertJourney();
    }

    private void ListAndRefresh()
    {
        var view = WaitForId("WindowsAppsView", 15);
        Assert.IsNotNull(view, "WindowsAppsView did not open via --openTab WindowsApps.");

        // The scan is a background task; rows in the list are the thing that proves it landed.
        CheckPresent("App list", "WindowsApps_List", seconds: 30);
        Check("The scan filled the list", () => FirstRowMenu(40) is not null);

        // Refresh re-runs the scan — safe, read-only, and the list must survive it.
        CheckDoes("Refresh", "WindowsApps_Refresh", () => FirstRowMenu(40) is not null);
    }

    private void HeadersSort()
    {
        CheckSortsBy("Name header sorts", "WindowsApps_List", "WindowsApps_Column_Name", reorders: true);
        CheckSortsBy("Size header sorts", "WindowsApps_List", "WindowsApps_Column_Size");
    }

    private void FilterBox()
    {
        var box = CheckPresent("Filter box", "WindowsApps_Search");
        if (box is null) return;

        box.Click();
        Keyboard.Type("zz no such application zz");
        Wait.UntilInputIsProcessed();
        Check("A filter matching nothing empties the list", () => WaitFor(() => RowMenuButtons().Length == 0 ? box : null, 8) is not null);

        CheckDoes("Clear the filter", "WindowsApps_SearchClear", () => FirstRowMenu(10) is not null);
    }

    private void RowMenu()
    {
        if (FirstRowMenu(40) is not { } button)
        {
            Check("A row to open the menu on", () => false);
            return;
        }

        button.Click();
        Wait.UntilInputIsProcessed();
        Check("⋯ opens the row menu, with Uninstall", () => MenuEntry("WindowsApps_Uninstall", 4) is not null);
        Check("The row menu offers Open Location", () => MenuEntry("WindowsApps_OpenLocation", 1) is not null);
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Check("Escape closes the row menu", () => WaitFor(() => MenuEntry("WindowsApps_Uninstall", 1) is null ? button : null, 4) is not null);

        // A right-click on a row's name opens the same menu on that row — a row's, not a header's, which opens nothing.
        var list = WaitForId("WindowsApps_List", 5);
        var cell = list?.FindAllChildren(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem))
                        .Where(row => !row.IsOffscreen)
                        .Select(row => row.FindFirstDescendant(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Text)))
                        .FirstOrDefault(t => t is not null && !string.IsNullOrWhiteSpace(t.Name));
        if (cell is null)
        {
            Check("A row to right-click", () => false);
            return;
        }
        cell.RightClick();
        Wait.UntilInputIsProcessed();
        Check("A right-click opens the row menu", () => MenuEntry("WindowsApps_Uninstall", 4) is not null);
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Thread.Sleep(150);
    }

    /// <summary>
    /// The one interactive pass over the Advanced options pane. Everything touched here is read-only — opening the pane only
    /// queries the deployment manager for drives and add-ons, and rescanning the add-ons reads them again; the buttons that
    /// would change the machine (Terminate / Repair / Reset / Move) are asserted to be <i>present</i>, never invoked.
    /// </summary>
    private void AdvancedOptionsPane()
    {
        if (!OpenOnAStoreRow("WindowsApps_AdvancedOptions"))
            Assert.Inconclusive("No Microsoft Store app was visible in the list to open Advanced options on.");

        CheckPresent("Advanced pane", "WindowsApps_AdvancedPane", seconds: 15);
        CheckPresent("Background permission dropdown", "WindowsApps_BackgroundMode");
        CheckPresent("Terminate", "WindowsApps_Terminate");
        CheckPresent("Repair", "WindowsApps_Repair");
        CheckPresent("Reset", "WindowsApps_Reset");
        CheckPresent("Add-ons list", "WindowsApps_AddOns", seconds: 20);
        // Once the scan has run, the pane lists the add-ons with a Remove each, or says there are none.
        Check("The add-ons are listed, or said to be none", () =>
            WaitFor(() => WaitForId("WindowsApps_NoAddOns", 1) ?? WaitForId("WindowsApps_RemoveAddOn", 1), 20) is not null);
        CheckInvoke("Rescan the add-ons", "WindowsApps_RefreshAddOns");

        // The pane hands the width back to the list when dismissed.
        CheckDoes("Close advanced options", "WindowsApps_AdvancedClose",
                  () => WaitFor(() => WaitForId("WindowsApps_AdvancedPane", 1), 3) is null);
    }

    /// <summary>"Move…" opens the same pane; the drive picker shows only on a PC with a second drive that can hold apps.</summary>
    private void MovePane()
    {
        if (!OpenOnAStoreRow("WindowsApps_ShowMove"))
            Assert.Inconclusive("No Microsoft Store app was visible in the list to open Move on.");

        CheckPresent("Move opens the Advanced pane", "WindowsApps_AdvancedPane", seconds: 15);
        CheckDoes("Close advanced options", "WindowsApps_AdvancedClose",
                  () => WaitFor(() => WaitForId("WindowsApps_AdvancedPane", 1), 3) is null);
    }

    /// <summary>
    /// Walks the realised rows' "⋯" buttons until one's menu offers <paramref name="entryId"/> — "Advanced options" and
    /// "Move…" exist only on a Store row, and the list is a mix of Win32 and Store. Scrolls on to the next screen of rows
    /// when a screenful yields none. Returns false when the whole sweep found no Store app.
    /// </summary>
    private bool OpenOnAStoreRow(string entryId)
    {
        if (FirstRowMenu(40) is null) return false;

        var tried = new HashSet<int>();
        for (var screen = 0; screen < 6; screen++)
        {
            foreach (var button in RowMenuButtons())
            {
                if (!tried.Add(button.BoundingRectangle.Top)) continue;   // already visited this row

                try { button.Click(); } catch { continue; }
                Wait.UntilInputIsProcessed();
                Thread.Sleep(150);

                if (MenuEntry(entryId, 1) is { } entry)
                {
                    if (entry.Patterns.Invoke.PatternOrDefault is { } invoke) invoke.Invoke();
                    else entry.Click();
                    Wait.UntilInputIsProcessed();
                    return true;
                }

                Keyboard.Type(VirtualKeyShort.ESCAPE);   // a Win32 row — close and try the next
                Thread.Sleep(100);
            }

            WaitForId("WindowsApps_List", 2)?.Click();      // focus the list so paging applies to it
            Keyboard.Type(VirtualKeyShort.NEXT);            // Page Down → the next screenful of rows
            Thread.Sleep(250);
            tried.Clear();
        }
        return false;
    }

    private AutomationElement? FirstRowMenu(int seconds) => WaitFor(() => RowMenuButtons().FirstOrDefault(b => !b.IsOffscreen), seconds);

    private AutomationElement[] RowMenuButtons()
    {
        try
        {
            return WaitForId("WindowsApps_List", 1)?.FindAllDescendants(cf => cf.ByAutomationId("WindowsApps_RowMenu")) ?? [];
        }
        catch { return []; }   // the tree churns while the list virtualises — the caller retries
    }

    /// <summary>An entry of the open row menu, found by its AutomationId in any of the app's windows.</summary>
    private AutomationElement? MenuEntry(string automationId, int seconds) => WaitFor(() =>
    {
        try
        {
            return App.GetAllTopLevelWindows(Automation)
                      .Select(w => w.FindFirstDescendant(cf => cf.ByAutomationId(automationId)))
                      .FirstOrDefault(e => e is not null);
        }
        catch { return null; }
    }, seconds);
}
