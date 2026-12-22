using System;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// One-pass UI journey for the Windows Registry browser/editor (PageKind "WindowsRegistry", root <c>RegistryView</c>),
/// opened straight to its tab with <c>--openTab WindowsRegistry</c>.
/// <para>
/// The app writes nothing to the registry here: the two keys a search finds are planted under HKCU by the journey itself, and taken
/// away after. A search walks the hive and the chip steps the tree through what it found; the ▾ after a crumb goes to a key beside it; the tab pinned to the ribbon makes a button
/// that opens a tab rooted at its key, which searches only under it, and the button is deleted again. The hive selector, the key tree and the value list are exercised; Export and
/// Import are present-checked but never pressed (both raise a file picker, and Import writes the .reg it is given). Each
/// context menu is opened and every item it offers is present-checked; only the items that just ask are pressed — New Key
/// on the tree, New ▸ String on the values — and their prompt is cancelled, since both write only on OK. The codec,
/// writer, path and search logic is covered headlessly by the WindowsRegistry unit tests, and the view's bindings by
/// RegistryViewTests. Checks are soft, so one gap doesn't hide the rest of the pass.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("win-registry")]
public class RegistryJourneyTests : UiJourneyTestBase
{
    protected override string? LaunchTabKind => "WindowsRegistry";

    /// <summary>What the key tree's menu offers.</summary>
    private static readonly string[] KeyMenu = ["Registry_NewKey", "Registry_RenameKey", "Registry_DeleteKey", "Registry_ExportKey"];

    /// <summary>What the value list's menu offers, and its New ▸ submenu.</summary>
    private static readonly string[] ValueMenu = ["Registry_ModifyValue", "Registry_NewValue", "Registry_DeleteValue"];
    private static readonly string[] NewValueMenu =
    [
        "Registry_NewValue_String", "Registry_NewValue_ExpandString", "Registry_NewValue_DWord",
        "Registry_NewValue_QWord", "Registry_NewValue_Binary", "Registry_NewValue_MultiString",
    ];

    [TestMethod]
    [JourneyCovers("node:win-registry-search")]
    [JourneyCovers("node:registry-pin-to-ribbon")]
    [JourneyCovers("node:chrome-tab-pin-ribbon")]
    public void Registry_ReadOnlyNavControls_RespondInOnePass()
    {
        PlantKeys();
        try { Walk(); }
        finally { RemoveKeys(); }
    }

