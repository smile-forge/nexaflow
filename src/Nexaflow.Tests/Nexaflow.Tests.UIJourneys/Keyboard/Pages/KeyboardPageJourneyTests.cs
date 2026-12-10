using System.Reflection;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.KeyboardJourneys;

/// <summary>
/// A user of the keyboard alone opens every page the app offers without a file, the way the window means a keyboard to: F6 to the
/// ribbon, the arrows along it to a page's button, Enter to open it, Ctrl+W to close the tab it opened; the ribbon's More… opened
/// with Enter and gone through with the arrows; the ribbon editor's catalogue added with Tab and Enter. Then the tabs: Ctrl+PageDown
/// and Ctrl+PageUp go along them, and in the tab strip the arrows and Enter bring one forward. Nothing is clicked.
/// </summary>
[TestClass]
[CoversNode("core-ux")]
public class KeyboardPageJourneyTests : UiJourneyTestBase
{
    private const string TabPrefix = "TabItem_", RibbonPagePrefix = "Ribbon_", OverflowPagePrefix = "RibbonOverflow_";
    private const string OverflowId = "Chrome_RibbonOverflow";

    /// <summary>The most arrow presses one button of a bar may be from another; past this, the arrows do not reach it.</summary>
    private const int BarReach = 40;

    /// <summary>The most F6 presses one region of the window may be from another.</summary>
    private const int RegionReach = 8;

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
    [JourneyCovers("shell:ribbon")]
    [JourneyCovers("shell:chrome-tabstrip")]
    [JourneyCovers("shell:keyboard-regions")]
    [JourneyCovers("shell:keyboard-bars")]
    public void A_keyboard_user_opens_every_page_from_the_ribbon()
    {
        var opened = new HashSet<string>(StringComparer.Ordinal);
        RunStep("F6 goes to the ribbon, the arrows to each page's button, Enter opens it and Ctrl+W closes the tab it opened",
                () => OpenFromTheRibbon(opened));
        RunStep("the ribbon editor, opened with Enter, adds every page its catalogue offers, and Done puts them on the ribbon", AddEveryCataloguedPage);
        RunStep("the pages added open from the ribbon and its More…, by the arrows and Enter", () => OpenFromTheRibbon(opened));
        RunStep("Ctrl+PageDown and Ctrl+PageUp go along the tabs, and in the tab strip the arrows and Enter bring one forward", GoAlongTheTabs);

        foreach (var kind in Claimed())
            Check($"the {kind} page was opened", () => opened.Contains(kind));
        AssertJourney();
    }

    /// <summary>The page kinds this journey says it opens.</summary>
    private static IEnumerable<string> Claimed()
        => typeof(KeyboardPageJourneyTests).GetMethod(nameof(A_keyboard_user_opens_every_page_from_the_ribbon))!
                                           .GetCustomAttributes<JourneyCoversAttribute>()
                                           .Select(covers => covers.Key)
                                           .Where(key => key.StartsWith("page:", StringComparison.Ordinal))
                                           .Select(key => key["page:".Length..]);

    /// <summary>
    /// Each of the ribbon's pages opened in turn — those on the ribbon by their buttons, those it has no room for from its More… — and
    /// the page that comes forward noted; a tab the press opened is closed with Ctrl+W.
    /// </summary>
    private void OpenFromTheRibbon(HashSet<string> opened)
    {
        foreach (var id in ButtonIds(RibbonPagePrefix))
            OpenThePage(opened, id, () => ToTheRibbon() && AlongTheBarTo(id));

        if (WaitForId(OverflowId, 1) is null) return;
        Check("More… opens with Enter, and its first page takes the focus", () =>
        {
            if (!ToTheRibbon() || !AlongTheBarTo(OverflowId)) return false;
            Press(VirtualKeyShort.RETURN);
            return Retry.WhileFalse(() => FocusedId()?.StartsWith(OverflowPagePrefix, StringComparison.Ordinal) == true,
                                    TimeSpan.FromSeconds(3)).Result;
        });
        var overflowed = ButtonIds(OverflowPagePrefix);
        Check($"More… lists the pages the ribbon has no room for ({overflowed.Count})", () => overflowed.Count > 0);
        Press(VirtualKeyShort.ESCAPE);
        Check("Esc puts More… away and gives it the focus back",
              () => WaitForGone(overflowed.FirstOrDefault() ?? OverflowPagePrefix, 3) && FocusedId() == OverflowId);

        foreach (var id in overflowed)
            OpenThePage(opened, id, () =>
            {
                if (!ToTheRibbon() || !AlongTheBarTo(OverflowId)) return false;
                Press(VirtualKeyShort.RETURN);
                return Retry.WhileFalse(() => FocusedId()?.StartsWith(OverflowPagePrefix, StringComparison.Ordinal) == true,
                                        TimeSpan.FromSeconds(3)).Result
                       && AlongTheBarTo(id);
            });
    }

    /// <summary>
    /// The page behind the button <paramref name="reach"/> puts the keyboard on opened with Enter, and the page that comes forward
    /// noted. A tab it opened — the strip holds one more — is closed with Ctrl+W; one already open is left as it was.
    /// </summary>
    private void OpenThePage(HashSet<string> opened, string buttonId, Func<bool> reach)
    {
        var reached = reach();
        Check($"the keyboard reaches the ribbon's {buttonId}", () => reached);
        if (!reached) return;

        var count = Tabs().Count;
        var front = FrontTabId();
        Press(VirtualKeyShort.RETURN);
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
        if (added <= 0) return;

        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
        Wait.UntilInputIsProcessed();
        Check($"Ctrl+W closes the {came} tab", () => Retry.WhileFalse(() => Tabs().Count == count, TimeSpan.FromSeconds(5)).Result);
    }

