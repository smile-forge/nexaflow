using System.IO;
using System.Linq;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;
using System.Collections.Generic;

namespace Nexaflow.Tests.Features.Markdown.UI;

/// <summary>
/// The one UI journey for the Markdown editor — the integration test registered at the feature's UI node.
/// It starts in a Markdown tab on a sample .md (the ActionStrip's <b>"Markdown"</b> action is proven by its conformance
/// test) and drives the interactive chrome in a single pass: the toolbar's view-mode slider swapping
/// between the two document surfaces, and the Save button's presence. Each check is soft, so one gap
/// doesn't hide the rest.
///
/// Individual controls are asserted by view-model unit tests at their own leaf nodes; this proves the
/// wiring holds end-to-end. Save is presence-only — the document is clean, so the journey never writes.
///
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("writing")]
public class MarkdownJourneyTests : UiJourneyTestBase
{
    /// <summary>The journey starts in a Markdown tab on the first markdown sample: the action that opens one is its conformance test's.</summary>
    protected override string? LaunchTabKind => "Writing";

    protected override IReadOnlyDictionary<string, string> LaunchTabParams
        => new Dictionary<string, string> { ["path"] = TestSampleData.Files("markdown").First() };
    [TestMethod]
    [CoversNode("writing-ui")]
    public void Markdown_Controls_RespondInOnePass()
    {
        var view = WaitForId("WritingView", 15);
        Assert.IsNotNull(view, "The Markdown tab did not open on the sample it was launched with.");

        // Default surface: the rendered inline editor is visible, the raw-source box is not.
        CheckPresent("Inline editor", "Writing_Editor");
        Check("Source box hidden by default", () => WaitForId("Writing_SourceBox", 1) is null);

        // A file opens read-only: Edit starts editing it and, pressed again on a clean document, stops without asking.
        CheckInvoke("Edit (starts editing)", "Writing_Edit");
        CheckInvoke("Edit (stops editing)", "Writing_Edit");

        // The view-mode slider's three stops, in the order it reads them: Rendered (0), Split (1), Source (2).
        CheckPresent("View-mode slider", "Writing_ViewMode");

        Check("Split shows both surfaces at once", () => SetViewMode(1)
            && WaitForId("Writing_SourceBox", 3) is not null
            && WaitForId("Writing_Editor", 3) is not null);

        Check("Source hands the pane to the raw-source box", () => SetViewMode(2)
            && WaitForId("Writing_SourceBox", 3) is not null
            && WaitForId("Writing_Editor", 1) is null);

        Check("Rendered hands it back to the inline editor", () => SetViewMode(0)
            && WaitForId("Writing_Editor", 3) is not null
            && WaitForId("Writing_SourceBox", 1) is null);

        // The outline: collapsed until asked for, then the document's headings in a panel at the left — or a word saying it has none.
        Check("Outline collapsed by default", () => WaitForId("Writing_Outline", 1) is null && WaitForId("Writing_OutlineEmpty", 1) is null);
        CheckDoes("Outline opens", "Writing_ToggleOutline",
                  () => WaitForId("Writing_Outline", 3) is not null || WaitForId("Writing_OutlineEmpty", 1) is not null);
        CheckDoes("Outline closes again", "Writing_ToggleOutline",
                  () => WaitForId("Writing_Outline", 1) is null && WaitForId("Writing_OutlineEmpty", 1) is null);

        // Zoom, in the footer. The label is a TextBlock that opens the presets when tapped rather than a Button,
        // so it supports no Invoke pattern — the base class falls back to a real click, which is what opens the
        // popup. The presets only exist in the UIA tree while it is open.
        CheckInvoke("Zoom label (opens the preset popup)", "Writing_ZoomLabel");
        Check("Zoom popup opens", () => WaitForId("Writing_Zoom100", 3) is not null);
        CheckPresent("Zoom 80%",  "Writing_Zoom80");
        CheckPresent("Zoom 130%", "Writing_Zoom130");

        // A preset that opens a popup and changes nothing is the failure a present-only check cannot see, so
        // require one to land. 120% is not the default, so the label has to move — and the match is exact,
        // because "contains 120" would also pass on a label still reading 1200%.
        Check("Zoom starts at 100%", () => ZoomLabelReads("Writing", "100%"));
        CheckDoes("Zoom 120% applies", "Writing_Zoom120", () => ZoomLabelReads("Writing", "120%"));

        // Restoring is its own assertion, not a click for tidiness: a chip that can only go up is broken too.
        CheckInvoke("Zoom label (reopen)", "Writing_ZoomLabel");
        CheckDoes("Zoom 100% restores the default", "Writing_Zoom100", () => ZoomLabelReads("Writing", "100%"));

        // The whole document with the workspace's Documents model. Summarise is presence-only here: what pressing it does is
        // MarkdownDocumentWorkJourneyTests', on a real model. Translate asks for the language first, and cancelling that sets
        // nothing going.
        var summarize = CheckPresent("Summarise", "Writing_Summarize");
        Check("Summarise is offered for a markdown file", () => summarize is not null && summarize.IsEnabled);
        CheckInvoke("Translate (asks for the language)", "Writing_Translate");
        Check("The language to translate into is asked for", () => WaitForId("Writing_TranslateTo", 3) is not null);
        CheckPresent("Translate it", "Writing_TranslateGo");
        CheckDoes("Cancel leaves it untranslated", "Writing_TranslateCancel", () => WaitForId("Writing_TranslateTo", 1) is null);

        // Save button — present and correctly disabled on a clean document (invoking it would prove nothing
        // and would risk a write, so assert the state instead).
        var save = CheckPresent("Save", "Writing_Save");
        Check("Save is disabled while the document is clean", () => save is not null && !save.IsEnabled);

        // Save as — offered whatever the document's state: the file picker, offering a Markdown Package or a Markdown file.
        Check("Save as opens the in-app file picker", () =>
            PressNth("Writing_SaveAs", 0) && WaitFor(() => FindInAppWindows("FileBrowser_Cancel"), 10) is not null);
        Check("The picker offers what to save it as", () => FindInAppWindows("FileBrowser_SaveType") is not null);
        Check("Cancel closes the file picker", () => PressInDialog("FileBrowser_Cancel"));

        // Print — what it opens is the printer's own dialog, the system's rather than the app's, so it is seen offered and not pressed.
        var print = CheckPresent("Print", "Writing_Print");
        Check("Print is offered whatever the document's state", () => print is not null && print.IsEnabled);

        AssertJourney();
    }

    /// <summary>Slides the view-mode slider to one of its stops. It carries no Invoke pattern - a range is
    /// driven by its value, so the stop is set the way a drag would leave it.</summary>
    private bool SetViewMode(double stop)
    {
        var slider = WaitForId("Writing_ViewMode", 5);
        if (slider is null) return false;
        try { slider.Patterns.RangeValue.Pattern.SetValue(stop); return true; }
        catch { return false; }
    }
}