    private void Walk()
    {
        var view = WaitForId("RegistryView", 15);
        Assert.IsNotNull(view, "RegistryView did not open via --openTab WindowsRegistry.");

        CheckPresent("Root selector", "Registry_RootSelector");
        CheckInvoke("Root selector (open)", "Registry_RootSelector");
        // Closed again: an open drop-down would take the next click — the tree's right-click — to close itself.
        Check("Root selector (close)", () => { Keyboard.Type(VirtualKeyShort.ESCAPE); Wait.UntilInputIsProcessed(); return true; });
        CheckPresent("Key tree", "Registry_KeyTree");
        CheckPresent("Value list", "Registry_ValueList");

        // The values sort by each header, invoked as a screen reader invokes it; names tell the values apart.
        CheckSortsBy("Values sort by name", "Registry_ValueList", "Registry_Column_Name", reorders: true);
        CheckSortsBy("Values sort by type", "Registry_ValueList", "Registry_Column_Type");
        CheckSortsBy("Values sort by data", "Registry_ValueList", "Registry_Column_Data");

        // Present, never pressed: both raise a modal file picker, and Import writes the .reg into the registry.
        CheckPresent("Export toolbar button", "Registry_Export");
        CheckPresent("Import toolbar button", "Registry_Import");

        // The key tree's menu, then the prompt New Key raises — opened and cancelled. The key is made only on OK, so OK
        // is present-checked and Cancel is what closes it.
        Check("The key tree's menu opens", () => OpenMenuOn("Registry_KeyTree"));
        foreach (var id in KeyMenu) Check($"The key menu offers {id}", () => MenuItem(id) is not null);
        Check("New Key raises the prompt", () => Press("Registry_NewKey"));
        CheckPresent("Prompt value", "Registry_PromptValue");
        CheckPresent("Prompt confirm", "Registry_PromptConfirm");
        CheckDoes("Prompt cancel closes the prompt", "Registry_PromptCancel",
                  () => WaitForGone("Registry_PromptConfirm"));

        // The value list's menu and its New ▸ submenu, then the prompt New ▸ String raises — cancelled the same way.
        Check("The value list's menu opens", () => OpenMenuOn("Registry_ValueList"));
        foreach (var id in ValueMenu) Check($"The value menu offers {id}", () => MenuItem(id) is not null);
        Check("New opens its submenu", () => Press("Registry_NewValue"));
        foreach (var id in NewValueMenu) Check($"New offers {id}", () => MenuItem(id) is not null);
        Check("New ▸ String raises the prompt", () => Press("Registry_NewValue_String"));
        CheckDoes("Prompt cancel closes the value prompt", "Registry_PromptCancel",
                  () => WaitForGone("Registry_PromptConfirm"));

        // ── "?" walks the hive the tab has open: both keys holding the word are found, and the chip takes the tree to each ──
        Check("A '?' search is taken by the AI bar", () => AskTheAiBar("?" + Marker));
        Check("It finds both keys that hold the word", () => WaitForFs(() => MatchesSaid(2), 30));
        var first = ShownMark();
        Check("The tree is taken to the first, its value on screen", () => first is not null);
        CheckDoes("Next takes it to the other", "Registry_SearchNext", () => WaitForFs(() => ShownMark() is { } shown && shown != first, 5));
        if (ShownMark() != FarMark) CheckInvoke("Previous goes back to Far", "Registry_SearchPrevious");
        Check("Far is on screen", () => WaitForFs(() => ShownMark() == FarMark, 5));

        // ── Sideways: the ▾ after a crumb lists the keys at its level, its own chosen, and the arrow keys and Enter go to another ──
        Check("The ▾ after Far's crumb lists the keys beside it", () =>
            PressNth("Breadcrumb_Siblings", -1) && WaitFor(() => FindInAppWindows("Breadcrumb_SiblingList")?.FindFirstDescendant(cf => cf.ByName("NexaflowJourney")), 5) is not null);
        Check("Up and Enter go to the key above it in the list", () =>
        {
            PressKey(VirtualKeyShort.UP);
            PressKey(VirtualKeyShort.RETURN);
            return WaitForFs(() => WaitForId("Chrome_BreadcrumbBar", 1)?.FindFirstDescendant(cf => cf.ByName("NexaflowJourney")) is not null && ShownMark() is null, 5);
        });
        Check("The search still steps from there, on to Deep", () =>
        {
            for (var step = 0; step < 2 && ShownMark() != DeepMark; step++) { PressNth("Registry_SearchNext", 0); WaitForFs(() => ShownMark() is not null, 3); }
            return ShownMark() == DeepMark;
        });

        // ── Pinned from the tab's menu: re-rooted at Deep, a ribbon button that opens a tab rooted there, searching only under it ──
        Check("The tab's menu pins it to the ribbon", () =>
        {
            if (WaitForId("TabItem_WindowsRegistry", 5) is not { } tab) return false;
            tab.RightClick();
            Wait.UntilInputIsProcessed();
            return PickMenuItem("Pin to Ribbon") && WaitForId(PinnedButton, 5) is not null;
        });
        // A button whose page is open brings that tab forward, so the tab is closed first: the button has to make it again.
        CheckDoes("The pinned tab is closed", "CloseTab_WindowsRegistry", () => WaitForFs(() => CountOf("TabItem_WindowsRegistry") == 0, 5));
        CheckDoes("The ribbon button opens it again", PinnedButton, () => WaitForFs(() => CountOf("TabItem_WindowsRegistry") == 1, 10));
        Check("where Deep's crumb has no ▾: the tab stays at or below it", () => CountOf("Breadcrumb_Siblings") == 0);
        Check("Rooted at Deep", () =>
            WaitForFs(() => WaitForId("Registry_KeyTree", 1)?.FindFirstDescendant(cf => cf.ByName(@"HKCU\" + DeepKey)) is not null, 10));
        Check("A search there finds only the key under it", () =>
            AskTheAiBar("?" + Marker) && WaitForFs(() => MatchesSaid(1), 30) && WaitForFs(() => ShownMark() == DeepMark, 5));

        Check("The pinned button is deleted from the ribbon again", () =>
        {
            if (WaitForId(PinnedButton, 3) is not { } pinned) return false;
            pinned.RightClick();
            Wait.UntilInputIsProcessed();
            return PickMenuItem("Delete") && PressNth("Chrome_ConfirmOk", 0) && WaitForFs(() => !Exists(PinnedButton), 5);
        });

        AssertJourney();
    }

    /// <summary>A word only the journey's own keys hold, as value data.</summary>
    private const string Marker = "zqxkestrel";

    /// <summary>The journey's keys under HKCU: Deep, two levels under the first, and Far, beside it.</summary>
    private const string JourneyKey = @"Software\NexaflowJourney", DeepKey = JourneyKey + @"\Inner\Deep", FarKey = @"Software\NexaflowJourneyFar";

    /// <summary>The value each holds the word in, which the value list shows when the tree is on its key.</summary>
    private const string DeepMark = "DeepMark", FarMark = "FarMark";

    /// <summary>The ribbon button a tab pinned at Deep makes: named for the key.</summary>
    private const string PinnedButton = "Ribbon_Deep";

    private static void PlantKeys()
    {
        using (var deep = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(DeepKey)) deep.SetValue(DeepMark, Marker);
        using (var far = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(FarKey)) far.SetValue(FarMark, Marker);
    }

    private static void RemoveKeys()
    {
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(JourneyKey, throwOnMissingSubKey: false);
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(FarKey, throwOnMissingSubKey: false);
    }

    /// <summary>Which of the journey's values the value list shows — so which of its keys the tree is on.</summary>
    private string? ShownMark() =>
        WaitForName(DeepMark, 1) is not null ? DeepMark : WaitForName(FarMark, 1) is not null ? FarMark : null;

    /// <summary>Whether the search chip on screen says it found <paramref name="count"/> keys.</summary>
    private bool MatchesSaid(int count) =>
        MainWindow.FindAllDescendants(cf => cf.ByAutomationId("Registry_SearchMatchCount"))
                  .Any(text => text.Name?.StartsWith($"{count} ", StringComparison.Ordinal) == true);

    /// <summary>Right-clicks <paramref name="targetId"/>, opening its context menu.</summary>
    private bool OpenMenuOn(string targetId)
    {
        var target = WaitForId(targetId, 5);
        if (target is null) return false;
        target.RightClick();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>A menu item by its id. A menu is a popup in its own window, so it is found from the desktop rather than
    /// the shell window.</summary>
    private AutomationElement? MenuItem(string id) =>
        Retry.WhileNull(() => Automation.GetDesktop().FindFirstDescendant(cf => cf.ByAutomationId(id)),
                        TimeSpan.FromSeconds(5)).Result;

    private bool Press(string menuItemId)
    {
        if (MenuItem(menuItemId) is not { } item) return false;
        item.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
