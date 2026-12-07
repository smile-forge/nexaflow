using System.IO;
using System.Linq;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

namespace Nexaflow.Tests.Features.Json.UI;

/// <summary>
/// One-pass UI journeys for the JSON viewer, opened through the explicit <b>"ShowJsonAction"</b> ActionStrip button (not a
/// default-mapping double-click). The page ships with the Avalonia app, so they run with NEXAFLOW_TEST_JOURNEY_APP=Shell.
/// <para>
/// It works the toolbar over an array of objects: the whole root array tabled in the grid that stands in the list's place, and back
/// to the tree; a row's expander and the breadcrumb trail a selection builds; a nested array drawn as a table beneath its row and
/// then as its text, and back to the tree; then Format, which re-indents, marks the document modified and so reveals Save and the
/// status bar's flag, so those are checked last. Each step is soft-asserted so a single gap doesn't hide the rest.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("json")]
[CoversNode("json-ui")]
public class JsonJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [CoversNode("json-text-mode")]
    [CoversNode("json-table-mode")]
    public void Json_Toolbar_RespondsInOnePass()
    {
        var view = OpenFileVia(TestSampleData.Path("json"), "array.json", "ShowJsonAction", "JsonView");
        Assert.IsNotNull(view, "JsonView did not open via the 'As Json' action.");

        // View-mode toggles — always present in the toolbar. Tree is pressed so the rows below are the tree's.
        CheckInvoke("Tree mode toggle",  "Json_TreeMode");
        CheckPresent("Text mode toggle",  "Json_TextMode");
        CheckPresent("Table mode toggle", "Json_TableMode");

        // ── The root array as a table ─────────────────────────────────────────
        // The root is an array of objects: tabled, a grid takes the list's place.
        Check("Selecting the root", () => SelectRow("Json_DisplayList", "$ ") && WaitForFs(() => CountOf("Json_Breadcrumb") == 1, 3));
        CheckInvoke("Table mode on the root array", "Json_TableMode");
        Check("The whole document is a table", () => WaitForId("Json_RootTable", 3) is not null);
        CheckInvoke("Tree mode, from the table", "Json_TreeMode");
        Check("The tree is back", () => WaitForId("Json_RootTable", 2) is null && WaitForId("Json_DisplayList", 3) is not null);

        // ── Tree rows and the breadcrumb trail ────────────────────────────────
        // A row's chevron toggles its children: [0] opens onto "id", "name", "role" and "logins".
        Check("A row's expander opens it", () =>
            WaitForFs(() => CountOf("Json_RowExpand") > 1, 5) && PressNth("Json_RowExpand", 1)
            && WaitForFs(() => CountOf("Json_RowExpand") > 5, 3));
        // Selecting "logins", inside [0], builds its path as breadcrumbs, from "$" down: $ / [0] / "logins".
        Check("Selecting a row builds its breadcrumbs", () =>
            SelectRow("Json_DisplayList", "\"logins\"") && WaitForFs(() => CountOf("Json_Breadcrumb") == 3, 3));

        // ── The selected node drawn another way ───────────────────────────────
        // "logins" is an array of objects, so it tables: a grid of its keys beneath its row.
        CheckInvoke("Table mode on a nested array of objects", "Json_TableMode");
        Check("Its table opens beneath the row", () => WaitForId("Json_InlineTable", 3) is not null);
        CheckInvoke("Text mode", "Json_TextMode");
        Check("Its JSON opens in an editor, in the table's place", () =>
            WaitForId("Json_InlineEditor", 3) is not null && WaitForId("Json_InlineTable", 2) is null);
        CheckInvoke("Tree mode", "Json_TreeMode");
        Check("Back in the tree, the editor is gone", () => WaitForId("Json_InlineEditor", 2) is null);

        // The "$" crumb selects the root, shortening the trail.
        Check("The root crumb selects the root, shortening the trail", () =>
            PressNth("Json_Breadcrumb", 0) && WaitForFs(() => CountOf("Json_Breadcrumb") == 1, 3));

        // Format re-indents the document → marks it modified → reveals the Save button and the status bar's flag.
        CheckInvoke("Format", "Json_Format");
        CheckPresent("Save (visible after Format modifies)", "Json_Save");
        CheckPresent("The status bar says the document is modified", "Json_Modified");

        AssertJourney();
    }

    /// <summary>
    /// Selects the list's realised row whose name starts with <paramref name="named"/> — a row is named by its key and what it holds,
    /// <c>"logins" [  ]  2 items</c>. By name, not by place: a virtualizing list hands UI Automation its rows in the order it made them.
    /// </summary>
    private bool SelectRow(string listId, string named)
    {
        var row = MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(listId))
                            ?.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem))
                            .FirstOrDefault(r => r.Name?.StartsWith(named, StringComparison.Ordinal) == true);
        if (row is null) return false;
        row.Patterns.SelectionItem.PatternOrDefault?.Select();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