    private void AddEveryCataloguedPage()
    {
        Check("the keyboard reaches the ribbon's Customise", () => ToTheRibbon() && AlongTheBarTo("Chrome_RibbonEdit"));
        Press(VirtualKeyShort.RETURN);
        Check("Enter opens the ribbon editor", () => WaitForId("Chrome_RibbonEditor", 5) is not null);

        // The catalogue holds what the ribbon lacks, the next page chosen for Add after every one added.
        Check("the editor takes the focus as it opens", () => Retry.WhileFalse(() => FocusIsIn("Chrome_RibbonEditor"), TimeSpan.FromSeconds(3)).Result);
        var added = 0;
        while (added < 60 && WaitForId("RibbonEditor_PageCatalog", 2) is { } catalogue && catalogue.AsComboBox().SelectedItem is not null
               && TabTo("RibbonEditor_AddPage"))
        {
            Press(VirtualKeyShort.RETURN);
            added++;
        }
        Check($"the catalogue's pages were added with Enter ({added})", () => added > 0);

        Check("Tab reaches Done", () => TabTo("RibbonEditor_Done"));
        Press(VirtualKeyShort.RETURN);
        Check("Done puts the editor away", () => WaitForGone("Chrome_RibbonEditor", 5));
    }

    /// <summary>
    /// Three pages open from the ribbon; Ctrl+PageDown and Ctrl+PageUp step the tab in front along them and round; F6 to the tab
    /// strip, the arrows and Enter bring another forward; Ctrl+W closes what was opened.
    /// </summary>
    private void GoAlongTheTabs()
    {
        foreach (var id in new[] { "Ribbon_Solver", "Ribbon_Artist", "Ribbon_Processes" })
        {
            if (!ToTheRibbon() || !AlongTheBarTo(id)) continue;
            Press(VirtualKeyShort.RETURN);
        }
        var tabs = Tabs().Select(tab => tab.Properties.AutomationId.ValueOrDefault ?? "").ToList();
        Check($"the three pages stand in the strip ({string.Join(", ", tabs)})", () => tabs.Count >= 4);
        if (tabs.Count < 2) return;

        var front = FrontTabId();
        var at = tabs.IndexOf(front ?? "");
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.NEXT);
        Wait.UntilInputIsProcessed();
        var after = tabs[(at + 1) % tabs.Count];
        Check($"Ctrl+PageDown brings the next tab forward ({after})", () => Retry.WhileFalse(() => FrontTabId() == after, TimeSpan.FromSeconds(3)).Result);
        Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.PRIOR);
        Wait.UntilInputIsProcessed();
        Check($"Ctrl+PageUp brings the one before back ({front})", () => Retry.WhileFalse(() => FrontTabId() == front, TimeSpan.FromSeconds(3)).Result);

        var target = tabs.First(id => id != front);
        Check("F6 reaches the tab strip", () => RegionTo("TabStrip"));
        Check($"the arrows reach the {target} tab", () => AlongTheBarTo(target));
        Press(VirtualKeyShort.RETURN);
        Check($"Enter brings the {target} tab forward", () => Retry.WhileFalse(() => FrontTabId() == target, TimeSpan.FromSeconds(3)).Result);

        for (var closing = 0; closing < 3 && Tabs().Count > 1; closing++)
        {
            Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.KEY_W);
            Wait.UntilInputIsProcessed();
        }
    }

    /// <summary>The keyboard's focus put in the ribbon: Ctrl+Tab to the AI bar, then F6 — the ribbon is the region after it, round.</summary>
    private bool ToTheRibbon()
    {
        if (FocusIsIn("RibbonControl")) return true;
        if (!FocusIsIn("AiInputBox")) Keyboard.TypeSimultaneously(VirtualKeyShort.CONTROL, VirtualKeyShort.TAB);
        Wait.UntilInputIsProcessed();
        Press(VirtualKeyShort.F6);
        return Retry.WhileFalse(() => FocusIsIn("RibbonControl"), TimeSpan.FromSeconds(2)).Result;
    }

    /// <summary>The arrows pressed along the bar the focus is in until it is on <paramref name="automationId"/>; false past <see cref="BarReach"/>.</summary>
    private bool AlongTheBarTo(string automationId)
    {
        for (var presses = 0; presses <= BarReach; presses++)
        {
            if (FocusedId() == automationId) return true;
            Press(VirtualKeyShort.RIGHT);
        }
        return false;
    }

    /// <summary>F6 pressed until the focus is on, or inside, <paramref name="automationId"/>; false past <see cref="RegionReach"/>.</summary>
    private bool RegionTo(string automationId)
    {
        for (var presses = 0; presses <= RegionReach; presses++)
        {
            if (FocusIsIn(automationId)) return true;
            Press(VirtualKeyShort.F6);
        }
        return false;
    }

    /// <summary>Tab pressed until the focus is on, or inside, <paramref name="automationId"/> — inside a dialog, where Tab is the way.</summary>
    private bool TabTo(string automationId)
    {
        for (var presses = 0; presses <= 30; presses++)
        {
            if (FocusIsIn(automationId)) return true;
            Press(VirtualKeyShort.TAB);
        }
        return false;
    }

    private static void Press(VirtualKeyShort key)
    {
        Keyboard.Type(key);
        Wait.UntilInputIsProcessed();
    }

    /// <summary>The ids of the buttons on screen whose id starts with <paramref name="prefix"/>, in the order they stand.</summary>
    private List<string> ButtonIds(string prefix)
        => [.. MainWindow.FindAllDescendants(cf => cf.ByControlType(ControlType.Button))
                         .Select(button => button.Properties.AutomationId.ValueOrDefault ?? "")
                         .Where(id => id.StartsWith(prefix, StringComparison.Ordinal))
                         .Distinct()];
}
