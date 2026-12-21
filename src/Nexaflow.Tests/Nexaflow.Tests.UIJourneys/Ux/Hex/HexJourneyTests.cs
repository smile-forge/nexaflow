using System.IO;
using System.Linq;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// One-pass UI journey for the Hex (binary) viewer: opens a binary sample via the explicit <b>"ShowBinaryAction"</b>
/// ActionStrip button (not a default-mapping double-click), then exercises the page — the two panes and their scroll bar, the
/// edit-mode buttons, Go To, undo/redo, the Save split and its menu, the encoding, the decoded pane's toggle, the copy menu over the
/// bytes and the zoom — soft-asserting each so a single gap doesn't hide the rest. The buffer opens read-only; the one edit made (to
/// reach the save menu) is undone, and Save is never pressed, so the sample file is never written.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("hex")]
[CoversNode("hex-ui")]
public class HexJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [JourneyCovers("node:hex-open-actions")]
    public void Hex_Controls_RespondInOnePass()
    {
        var file = Path.GetFileName(TestSampleData.Files("binary").First());
        var view = OpenFileVia(TestSampleData.Path("binary"), file, "ShowBinaryAction", "HexView");
        Assert.IsNotNull(view, "HexView did not open via the 'As Hex' action.");

        // The bytes: the hex grid, the decoded pane beside it, one scroll bar for both.
        CheckPresent("Byte grid", "Hex_Bytes");
        CheckPresent("Decoded pane", "Hex_Text");
        CheckPresent("Scroll bar", "Hex_Scroll");

        // Goto — jump to a hex offset (safe, read-only navigation): the status bar then names it.
        Check("Goto box present", () => WaitForId("Hex_Goto", 5) is not null);
        Check("Goto takes an offset", () => TypeInto("Hex_Goto", "20"));
        CheckDoes("Goto go button moves the cursor", "Hex_GotoGo", () => WaitForFs(() => StatusSays("0x00000020"), 3));

        // Edit-mode buttons (opens read-only; through the other two and back to read-only).
        Check("Opens read-only", () => IsOn("Hex_ModeReadOnly"));
        CheckDoes("Insert mode", "Hex_EditMode", () => WaitForFs(() => IsOn("Hex_EditMode") && !IsOn("Hex_ModeReadOnly"), 3));
        CheckDoes("Overwrite mode", "Hex_ModeOverwrite", () => WaitForFs(() => IsOn("Hex_ModeOverwrite") && !IsOn("Hex_EditMode"), 3));
        CheckDoes("Read-only mode", "Hex_ModeReadOnly", () => WaitForFs(() => IsOn("Hex_ModeReadOnly"), 3));

        // Undo / Redo — present but *disabled* on a freshly-opened clean buffer (nothing to undo/redo),
        // so present-check only; invoking a disabled button would throw ElementNotEnabledException.
        CheckPresent("Undo", "Hex_Undo");
        CheckPresent("Redo", "Hex_Redo");

        // Save — present (disabled on a clean buffer; present-check only to avoid any write).
        CheckPresent("Save", "Hex_Save");

        // Save options — the split button's drop half, bound to IsModified, so dead on a clean buffer. Reaching
        // its menu takes one real edit; Undo takes it back, and neither menu entry is ever pressed, so the sample
        // on disk is never written.
        Check("Save options is disabled on a clean buffer", () => WaitForId("Hex_SaveOptions", 5) is { IsEnabled: false });
        Check("An overwrite edit makes the buffer dirty", MakeOneEdit);
        CheckDoes("Save options opens the save menu", "Hex_SaveOptions",
                  () => WaitForFs(() => FindInAppWindows("Hex_SaveMenuSave") is not null, 3));
        Check("The save menu offers Save As", () => FindInAppWindows("Hex_SaveMenuSaveAs") is not null);
        Check("The save menu closes", () => CloseMenu("Hex_SaveMenuSave"));
        CheckDoes("Undo reverts the edit", "Hex_Undo",
                  () => WaitForFs(() => WaitForId("Hex_SaveOptions", 1) is { IsEnabled: false }, 3));
        CheckDoes("Back to read-only", "Hex_ModeReadOnly", () => WaitForFs(() => IsOn("Hex_ModeReadOnly"), 3));

        // Encoding: the selector, and the status bar naming what the decoded pane reads with.
        CheckPresent("Encoding selector", "Hex_Encoding");
        Check("Picking UTF-8 is what the decoded pane reads with", () => PickEncoding(2) && WaitForFs(() => EncodingStatusIs("UTF-8"), 3));
        Check("Back to Auto", () => PickEncoding(0));

        // Copy, from the menu over the bytes. Select all is what it offers that the status bar can show.
        Check("Right-clicking the bytes opens the copy menu", OpenCopyMenu);
        Check("Copy as hex", () => FindInAppWindows("Hex_CopyHex") is not null);
        Check("Copy as text", () => FindInAppWindows("Hex_CopyText") is not null);
        Check("Copy offset", () => FindInAppWindows("Hex_CopyOffset") is not null);
        Check("Select all selects every byte", () => PickMenuItemById("Hex_SelectAll") && WaitForFs(() => StatusSays("0x0 –"), 3));

        // Evaluate-pane toggle: hides the decoded pane, and brings it back.
        CheckDoes("Evaluate pane toggle hides the decoded pane", "Hex_EvalPane", () => WaitForFs(() => WaitForId("Hex_Text", 1) is null, 3));
        CheckDoes("Evaluate pane toggle shows it again", "Hex_EvalPane", () => WaitForId("Hex_Text", 3) is not null);

        // Zoom, in the status bar. The label is a button whose flyout holds the presets, which exist in the UIA tree only while
        // it is open.
        CheckInvoke("Zoom label (opens the preset popup)", "Hex_ZoomLabel");
        Check("Zoom popup opens", () => WaitForId("Hex_Zoom100", 3) is not null);
        CheckPresent("Zoom 80%",  "Hex_Zoom80");
        CheckPresent("Zoom 130%", "Hex_Zoom130");

        // Require a preset to land: zooming re-measures the cell, so this is also the check that a resized grid
        // still renders rather than throwing on the way.
        Check("Zoom starts at 100%", () => ZoomLabelReads("Hex", "100%"));
        CheckDoes("Zoom 120% applies", "Hex_Zoom120", () => ZoomLabelReads("Hex", "120%"));

        CheckInvoke("Zoom label (reopen)", "Hex_ZoomLabel");
        CheckDoes("Zoom 100% restores the default", "Hex_Zoom100", () => ZoomLabelReads("Hex", "100%"));
        Check("The encoding status is shown", () => WaitForId("Hex_EncodingStatus", 3) is not null);

        // ── The fallback: a file nothing more specific claims opens in the hex editor on a double-click ──
        var unclaimed = TestTemp.CreateSubdirectory("ux-hex-unclaimed-").FullName;
        File.WriteAllBytes(Path.Combine(unclaimed, "unclaimed.zqxbin"), [0x4E, 0x46, 0x00, 0x01, 0xFF, 0x00, 0x7F]);
        var hexTabs = CountOf("TabItem_Hex");
        Check("A file nothing else claims opens in the hex editor on a double-click", () =>
        {
            NavigateFileBrowserTo(unclaimed);
            if (WaitForName("unclaimed.zqxbin", 8) is not { } row) return false;
            row.DoubleClick();
            Wait.UntilInputIsProcessed();
            return WaitForFs(() => CountOf("TabItem_Hex") == hexTabs + 1, 15);
        });

        AssertJourney();
    }

    /// <summary>Whether an edit-mode button, or the pane toggle, reads as on — by its selection or its toggle state, whichever it has.</summary>
    private bool IsOn(string automationId)
    {
        var element = WaitForId(automationId, 2);
        if (element is null) return false;
        if (element.Patterns.SelectionItem.PatternOrDefault is { } item) return item.IsSelected.ValueOrDefault;
        return element.Patterns.Toggle.PatternOrDefault is { } toggle && toggle.ToggleState.ValueOrDefault == ToggleState.On;
    }

    /// <summary>Whether the status bar's cursor or selection text contains <paramref name="text"/>.</summary>
    private bool StatusSays(string text) =>
        PageElement().FindAllDescendants(cf => cf.ByControlType(ControlType.Text))
              .Any(t => t.Name?.Contains(text, System.StringComparison.Ordinal) == true);

    private AutomationElement PageElement() => WaitForId("HexView", 2) ?? MainWindow;

    private bool EncodingStatusIs(string name) => WaitForId("Hex_EncodingStatus", 1)?.Name == name;

    /// <summary>Picks the <paramref name="index"/>th encoding from the selector, the way the list is opened and chosen from.</summary>
    private bool PickEncoding(int index)
    {
        var combo = WaitForId("Hex_Encoding", 3)?.AsComboBox();
        if (combo is null) return false;
        combo.Select(index);
        Wait.UntilInputIsProcessed();
        combo.Collapse();
        return WaitForFs(() => combo.SelectedItem is not null, 2);
    }

    /// <summary>
    /// Switches to overwrite, clicks a byte in the grid and types one byte — the grid takes the keyboard on a press, and a press lands
    /// on the byte under it.
    /// </summary>
    private bool MakeOneEdit()
    {
        var overwrite = WaitForId("Hex_ModeOverwrite", 5);
        var bytes = WaitForId("Hex_Bytes", 5);
        if (overwrite is null || bytes is null) return false;

        overwrite.Click();
        Wait.UntilInputIsProcessed();

        var area = bytes.BoundingRectangle;
        Mouse.Click(new System.Drawing.Point(area.Left + area.Width / 3, area.Top + 30));
        Wait.UntilInputIsProcessed();

        Keyboard.Type("00");
        Wait.UntilInputIsProcessed();
        return WaitForFs(() => WaitForId("Hex_SaveOptions", 1) is { IsEnabled: true }, 3);
    }

    /// <summary>Right-clicks the byte grid, which opens the menu of what can be done with the bytes.</summary>
    private bool OpenCopyMenu()
    {
        var bytes = WaitForId("Hex_Bytes", 5);
        if (bytes is null) return false;
        RightClickAt(CentreOf(bytes));
        return WaitForFs(() => FindInAppWindows("Hex_CopyHex") is not null, 3);
    }

    /// <summary>Closes an open menu with Escape, as a person backs out of one, and waits for the item it showed to go.</summary>
    private bool CloseMenu(string itemId)
    {
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Wait.UntilInputIsProcessed();
        return WaitForFs(() => FindInAppWindows(itemId) is null, 3);
    }
}
