using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using Nexaflow.Tests.Features.UI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The Tabular page does what it is for, end to end. A small CSV opened through <b>As Table</b> says the shape it was read as and how
/// many rows it holds; a header orders them; each column's funnel narrows them by words, numbers and truths, and lets them back; a
/// reshaping is saved as a template, applied and deleted, and another, removed in Options, is gone from the page; a file of dates takes a
/// day and a time. A file far larger than one window is
/// counted to its end and searched from the AI bar to its last row. The tab's folder crumb opens the folder it came from.
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("tabular")]
public class TabularJourneyTests : OptionsOverlayJourney
{
    private const int LargeRows = 50_000;

    [TestMethod]
    [CoversNode("tabular-ui")]
    [JourneyCovers("node:tabular-open-action")]
    [JourneyCovers("node:tabular-templates")]
    [JourneyCovers("node:tabular-windowed-load")]
    [JourneyCovers("node:tabular-search")]
    [JourneyCovers("node:tabular-breadcrumb")]
    [JourneyCovers("node:chrome-breadcrumb-crosstab")]
    [JourneyCovers("config:TabularTemplatesConfig.Templates")]
    public void A_table_is_sorted_filtered_templated_and_a_large_one_counted_and_searched_to_its_end()
    {
        // comma_header.csv: id (integer), name (text), price (decimal), in_stock (true/false) — eight rows.
        var file = Path.GetFileName(TestSampleData.Files("tabular").First());
        var view = OpenFileVia(TestSampleData.Path("tabular"), file, "ShowTabularAction", "TabularView");
        Assert.IsNotNull(view, "TabularView did not open via the 'As Table' action.");

        // ── Toolbar ───────────────────────────────────────────────────────────
        // The descriptor is how the user checks the file was read the way they expect.
        var shape = CheckPresent("Detected-shape label", "Tabular_ShapeLabel");
        Check("Shape descriptor resolved past 'Detecting…'",
              () => shape is not null && !shape.Name.Contains("Detecting"));

        // ── Grid ──────────────────────────────────────────────────────────────
        CheckPresent("The grid of rows", "Tabular_Grid");
        var count = CheckPresent("The status bar's row count", "Tabular_RowCount");
        Check("The row count is the file's", () => WaitForFs(() => count?.Name.Contains('8') == true, 3));
        CheckSortsBy("A header click orders a small file's rows", "Tabular_Grid", "Tabular_ColumnHeader", reorders: true);

        // ── Filters: a column's funnel picks it out, and its filter narrows the rows ──
        Check("The name column's funnel opens its filter", () =>
            ToggleNth("Tabular_ColumnFilter", 1) && WaitFor(() => FindInAppWindows("Tabular_FilterText"), 3) is not null);
        Check("Words narrow the rows to those holding them", () =>
            TypeInto("Tabular_FilterText", "zmo") && ShownRowsRead("1"));
        Check("The price column's funnel opens its number filter", () =>
            ToggleNth("Tabular_ColumnFilter", 2) && WaitFor(() => FindInAppWindows("Tabular_FilterMin"), 3) is not null);
        Check("A least price leaves no row the words left", () =>
            TypeInto("Tabular_FilterMin", "5") && ShownRowsRead("0"));
        Check("A most price is taken too", () => TypeInto("Tabular_FilterMax", "100") && ShownRowsRead("0"));
        Check("Clearing the words and the bounds lets the rows back", () =>
            TypeInto("Tabular_FilterText", "") && TypeInto("Tabular_FilterMin", "") && TypeInto("Tabular_FilterMax", "") &&
            WaitForGone("Tabular_ShownRows"));
        Check("The in-stock column's funnel opens its true/false filter", () =>
            ToggleNth("Tabular_ColumnFilter", 3) && WaitFor(() => FindInAppWindows("Tabular_FilterTrue"), 3) is not null);
        Check("Hiding the false rows leaves the true ones", () =>
            SetToggle("Tabular_FilterFalse", false) && ShownRowsRead("4"));
        Check("Showing them again lets every row back", () =>
            SetToggle("Tabular_FilterFalse", true) && WaitForGone("Tabular_ShownRows"));
        Check("The funnels put the filters away again", () =>
            ToggleNth("Tabular_ColumnFilter", 3) && ToggleNth("Tabular_ColumnFilter", 2) && ToggleNth("Tabular_ColumnFilter", 1) &&
            WaitForGone("Tabular_FilterText"));

        // ── Template This popup ───────────────────────────────────────────────
        // Opening seeds the name and scope from the file; the pattern box follows the name-pattern scope.
        Check("Template This opens the popup", OpenTemplatePopup);
        Check("The name is seeded from the file", () =>
            FindInAppWindows("Tabular_TemplateName")?.AsTextBox().Text == Path.GetFileNameWithoutExtension(file));
        Check("The name-pattern scope enables its pattern box", () =>
            SelectRadio("Tabular_ScopeGlob") && WaitForFs(() => FindInAppWindows("Tabular_GlobPattern")?.IsEnabled == true, 2));
        Check("The folder scope disables it again", () =>
            SelectRadio("Tabular_ScopeFolder") && WaitForFs(() => FindInAppWindows("Tabular_GlobPattern")?.IsEnabled == false, 2));
        Check("Cancel closes the popup", () => PressInDialog("Tabular_TemplateCancel"));

        // Saved as selectable-only, so it never auto-applies to another file — and into the journey's throwaway config.
        Check("Template This opens it again", OpenTemplatePopup);
        Check("The template can be renamed", () => TypeInPopup("Tabular_TemplateName", "Journey template"));
        Check("The selectable-only scope", () => SelectRadio("Tabular_ScopeManual"));
        Check("Save stores it and closes the popup", () => PressInDialog("Tabular_TemplateSave"));

        // ── Apply Template panel ──────────────────────────────────────────────
        var templates = 0;
        CheckDoes("Apply Template opens the panel, listing the saved template", "Tabular_ApplyTemplate",
                  () => WaitForFs(() => (templates = CountOf("Tabular_TemplateApply")) > 0, 3));
        CheckPresent("Show only compatible toggle", "Tabular_ShowOnlyCompatible");
        Check("Applying it closes the panel", () =>
            PressNth("Tabular_TemplateApply", 0) && WaitForGone("Tabular_ShowOnlyCompatible"));

        CheckDoes("Apply Template opens the panel again", "Tabular_ApplyTemplate",
                  () => WaitForFs(() => CountOf("Tabular_TemplateApply") == templates, 3));
        Check("✕ deletes the template", () =>
            PressNth("Tabular_TemplateDelete", 0) && WaitForFs(() => CountOf("Tabular_TemplateApply") == templates - 1, 3));
        CheckDoes("Templates panel close", "Tabular_TemplatePanelClose",
                  () => WaitForGone("Tabular_ShowOnlyCompatible"));

        // ── Options: the saved templates are listed there, and one removed there is gone from the page ──
        Check("Template This saves another", () =>
            OpenTemplatePopup() && TypeInPopup("Tabular_TemplateName", "Options template") && SelectRadio("Tabular_ScopeManual")
            && PressInDialog("Tabular_TemplateSave"));
        var sections = OpenOptions("TabularView");
        SelectSection(sections, "Tabular Templates", "TabularTemplates_Remove");
        Check("Options lists it", () => WaitForFs(() => CountOf("TabularTemplates_Remove") == 1, 3));
        Check("Remove takes it off", () => PressNth("TabularTemplates_Remove", 0) && WaitForFs(() => CountOf("TabularTemplates_Remove") == 0, 3));
        Check("Save keeps that and closes Options", () =>
            PressNth("Options_Save", 0) && WaitForFs(() => WaitForId("Chrome_OptionsPanel", 1) is null, 5));
        if (WaitForId("Chrome_OptionsPanel", 1) is not null) CloseOptions();
        CheckDoes("The page's Apply Template panel lists no template", "Tabular_ApplyTemplate",
                  () => WaitForId("Tabular_ShowOnlyCompatible", 5) is not null && CountOf("Tabular_TemplateApply") == 0, 10);
        CheckDoes("Templates panel close", "Tabular_TemplatePanelClose", () => WaitForGone("Tabular_ShowOnlyCompatible"));

        // ── A file of dates: its date filter takes a day and a time ───────────
        // iso_dates.csv: Date (yyyy-MM-dd), Value, Average.
        Check("A file of dates opens as a table too", () =>
            OpenFileVia(TestSampleData.Path("tabular"), "iso_dates.csv", "ShowTabularAction", "TabularView") is not null);
        Check("The date column's funnel opens its date filter", () =>
            ToggleNth("Tabular_ColumnFilter", 0) && WaitFor(() => FindInAppWindows("Tabular_FilterFrom"), 3) is not null);
        CheckPresent("The first day's picker", "Tabular_FilterFrom");
        CheckPresent("The last day's picker", "Tabular_FilterTo");
        Check("A time of day is taken beside the first day", () => TypeInto("Tabular_FilterFromTime", "12:00:00"));
        Check("And beside the last", () => TypeInto("Tabular_FilterToTime", "23:59:59"));
        Check("Times alone, with no day, narrow nothing", () => !Exists("Tabular_ShownRows"));

        // ── A file larger than a window: counted to its end, and searched there ──
        var folder = TestTemp.CreateSubdirectory("ux-tabular-").FullName;
        File.WriteAllText(Path.Combine(folder, "large.csv"), "id,name,amount\n" + string.Join("\n",
            Enumerable.Range(0, LargeRows).Select(i => $"{i},row_{i},{i % 997}.25")));
        Check("A file of fifty thousand rows opens as a table", () =>
            OpenFileVia(folder, "large.csv", "ShowTabularAction", "TabularView") is not null);
        Check("Its rows are counted to the end, read a window at a time", () =>
            WaitForFs(() => WaitForId("Tabular_RowCount", 1)?.Name == $"rows: {LargeRows}", 20));
        Check($"'?row_{LargeRows - 1}' from the AI bar finds its last row", () =>
            AskTheAiBar($"?row_{LargeRows - 1}") && WaitForId("Tabular_SearchStatus", 20) is not null && Exists("Tabular_SearchNext"));
        CheckDoes("Clearing the search puts the chip away", "Tabular_SearchClear", () => WaitForGone("Tabular_SearchStatus"));

        // ── The tab's folder crumb ────────────────────────────────────────────
        Check("The tab's folder crumb opens that folder in the file pane", () =>
            ClickCrumb(Path.GetFileName(folder)) && FindInFileList("large.csv", 10) is not null);

        AssertJourney();
    }

