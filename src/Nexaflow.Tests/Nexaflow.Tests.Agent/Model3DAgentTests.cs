using System.Text.Json.Nodes;

using Nexaflow.Features.Model3D.Controls;
using Nexaflow.Features.Model3D.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the 3D viewer, on <c>model3d/cube.stl</c> of the shared samples: what the model is told of the model on show, and that
/// each tool turns the camera or the render mode the page draws with.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("model3d-ai-act")]
public class Model3DAgentTests
{
    private static Model3DViewModel ModelOf(OpenedPage page) => (Model3DViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:Model3D")]
    [CoversNode("model3d-ai-context")]
    public void TheModelIsToldWhatIsOnShow() => AgentTest.OnUi(PageSamples.Model3D(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A cube."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "\"cube.stl\"");
        StringAssert.Contains(told, "12 triangles");
        StringAssert.Contains(told, ModelOf(page).DimensionsText);
    });

    [TestMethod]
    [AgentCovers("tool:Model3D/get_model_info")]
    [CoversNode("model3d-ai-act-get-model-info")]
    public void GetModelInfo_GivesTheCountsTheFooterShows() => AgentTest.OnUi(PageSamples.Model3D(), async page =>
    {
        var run = await page.CalledAsync("get_model_info");

        run.AssertCalledOnce("get_model_info");
        StringAssert.Contains(run.AnswerToStep(0), $"Triangles: {ModelOf(page).TriangleCount:N0}, vertices: {ModelOf(page).VertexCount:N0}");
        StringAssert.Contains(run.AnswerToStep(0), ModelOf(page).DimensionsText);
        StringAssert.Contains(run.AnswerToStep(0), "Render mode: solid");
    });

    [TestMethod]
    [AgentCovers("tool:Model3D/orbit_model")]
    [AgentCovers("tool:Model3D/roll_model")]
    [AgentCovers("tool:Model3D/zoom_model")]
    [AgentCovers("tool:Model3D/pan_model")]
    [AgentCovers("tool:Model3D/reset_view")]
    [CoversNode("model3d-ai-act-orbit-model")]
    [CoversNode("model3d-ai-act-roll-model")]
    [CoversNode("model3d-ai-act-zoom-model")]
    [CoversNode("model3d-ai-act-pan-model")]
    [CoversNode("model3d-ai-act-reset-view")]
    public void TheCameraTools_MoveTheCameraThePageDrawsWith_AndResetBringsItHome() => AgentTest.OnUi(PageSamples.Model3D(), async page =>
    {
        var camera = ModelOf(page).Camera;
        var home = camera.Home;

        foreach (var (tool, arguments, said) in new (string, JsonObject, string)[]
        {
            ("orbit_model", new JsonObject { ["yaw"] = 90 }, "Orbited the model (yaw 90°"),
            ("roll_model", new JsonObject { ["degrees"] = 45 }, "Rolled the view 45° clockwise"),
            ("zoom_model", new JsonObject { ["factor"] = 2 }, "Zoomed by ×2"),
            ("pan_model", new JsonObject { ["dx"] = 0.25 }, "Panned the camera (dx 0.25"),
        })
        {
            var before = camera.Pose;

            var run = await page.CalledAsync(tool, arguments);

            run.AssertCalledOnce(tool);
            StringAssert.Contains(run.AnswerToStep(0), said);
            Assert.AreNotEqual(before, camera.Pose, $"{tool} moves the camera");
        }

        var reset = await page.CalledAsync("reset_view");

        reset.AssertCalledOnce("reset_view");
        Assert.AreEqual(home, camera.Pose);
        StringAssert.Contains((await page.CalledAsync("zoom_model", new JsonObject { ["factor"] = 0 })).AnswerToStep(0), "positive 'factor'");
        Assert.AreEqual(home, camera.Pose);
    });

    [TestMethod]
    [AgentCovers("tool:Model3D/set_render_mode")]
    [CoversNode("model3d-ai-act-set-render-mode")]
    public void SetRenderMode_DrawsAsWireframe_AndTheModelIsToldSo() => AgentTest.OnUi(PageSamples.Model3D(), async page =>
    {
        var run = await page.CalledAsync("set_render_mode", new JsonObject { ["wireframe"] = true });

        run.AssertCalledOnce("set_render_mode");
        Assert.IsTrue(ModelOf(page).ShowWireframe);
        StringAssert.Contains(page.Context, "as wireframe");
    });

