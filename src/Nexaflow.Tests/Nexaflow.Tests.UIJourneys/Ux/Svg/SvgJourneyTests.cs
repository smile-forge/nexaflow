using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// One-pass UI journey for the SVG viewer: opens the sample via the explicit <b>"ShowSvgAction"</b> ActionStrip
/// button, finds the canvas, then works the toolbar — the checkerboard toggle both ways and Reset view —
/// soft-asserting each so one gap doesn't hide the rest.
/// <para>
/// Pan and zoom are not driven here: they are gestures against a live canvas, asserted on the drawn page in
/// Tests.Shell's <c>SvgViewTests</c> and on the surface itself in <c>PanZoomSurfaceTests</c>.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("svg")]
public class SvgJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [CoversNode("svg-ui")]
    [CoversNode("svg-reset-view")]
    [JourneyCovers("node:svg-open-actions")]
    public void Svg_Controls_RespondInOnePass()
    {
        var view = OpenFileVia(TestSampleData.Path("svg"), "sample.svg", "ShowSvgAction", "SvgView");
        Assert.IsNotNull(view, "SvgView did not open via the 'As SVG' action.");

        CheckPresent("Canvas", "Svg_Canvas");
        CheckInvoke("Checkerboard off", "Svg_Checkerboard");
        CheckInvoke("Checkerboard on", "Svg_Checkerboard");
        CheckInvoke("Reset view", "Svg_ResetView");

        AssertJourney();
    }
}