    /// <summary>
    /// Clicks the crumb of the active tab's breadcrumb bar that names the folder <paramref name="name"/> — a crumb may name it by its
    /// whole path, shortened in the middle, so it is found by how its name ends.
    /// </summary>
    private bool ClickCrumb(string name)
    {
        var crumb = WaitFor(() => WaitForId("Chrome_BreadcrumbBar", 1)
            ?.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button))
            .FirstOrDefault(b => b.Name?.EndsWith(name, StringComparison.OrdinalIgnoreCase) == true), 5);
        if (crumb is null) return false;
        crumb.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>Toggles the <paramref name="index"/>th of the toggles named <paramref name="automationId"/> — a column's funnel, say.</summary>
    private bool ToggleNth(string automationId, int index)
    {
        var toggles = MainWindow.FindAllDescendants(cf => cf.ByAutomationId(automationId));
        if (index >= toggles.Length || toggles[index].Patterns.Toggle.PatternOrDefault is not { } toggle) return false;
        toggle.Toggle();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>Waits for the status bar to say the rows a filter leaves, reading <paramref name="count"/>.</summary>
    private bool ShownRowsRead(string count) =>
        WaitForFs(() => FindInAppWindows("Tabular_ShownRows")?.Name.Contains(count) == true, 5);

    /// <summary>Opens the Template This popup, which is its own window, and waits for its Save.</summary>
    private bool OpenTemplatePopup() =>
        PressNth("Tabular_TemplateThis", 0) && WaitFor(() => FindInAppWindows("Tabular_TemplateSave"), 5) is not null;
}

