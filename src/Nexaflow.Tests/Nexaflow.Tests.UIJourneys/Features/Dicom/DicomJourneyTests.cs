using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Dicom.UI;

/// <summary>
/// One-pass UI journey for the DICOM viewer: opens the sample instance via the explicit <b>"ShowDicomAction"</b>
/// ActionStrip button, then walks the contents panel, the image on its pan/zoom surface and the toolbar — framing,
/// invert, every measurement tool, every window preset — and opens the tag drawer; then opens the three-frame sample
/// and drives its cine transport. Each check is soft, so one gap doesn't hide the rest.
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
    public void Dicom_Controls_RespondInOnePass()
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

        AssertJourney();
    }
}
