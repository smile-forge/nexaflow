using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Rtf.UI;

/// <summary>
/// One-pass UI journey for the rich-text page: opens the sample through the explicit <b>"ShowRtfAction"</b> ActionStrip
/// button, checks the drawn document is there, and works the footer — the zoom chip's presets, and Print, which is
/// present rather than pressed: pressing it asks for a printer. The page ships with the Avalonia app, so it runs with
/// NEXAFLOW_TEST_JOURNEY_APP=Shell.
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("rtf-viewer")]
public class RtfJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [CoversNode("rtf-viewer-ui")]
    public void Rtf_Document_IsDrawnInOnePass()
    {
        var view = OpenFileVia(TestSampleData.Path("rtf"), "sample.rtf", "ShowRtfAction", "RtfView");
        Assert.IsNotNull(view, "RtfView did not open via the 'As rich text' action.");

        CheckPresent("The drawn document", "Rtf_Document");

        // The zoom label is a button whose drop-down holds the presets; they only exist in the UIA tree while it is open.
        // Picking one sets the size and closes it.
        CheckInvoke("Zoom label (opens the preset list)", "Rtf_ZoomLabel");
        Check("Zoom presets open", () => WaitForId("Rtf_Zoom100", 3) is not null);
        CheckPresent("Zoom 80%", "Rtf_Zoom80");
        CheckDoes("Zoom 120% is picked, and the list closes", "Rtf_Zoom120", () => WaitForId("Rtf_Zoom100", 2) is null);
        Check("The label says the size picked", () => WaitForId("Rtf_ZoomLabel", 3)?.Name?.Contains("120") == true);

        CheckPresent("Print", "Rtf_Print");
        Check("Print is offered once the document is drawn", () => WaitForId("Rtf_Print", 3)?.IsEnabled == true);

        AssertJourney();
    }
}
