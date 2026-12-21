using System;
using System.Linq;
using System.Threading;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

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
/// The row menu drops in a popup window of its own, where the shared menu helpers look for its entries and press them.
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
    [JourneyCovers("node:windowsapps-filter")]
    [JourneyCovers("node:registry-apps")]
    [JourneyCovers("node:windows-store-apps")]
    public void WindowsApps_Journey()
    {
        RunStep("the app list and Refresh", ListAndRefresh);
        RunStep("the column headers sort the list", HeadersSort);
        RunStep("the filter box narrows the list and its clear gives it back", FilterBox);
        RunStep("a program the registry lists is listed as Win32, a part it hides is not, and '?' narrows the list to it", ProgramsFromTheRegistry);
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

    /// <summary>A word only the journey's own programs are named with.</summary>
    private const string Planted = "Quokkanotes";

    /// <summary>Where Windows lists the programs installed for the user.</summary>
    private const string Uninstall = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\";

    /// <summary>
    /// Two entries planted in the user's Uninstall key, as an installer writes them: a program, and a part of one marked a system
    /// component, which Windows' own list hides. Taken away again however the step ends.
    /// </summary>
    private void ProgramsFromTheRegistry()
    {
        const string program = Planted + " Journey", part = Planted + " Part";
        using (var entry = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Uninstall + "NexaflowJourneyProgram"))
        {
            entry.SetValue("DisplayName", program);
            entry.SetValue("Publisher", "Nexaflow journey");
            entry.SetValue("DisplayVersion", "1.0");
        }
        using (var entry = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Uninstall + "NexaflowJourneyPart"))
        {
            entry.SetValue("DisplayName", part);
            entry.SetValue("SystemComponent", 1, Microsoft.Win32.RegistryValueKind.DWord);
        }

        try
        {
            CheckDoes("Refresh reads the installed programs again", "WindowsApps_Refresh", () => FirstRowMenu(40) is not null);
            Check("A '?' search is taken by the AI bar", () => AskTheAiBar("?" + Planted));
            Check("The filter box says what the list is narrowed to", () =>
                WaitForFs(() => WaitForId("WindowsApps_Search", 1)?.AsTextBox().Text == Planted, 10));
            Check("The program the registry lists is listed, as Win32", () =>
                WaitForFs(() => RowNamed(program)?.FindFirstDescendant(cf => cf.ByName("Win32")) is not null, 10));
            Check("The part Windows hides is not", () => RowNamed(part) is null);
            CheckDoes("Clear gives the whole list back", "WindowsApps_SearchClear", () => WaitForFs(() => RowMenuButtons().Length > 1, 10));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Uninstall + "NexaflowJourneyProgram", throwOnMissingSubKey: false);
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(Uninstall + "NexaflowJourneyPart", throwOnMissingSubKey: false);
        }
    }

    /// <summary>The list's row holding <paramref name="name"/>.</summary>
    private AutomationElement? RowNamed(string name) =>
        WaitForId("WindowsApps_List", 1)?.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.DataItem))
            .FirstOrDefault(row => row.FindFirstDescendant(cf => cf.ByName(name)) is not null);

    private void RowMenu()
    {
        if (FirstRowMenu(40) is not { } button)
        {
            Check("A row to open the menu on", () => false);
            return;
        }

        button.Click();
        Wait.UntilInputIsProcessed();
        Check("⋯ opens the row menu, with Uninstall", () => MenuOffers("WindowsApps_Uninstall"));
        Check("The row menu offers Open Location", () => MenuOffers("WindowsApps_OpenLocation"));
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Check("Escape closes the row menu", () => WaitFor(() => NoMenuOpen() ? button : null, 4) is not null);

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
        Check("A right-click opens the row menu", () => MenuOffers("WindowsApps_Uninstall"));
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Check("Escape closes it again", () => WaitFor(() => NoMenuOpen() ? cell : null, 4) is not null);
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
        Check("The row it was opened on says the app came from the Store", () =>
            _storeRow?.FindFirstDescendant(cf => cf.ByName("Store")) is not null);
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

                if (MenuOffers(entryId, seconds: 1) && PickMenuItemById(entryId))
                {
                    _storeRow = RowOf(button);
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

    /// <summary>The row a Store-only entry was last opened on.</summary>
    private AutomationElement? _storeRow;

    /// <summary>The list row a row's ⋯ button stands in.</summary>
    private static AutomationElement? RowOf(AutomationElement button)
    {
        var at = button.Parent;
        while (at is not null && at.ControlType != FlaUI.Core.Definitions.ControlType.DataItem) at = at.Parent;
        return at;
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

    /// <summary>The open row menu offers the entry <paramref name="automationId"/> — shown, so this row is one it applies to.</summary>
    private bool MenuOffers(string automationId, int seconds = 4) =>
        WaitFor(() => OpenMenuItems().FirstOrDefault(item => item.Properties.AutomationId.ValueOrDefault == automationId), seconds) is not null;
}
