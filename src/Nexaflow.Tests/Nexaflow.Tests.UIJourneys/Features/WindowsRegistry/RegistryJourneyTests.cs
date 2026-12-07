using System;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.WindowsAPI;

namespace Nexaflow.Tests.Features.WindowsRegistry.UI;

/// <summary>
/// One-pass UI journey for the Windows Registry browser/editor (PageKind "WindowsRegistry", root <c>RegistryView</c>),
/// opened straight to its tab with <c>--openTab WindowsRegistry</c>. Its views are Avalonia's, so it is driven against
/// the Avalonia app (<c>NEXAFLOW_TEST_JOURNEY_APP=Shell</c>).
/// <para>
/// Nothing here writes to the registry. The hive selector, the key tree and the value list are exercised; Export and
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
    public void Registry_ReadOnlyNavControls_RespondInOnePass()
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

        AssertJourney();
    }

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
