using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.MouseJourneys;

/// <summary>
/// A user who works with the mouse and their eyes goes round the shell: opens a page from the ribbon, brings a tab forward and
/// closes it by its ✕, splits the window from the strip's menu and closes the pane again, opens the ribbon editor and puts it away,
/// opens Options and every section it lists, opens the workspace's configuration from the workspace menu, opens the messages, and
/// clicks a crumb and the window's frame. Every press is the mouse's, on what the user sees; nothing crashes.
/// </summary>
[TestClass]
[CoversNode("core-ux")]
public class MouseShellJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [JourneyCovers("shell:chrome-tabstrip")]
    [JourneyCovers("shell:ribbon")]
    [JourneyCovers("shell:options")]
    [JourneyCovers("shell:themes")]
    [JourneyCovers("shell:languages")]
    [JourneyCovers("shell:workspaces")]
    [JourneyCovers("shell:messages")]
    [JourneyCovers("shell:chrome-breadcrumb")]
    [JourneyCovers("shell:chrome-frame")]
    public void A_mouse_user_goes_round_the_shell()
    {
        RunStep("a ribbon item opens its page, a click brings a tab forward, and its ✕ closes it", TabsByMouse);
        RunStep("the strip's menu splits the window, and the new pane's menu closes it", PanesByMouse);
        RunStep("the ribbon editor opens, and Cancel puts it away", RibbonEditorByMouse);
        RunStep("Options opens every section it lists, and Cancel puts it away", OptionsByMouse);
        RunStep("the workspace menu opens the workspace's configuration, and it is put away", WorkspaceByMouse);
        RunStep("the messages open, and a second click closes them", MessagesByMouse);
        RunStep("a crumb is clicked, and the window is maximised and restored", FrameByMouse);
        AssertJourney();
    }

    private void TabsByMouse()
    {
        // Pages already open only come forward, so the ribbon is clicked along until two have opened tabs of their own.
        var before = TabCount();
        foreach (var button in RibbonPageButtons().ToList())
        {
            if (TabCount() >= before + 2) break;
            button.Click();
            Retry.WhileFalse(() => TabCount() > before, TimeSpan.FromSeconds(3));
        }
        Check("pages from the ribbon open in tabs of their own", () => TabCount() >= before + 2);

        // A tab brought forward moves to the front of the strip, drawn afresh, so it is found again by its id.
        var behind = Tabs()[^1].Properties.AutomationId.ValueOrDefault;
        Tabs()[^1].Click();
        Check($"a click on a tab brings it forward ({behind})", () => Retry.WhileFalse(
            () => Tabs().FirstOrDefault(tab => tab.Properties.AutomationId.ValueOrDefault == behind) is { } tab && IsSelected(tab),
            TimeSpan.FromSeconds(3)).Result);

        var count = TabCount();
        var close = Tabs()[0].FindFirstDescendant(cf => cf.ByControlType(ControlType.Button));
        Assert.IsNotNull(close, "a tab carries its ✕");
        Mouse.MoveTo(CentreOf(Tabs()[0]));   // the ✕ shows while the pointer is over its tab
        close!.Click();
        Check("its ✕ closes the tab", () => Retry.WhileFalse(() => TabCount() == count - 1, TimeSpan.FromSeconds(3)).Result);
        Check("the app is still up", () => !App.HasExited);
    }

    private void PanesByMouse()
    {
        Check("the window starts as one pane", () => TabStrips().Count == 1);
        RightClickAt(EmptyStripPoint(TabStrips()[0]));
        var split = MenuItemNamed("Split");
        Check("the strip's menu offers Split", () => split is not null);
        split?.Click();
        Check("Split makes a second pane", () => Retry.WhileFalse(() => TabStrips().Count == 2, TimeSpan.FromSeconds(3)).Result);
        if (TabStrips().Count != 2) return;

        RightClickAt(EmptyStripPoint(TabStrips().OrderBy(s => s.BoundingRectangle.X).Last()));
        var closePane = MenuItemNamed("Close pane");
        Check("the new pane's menu offers Close pane", () => closePane is not null);
        closePane?.Click();
        Check("Close pane leaves one pane", () => Retry.WhileFalse(() => TabStrips().Count == 1, TimeSpan.FromSeconds(3)).Result);
        Check("and no menu is left open", () => NoMenuOpen());
    }

    private void RibbonEditorByMouse()
    {
        ClickId("Chrome_RibbonEdit");
        Check("the ribbon editor opens", () => WaitForId("Chrome_RibbonEditor", 5) is not null);
        ClickId("RibbonEditor_Cancel");
        Check("Cancel puts it away", () => WaitForGone("Chrome_RibbonEditor", 5));
    }

    private void OptionsByMouse()
    {
        ClickId("Chrome_OptionsButton");
        var list = WaitForId("Options_SectionList", 10);
        Assert.IsNotNull(list, "Options opens its list of sections");

        var opened = new HashSet<string>(StringComparer.Ordinal);
        for (var page = 0; page < 30; page++)
        {
            var fresh = SectionRows(list!).Where(row => opened.Add(SectionName(row))).ToList();
            foreach (var row in fresh)
            {
                row.Click();
                Wait.UntilInputIsProcessed();
                Check($"the '{SectionName(row)}' section opens", () => !App.HasExited);
            }
            if (fresh.Count == 0) break;
            Mouse.MoveTo(CentreOf(list!));
            Mouse.Scroll(-5);   // a mouse user scrolls the list to reach the sections below
            Wait.UntilInputIsProcessed();
        }
        Check($"every section was reached ({opened.Count})", () => opened.Count > 5);

        ClickId("Options_Cancel");
        Check("Cancel puts Options away", () => WaitForGone("Chrome_OptionsPanel", 5));
    }

    private void WorkspaceByMouse()
    {
        var selector = WaitForId("Workspace_Selector", 5);
        Assert.IsNotNull(selector, "the workspace selector");
        RightClickAt(CentreOf(selector!));
        var configure = MenuItemNamed("Configure workspace…");
        Check("the workspace menu offers its configuration", () => configure is not null);
        configure?.Click();
        Check("the workspace's configuration opens", () => WaitForId("WorkspacePanel_SectionList", 10) is not null);
        ClickId("WorkspacePanel_Close");
        Check("and Close puts it away", () => WaitForGone("WorkspacePanel_SectionList", 5));
    }

    private void MessagesByMouse()
    {
        // The panel's id sits on a border, which UI Automation lists only in its raw view, so what a user sees of it is looked for:
        // its heading.
        ClickId("NotificationsButton");
        Check("the messages open", () => Retry.WhileFalse(() => MessagesHeading() is not null, TimeSpan.FromSeconds(5)).Result);
        ClickId("NotificationsButton");
        Check("a second click closes them", () => Retry.WhileFalse(() => MessagesHeading() is null, TimeSpan.FromSeconds(5)).Result);
    }

    private AutomationElement? MessagesHeading()
        => MainWindow.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text).And(cf.ByName("Notifications")));

    private void FrameByMouse()
    {
        var crumb = WaitForId("Chrome_BreadcrumbBar", 5)?.FindFirstDescendant(cf => cf.ByControlType(ControlType.Button));
        Check("the breadcrumb shows where the page is", () => crumb is not null);
        crumb?.Click();
        Check("a click on a crumb leaves the app up", () => !App.HasExited);

        ClickId("Chrome_MaximizeRestore");
        Wait.UntilInputIsProcessed();
        ClickId("Chrome_MaximizeRestore");
        Check("maximise and restore leave the app up", () => !App.HasExited && WaitForId("TabStrip", 5) is not null);
    }

    // ── What the mouse aims at ───────────────────────────────────────────────────────────────────────────────────────

    private void ClickId(string automationId)
    {
        var element = WaitForId(automationId, 5);
        Assert.IsNotNull(element, $"'{automationId}' is on screen to click");
        element!.Click();
        Wait.UntilInputIsProcessed();
    }

    private List<AutomationElement> TabStrips()
        => [.. MainWindow.FindAllDescendants(cf => cf.ByAutomationId("TabStrip"))];

    private List<AutomationElement> Tabs()
        => [.. TabStrips().SelectMany(strip => strip.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem)))];

    private int TabCount() => Tabs().Count;

    private static bool IsSelected(AutomationElement tab)
        => tab.Patterns.SelectionItem.PatternOrDefault?.IsSelected.ValueOrDefault == true;

    /// <summary>The strip's own empty room, past its last tab: a right-click there opens the strip's menu, not a tab's.</summary>
    private static System.Drawing.Point EmptyStripPoint(AutomationElement strip)
    {
        var area = strip.BoundingRectangle;
        var lastTab = strip.FindAllDescendants(cf => cf.ByControlType(ControlType.TabItem))
                           .Select(tab => tab.BoundingRectangle.Right).DefaultIfEmpty(area.Left).Max();
        Assert.IsTrue(area.Right - lastTab > 40, "the strip has empty room past its last tab");
        return new System.Drawing.Point((lastTab + area.Right) / 2, area.Y + area.Height / 2);
    }

    private static IEnumerable<AutomationElement> SectionRows(AutomationElement list)
        => list.FindAllChildren().Where(row => !row.IsOffscreen && row.BoundingRectangle.Height > 0);

    private static string SectionName(AutomationElement row)
        => row.FindFirstDescendant(cf => cf.ByControlType(ControlType.Text))?.Name ?? row.Name;
}
