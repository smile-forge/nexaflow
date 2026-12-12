using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The JSON page does what it is for, end to end, and each step checks what it did rather than that a control was there. A small array
/// of objects is opened through <b>As Json</b>: tabled whole, then as a tree whose expander opens a row and whose selection builds its
/// trail; a nested array tabled and shown as its text; a path typed in the AI bar selects what it names; Format re-indents and marks the
/// document changed. Then a file of thirty thousand items streams — its first rows ready before it is read through — and a search from
/// the AI bar finds the last item, read from deep in the file and shown.
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("json")]
[CoversNode("json-ui")]
public class JsonJourneyTests : UiJourneyTestBase
{
    private const int LargeItems = 30_000;

    [TestMethod]
    [CoversNode("json-text-mode")]
    [CoversNode("json-table-mode")]
    [JourneyCovers("node:json-open-actions")]
    [JourneyCovers("node:json-path-query")]
    [JourneyCovers("node:json-search")]
    [JourneyCovers("node:json-windowing")]
    public void A_document_is_tabled_walked_queried_and_formatted_and_a_large_one_streams_and_is_searched()
    {
        var view = OpenFileVia(TestSampleData.Path("json"), "array.json", "ShowJsonAction", "JsonView");
        Assert.IsNotNull(view, "JsonView did not open via the 'As Json' action.");

        // ── The root array as a table, and back ───────────────────────────────
        CheckInvoke("Tree mode", "Json_TreeMode");
        Check("Selecting the root", () => SelectRow("Json_DisplayList", "$ ") && WaitForFs(() => CountOf("Json_Breadcrumb") == 1, 3));
        CheckInvoke("Table mode on the root array", "Json_TableMode");
        Check("The whole document is a table", () => WaitForId("Json_RootTable", 3) is not null);
        CheckInvoke("Tree mode, from the table", "Json_TreeMode");
        Check("The tree is back", () => WaitForId("Json_RootTable", 2) is null && WaitForId("Json_DisplayList", 3) is not null);

        // ── Tree rows and the breadcrumb trail ────────────────────────────────
        Check("A row's expander opens it", () =>
            WaitForFs(() => CountOf("Json_RowExpand") > 1, 5) && PressNth("Json_RowExpand", 1)
            && WaitForFs(() => CountOf("Json_RowExpand") > 5, 3));
        Check("Selecting a row builds its trail: $ / [0] / \"logins\"", () =>
            SelectRow("Json_DisplayList", "\"logins\"") && WaitForFs(() => CountOf("Json_Breadcrumb") == 3, 3));

        // ── The selected node drawn another way ───────────────────────────────
        CheckInvoke("Table mode on a nested array of objects", "Json_TableMode");
        Check("Its table opens beneath the row", () => WaitForId("Json_InlineTable", 3) is not null);
        CheckInvoke("Text mode", "Json_TextMode");
        Check("Its JSON opens in an editor, in the table's place", () =>
            WaitForId("Json_InlineEditor", 3) is not null && WaitForId("Json_InlineTable", 2) is null);
        CheckInvoke("Tree mode", "Json_TreeMode");
        Check("Back in the tree, the editor is gone", () => WaitForId("Json_InlineEditor", 2) is null);
        Check("The root crumb selects the root, shortening the trail", () =>
            PressNth("Json_Breadcrumb", 0) && WaitForFs(() => CountOf("Json_Breadcrumb") == 1, 3));

        // ── A path from the AI bar ────────────────────────────────────────────
        Check("'$[0].logins' typed in the AI bar selects that array: its trail is $ / [0] / \"logins\"", () =>
            AskTheAiBar("$[0].logins") && WaitForFs(() => CountOf("Json_Breadcrumb") == 3, 5));

        // ── Format ────────────────────────────────────────────────────────────
        CheckInvoke("Format", "Json_Format");
        Check("Formatting changes the document: Save is offered and the status bar says so", () =>
            WaitForId("Json_Save", 3) is not null && WaitForId("Json_Modified", 3) is not null);

        // ── A large file streams, and is searched to its end ──────────────────
        var folder = TestTemp.CreateSubdirectory("ux-json-").FullName;
        File.WriteAllText(Path.Combine(folder, "large.json"),
            "[" + string.Join(",\n", Enumerable.Range(0, LargeItems).Select(i =>
                $"{{\"id\":{i},\"name\":\"item_{i}\",\"note\":\"an entry long enough that thirty thousand of them stream\"}}")) + "]");
        var large = OpenFileVia(folder, "large.json", "ShowJsonAction", "JsonView");
        Check("A large file opens on a JSON page", () => large is not null);
        Check("Its first rows are ready before it is read through", () => WaitForFs(() => RowNamed("Json_DisplayList", "[0]") is not null, 10));
        Check($"'?item_{LargeItems - 1}' from the AI bar finds the last item, read in from deep in the file and shown", () =>
            AskTheAiBar($"?item_{LargeItems - 1}") && WaitForFs(() => RowNamed("Json_DisplayList", $"[{LargeItems - 1}]") is not null, 20));

        AssertJourney();
    }

    /// <summary>The list's realised row whose name starts with <paramref name="named"/>; rows are named by key and what they hold.</summary>
    private AutomationElement? RowNamed(string listId, string named) =>
        MainWindow.FindFirstDescendant(cf => cf.ByAutomationId(listId))
                  ?.FindAllChildren(cf => cf.ByControlType(ControlType.ListItem))
                  .FirstOrDefault(r => r.Name?.StartsWith(named, StringComparison.Ordinal) == true);

    /// <summary>
    /// Selects the list's realised row whose name starts with <paramref name="named"/>. By name, not by place: a virtualizing list hands
    /// UI Automation its rows in the order it made them.
    /// </summary>
    private bool SelectRow(string listId, string named)
    {
        if (RowNamed(listId, named) is not { } row) return false;
        row.Patterns.SelectionItem.PatternOrDefault?.Select();
        Wait.UntilInputIsProcessed();
        return true;
    }
}
