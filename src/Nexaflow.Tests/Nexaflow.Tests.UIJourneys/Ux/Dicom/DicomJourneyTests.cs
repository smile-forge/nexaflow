using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// One-pass UI journey for the DICOM viewer: opens the sample instance via the explicit <b>"ShowDicomAction"</b>
/// ActionStrip button, then walks the contents panel, the image on its pan/zoom surface and the toolbar — framing,
/// invert, every measurement tool, every window preset — and opens the tag drawer; then opens the three-frame sample
/// and drives its cine transport. Then the samples' folder is opened whole by <b>As DICOM</b> on the folder: its contents list the study's
/// images and its PDF report, and the report picked opens in its own viewer, its breadcrumb pointing back at the study's folder rather
/// than at where it was extracted. Each check is soft, so one gap doesn't hide the rest.
/// <para>
/// What the controls do to the frame — the per-frame annotations, the series scroll's clamp, the window each preset
/// sets — is asserted against the view-model in <see cref="DicomSurfaceTests"/>, and the view's own gestures in the
/// Avalonia shell's <c>DicomViewTests</c>.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("dicom")]
public class DicomJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [CoversNode("dicom-ui")]
    [JourneyCovers("node:dicom-open-actions")]
    [JourneyCovers("node:dicom-reports")]
    public void An_image_is_read_measured_and_played_and_a_study_folder_opens_with_its_report()
    {
        var view = OpenFileVia(TestSampleData.Path("dicom"), "ct.dcm", "ShowDicomAction", "DicomView");
        Assert.IsNotNull(view, "DicomView did not open via the 'As DICOM' action.");

        // Contents panel, and the image on its surface.
        CheckPresent("Content tree", "Dicom_ContentTree");
        CheckPresent("Image surface", "Dicom_Surface");
        CheckInvoke("Hide patient toggle", "Dicom_HidePatient");
        CheckInvoke("Hide patient toggle (back on)", "Dicom_HidePatient");

        // Toolbar — framing and rendering.
        CheckInvoke("Actual size", "Dicom_ActualSize");
        CheckInvoke("Fit to window", "Dicom_Fit");
        CheckInvoke("Invert", "Dicom_Invert");
        CheckInvoke("Invert (back)", "Dicom_Invert");

        // Toolbar — every measurement tool, then back to panning.
        CheckInvoke("Length tool", "Dicom_Tool_Length");
        CheckInvoke("Angle tool", "Dicom_Tool_Angle");
        CheckInvoke("Rectangle tool", "Dicom_Tool_Rect");
        CheckInvoke("Ellipse tool", "Dicom_Tool_Ellipse");
        CheckInvoke("Probe tool", "Dicom_Tool_Probe");
        CheckInvoke("Pan tool", "Dicom_Tool_Pan");
        CheckInvoke("Clear measurements", "Dicom_ClearMeasurements");

        // Toolbar — every window preset, ending on the image's own.
        CheckInvoke("Bone preset", "Dicom_Preset_Bone");
        CheckInvoke("Lung preset", "Dicom_Preset_Lung");
        CheckInvoke("Soft-tissue preset", "Dicom_Preset_Soft");
        CheckInvoke("Brain preset", "Dicom_Preset_Brain");
        CheckInvoke("Default preset", "Dicom_Preset_Default");

        // Tag drawer — closed by default, so it has to be opened before its filter exists.
        CheckInvoke("Tags drawer toggle", "Dicom_TagsToggle");
        CheckPresent("Tag filter", "Dicom_TagFilter");
        CheckInvoke("Tags drawer toggle (closed)", "Dicom_TagsToggle");

        // Cine transport — only a multi-frame image has one.
        var cine = OpenFileVia(TestSampleData.Path("dicom"), "cine.dcm", "ShowDicomAction", "DicomView");
        Assert.IsNotNull(cine, "DicomView did not open the multi-frame sample.");
        CheckPresent("Frame slider", "Dicom_FrameSlider");
        CheckInvoke("Next frame", "Dicom_NextFrame");
        CheckInvoke("Previous frame", "Dicom_PrevFrame");
        CheckInvoke("Play cine", "Dicom_CinePlay");
        CheckInvoke("Pause cine", "Dicom_CinePlay");

        // ── A study's folder, and its report ──────────────────────────────────
        var folder = TestSampleData.Path("dicom");
        Check("As DICOM on the study's folder opens it whole", () =>
            OpenFileVia(Path.GetDirectoryName(folder)!, Path.GetFileName(folder), "DicomFolderAction", "DicomView") is not null);
        Check("Its contents list the study's PDF report beside its images", () => ExpandTreeUntil("PDF report 1") is not null);
        Check("The report picked opens in the PDF viewer", () =>
            ExpandTreeUntil("PDF report 1") is { } report && Pick(report) && WaitForId("PdfView", 15) is not null);
        Check("Its breadcrumb points back at the study's folder, not where it was extracted", () =>
            WaitFor(() => WaitForId("Chrome_BreadcrumbBar", 1)?.FindFirstDescendant(cf => cf.ByName(Path.GetFileName(folder))), 5) is not null);

        AssertJourney();
    }

    /// <summary>Opens the contents tree's closed rows until one named <paramref name="name"/> shows, and returns it.</summary>
    private AutomationElement? ExpandTreeUntil(string name)
    {
        for (var pass = 0; pass < 6; pass++)
        {
            if (WaitForId("Dicom_ContentTree", 5) is not { } tree) return null;
            if (tree.FindFirstDescendant(cf => cf.ByName(name)) is { } found) return found;
            var closed = tree.FindAllDescendants(cf => cf.ByControlType(ControlType.TreeItem))
                             .Where(row => row.Patterns.ExpandCollapse.PatternOrDefault?.ExpandCollapseState.Value == ExpandCollapseState.Collapsed)
                             .ToList();
            if (closed.Count == 0) return null;
            foreach (var row in closed) row.Patterns.ExpandCollapse.Pattern.Expand();
            Wait.UntilInputIsProcessed();
        }
        return null;
    }

    /// <summary>Selects a tree row through its own pattern, or clicks it where it has none.</summary>
    private static bool Pick(AutomationElement row)
    {
        var item = row.Patterns.SelectionItem.PatternOrDefault is null
            ? row.Parent is { } parent && parent.Patterns.SelectionItem.PatternOrDefault is not null ? parent : null
            : row;
        if (item is not null) item.Patterns.SelectionItem.Pattern.Select();
        else row.Click();
        Wait.UntilInputIsProcessed();
        return true;
    }
}

