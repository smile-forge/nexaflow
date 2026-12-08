using System.IO;
using System.Linq;
using FlaUI.Core.Input;
using FlaUI.Core.Tools;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Model3D.UI;

/// <summary>
/// One-pass UI journey for the 3D model viewer: opens a sample model via the explicit <b>"ShowModel3DAction"</b> ActionStrip button (not a
/// default-mapping double-click), finds the stage and its view cube, turns the model with a real drag on the stage and clicks the view
/// cube, then exercises the toolbar — wireframe toggle, reset-view button and the inspector toggle — soft-asserting each so a single gap
/// doesn't hide the rest. The <c>triangle.gltf</c> fixture carries a named material, so the inspector toggle (visible only when there's
/// inspector content) is reliably present.
/// <para>
/// What a drag or a click on the cube does to the camera is asserted on the drawn page in Tests.Shell's <c>Model3DViewTests</c>; here
/// they are driven through the real pointer, on a real GPU stage, and the page must still be there and answering after them.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("model3d")]
public class Model3DJourneyTests : UiJourneyTestBase
{
    [TestMethod]
    [CoversNode("model3d-ui")]
    [CoversNode("model3d-reset")]
    [CoversNode("model3d-navigate")]
    [CoversNode("model3d-view-cube")]
    public void Model3D_Controls_RespondInOnePass()
    {
        // A model with a material so the inspector toggle is present (the STL/OBJ tetras have none).
        var file = TestSampleData.Files("model3d")
                                 .Select(Path.GetFileName)
                                 .First(f => f!.EndsWith(".gltf", System.StringComparison.OrdinalIgnoreCase));

        var view = OpenFileVia(TestSampleData.Path("model3d"), file!, "ShowModel3DAction", "Model3DView");
        Assert.IsNotNull(view, "Model3DView did not open via the 'As 3D Model' action.");

        // The stage: a real drag turns the model on it.
        if (CheckPresent("Stage", "Model3D_Stage") is { } stage)
            Check("Dragging the stage turns the model", () =>
            {
                var middle = stage.BoundingRectangle.Center();
                Mouse.Drag(middle, new System.Drawing.Point(middle.X + 120, middle.Y + 40), MouseButton.Left);
                Wait.UntilInputIsProcessed();
                return FindInAppWindows("Model3DView") is not null;
            });

        // The view cube: a click on its middle face glides round to that side.
        if (CheckPresent("View cube", "Model3D_ViewCube") is { } cube)
            Check("Clicking the view cube looks from that side", () =>
            {
                Mouse.MoveTo(cube.BoundingRectangle.Center());
                Mouse.Click(MouseButton.Left);
                Wait.UntilInputIsProcessed();
                return FindInAppWindows("Model3DView") is not null;
            });

        // Toolbar — render mode + framing.
        CheckInvoke("Wireframe toggle", "Model3D_Wireframe");
        CheckInvoke("Wireframe toggle (back to solid)", "Model3D_Wireframe");
        CheckInvoke("Reset view", "Model3D_ResetView");

        // Inspector drawer (present because the glTF fixture declares a material).
        CheckInvoke("Inspector toggle", "Model3D_InspectorToggle");

        AssertJourney();
    }
}
