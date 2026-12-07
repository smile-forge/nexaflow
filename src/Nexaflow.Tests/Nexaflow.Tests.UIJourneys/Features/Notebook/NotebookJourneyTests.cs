using System.Linq;
using FlaUI.Core.Input;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Notebook;

/// <summary>
/// One-pass UI journey for the Notebook viewer: opens the sample <c>.ipynb</c> through the explicit <b>"ShowNotebookAction"</b> ActionStrip
/// button, then checks what the page shows and does — the cells with the outputs stored with them, the outline whose line brings its cell to
/// the top, the zoom chip and its presets, and a <c>?</c> search from the AI bar with its chip's stepping and clearing — soft-asserting each so
/// a single gap doesn't hide the rest. The notebook is read-only, so nothing here writes the sample. The page ships with the Avalonia app, so
/// it runs with NEXAFLOW_TEST_JOURNEY_APP=Shell.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[TestCategory("UI")]
[CoversNode("notebook")]
public class NotebookJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [CoversNode("notebook-ui")]
    public void Notebook_Controls_RespondInOnePass()
    {
        var view = OpenFileVia(TestSampleData.Path("notebook"), "notebook.ipynb", "ShowNotebookAction", "NotebookView");
        Assert.IsNotNull(view, "notebook.ipynb did not open in NotebookView via the 'As Notebook' action.");
        Assert.IsFalse(App.HasExited, "App crashed opening the notebook.");

        // The cells, and what a run left with them: the sample's third code cell printed a line.
        CheckPresent("Cell list", "Notebook_Cells");
        CheckPresent("Cell scroller", "Notebook_Scroller");
        CheckPresent("A code cell's outputs", "Notebook_Outputs", 10);
        // Printed text is on the text surface, which says what it shows through its Value pattern.
        Check("What a cell printed is shown beneath it", () =>
            WaitForId("Notebook_Cells", 3)?.FindAllDescendants()
                .Any(element => element.Patterns.Value.PatternOrDefault?.Value.ValueOrDefault == "total area: 63.62") == true);

        // The outline: a line goes to its cell. The sample's last declaration is in its second code cell, below the first; going there
        // moves the page down — where the page is long enough to move at all.
        CheckPresent("Outline", "Notebook_Outline");
        Check("An outline line brings its cell to the top", () =>
        {
            var lines = WaitForId("Notebook_Outline", 3)?.FindAllChildren();
            if (lines is not { Length: > 0 }) return false;
            lines[^1].Click();
            Wait.UntilInputIsProcessed();
            System.Threading.Thread.Sleep(300);

            var scroll = WaitForId("Notebook_Scroller", 3)?.Patterns.Scroll.PatternOrDefault;
            return scroll is not null && (!scroll.VerticallyScrollable.Value || scroll.VerticalScrollPercent.Value > 0);
        });

        // Zoom: the label drops the presets; one is picked and has to land, then 100% is put back.
        CheckInvoke("Zoom label (opens the preset popup)", "Notebook_ZoomLabel");
        Check("Zoom popup opens", () => WaitForId("Notebook_Zoom100", 3) is not null);
        CheckPresent("Zoom 80%", "Notebook_Zoom80");
        Check("Zoom starts at 100%", () => ZoomLabelReads("Notebook", "100%"));
        CheckDoes("Zoom 120% applies", "Notebook_Zoom120", () => ZoomLabelReads("Notebook", "120%"));
        CheckInvoke("Zoom label (reopen)", "Notebook_ZoomLabel");
        CheckDoes("Zoom 100% restores the default", "Notebook_Zoom100", () => ZoomLabelReads("Notebook", "100%"));

        // "?" searches the page from the AI bar: the class is named in a code cell and in the outline's source, so the search finds a
        // cell and the chip steps and clears.
        Check("'?Circle' searches the notebook", () => AskTheAiBar("?Circle"));
        Check("The search chip shows what it found", () => WaitForId("Notebook_SearchStatus", 5) is not null);
        CheckPresent("Match count", "Notebook_SearchMatchCount");
        CheckInvoke("Next match", "Notebook_SearchNext");
        CheckInvoke("Previous match", "Notebook_SearchPrevious");
        CheckDoes("Clearing ends the search", "Notebook_SearchClear", () => WaitForId("Notebook_SearchStatus", 2) is null);

        Assert.IsFalse(App.HasExited, "App crashed in the notebook journey.");
        AssertJourney();
    }
}