    [TestMethod]
    [AgentCovers("tool:Model3D/capture_viewport_image")]
    [CoversNode("model3d-ai-act-capture-viewport-image")]
    public void CaptureViewportImage_HandsAModelThatSeesWhatTheStageDraws() => AgentTest.OnUi(PageSamples.Model3D(), async page =>
    {
        (await page.CalledAsync("capture_viewport_image")).AssertNotOffered("capture_viewport_image");   // it cannot see pictures

        // The stage is drawn by the GPU, which a headless window has none of: the picture it lends is stood in for.
        Assert.IsNotNull(ModelOf(page).CaptureViewportPngAsync, "the view lends the page its stage");
        ModelOf(page).CaptureViewportPngAsync = _ => Task.FromResult<byte[]?>([0x89, 0x50, 0x4E, 0x47]);

        var run = await page.CalledAsync("capture_viewport_image", seesPictures: true);

        run.AssertCalledOnce("capture_viewport_image");
        StringAssert.Contains(run.AnswerToStep(0), "A screenshot of the current 3D viewport");
        Assert.IsTrue(run.Model.Conversations[1].Any(message => message.Attachments is { Count: > 0 }), "the picture rides the turn after the call");
    });

    // ── The same as the user ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Model3D/Model3D_Wireframe")]
    [CoversNode("model3d-ai-act-set-render-mode")]
    public void SetRenderMode_LeavesThePageAsTheWireframeToggleDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Model3D());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Model3D());

        byHand.Named<Avalonia.Controls.Primitives.ToggleButton>("Model3D_Wireframe").IsChecked = true;
        byHand.Settle();
        await byAgent.CalledAsync("set_render_mode", new JsonObject { ["wireframe"] = true });

        Assert.IsTrue(ModelOf(byHand).ShowWireframe);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Model3D/view_from")]
    [AgentCovers("action:Model3D/Model3D_ViewCube")]
    [CoversNode("model3d-ai-act-view-from")]
    public void ViewFrom_LooksAtTheModelFromTheFaceTheCubeIsClickedOn() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Model3D());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Model3D());

        foreach (var side in new[] { "front", "back", "left", "right", "top", "bottom" })
        {
            // a click on a cube's face glides the camera to that side; the glide ends where the tool lands at once
            var (direction, up) = ViewCube.LookAt($"Model3D.ViewCube.{char.ToUpperInvariant(side[0])}{side[1..]}");
            ModelOf(byHand).Camera.GlideToSide(direction, up);
            await byHand.SettleUntilAsync(() => !ModelOf(byHand).Camera.Advance(), "the glide ends");

            var run = await byAgent.CalledAsync("view_from", new JsonObject { ["side"] = side });

            run.AssertCalledOnce("view_from");
            Assert.AreEqual(ModelOf(byHand).Camera.Pose, ModelOf(byAgent).Camera.Pose, $"the {side} face");
        }

        StringAssert.Contains((await byAgent.CalledAsync("view_from", new JsonObject { ["side"] = "inside" })).AnswerToStep(0), "front, back, left, right, top or bottom");
    });

    [TestMethod]
    [AgentCovers("action:Model3D/Model3D_ResetView")]
    [CoversNode("model3d-ai-act-reset-view")]
    public void ResetView_LeavesTheCameraAsTheButtonDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Model3D());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Model3D());
        ModelOf(byHand).Camera.Orbit(90, 20);
        ModelOf(byAgent).Camera.Orbit(90, 20);

        byHand.Press("Model3D_ResetView");   // the button glides home
                await byHand.SettleUntilAsync(() => !ModelOf(byHand).Camera.Advance(), "the glide ends");
        await byAgent.CalledAsync("reset_view");

        Assert.AreEqual(ModelOf(byHand).Camera.Home, ModelOf(byHand).Camera.Pose);
        Assert.AreEqual(ModelOf(byHand).Camera.Pose, ModelOf(byAgent).Camera.Pose);
    });
}
