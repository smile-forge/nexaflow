using Nexaflow.IO.Common;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.ViewModels;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Model3D;

/// <summary>
/// Headless command/state logic behind the Model3D toolbar &amp; AI tools. The render-mode and inspector state and the
/// <c>set_render_mode</c> tool run without a stage. The camera tools move the page's own camera, so they are asserted here too, once a
/// model has been framed. Only the capture needs the GPU, which the view lends; here it is only checked to fail gracefully when no stage
/// is attached. Loader/mesh/material parsing and the post-load happy path live in <see cref="Model3DTests"/>; this file does not duplicate
/// them. The stage, its preview and its snapshot are drawn by the Shell's <c>Model3DViewTests</c>.
/// </summary>
[TestClass]
public class Model3DViewModelTests
{
    private static Model3DViewModel Make() => new("model.stl", VirtualFileSystem.Instance, new ModelLoaderRegistry());

    private static async Task<Model3DViewModel> TetraOnAStageAsync()
    {
        var vm = new Model3DViewModel(Path.Combine(TestSampleData.Path("model3d"), "tetra.stl"), VirtualFileSystem.Instance, new ModelLoaderRegistry());
        await vm.LoadAsync();
        Assert.IsFalse(vm.HasError, vm.ErrorMessage);
        vm.Camera.Aspect = 1.5;   // what the stage tells it once it has a shape
        return vm;
    }

    [TestMethod]
    [CoversNode("model3d-wireframe")]
    public void ShowWireframe_DefaultsSolid_AndToggles()
    {
        var vm = Make();
        Assert.IsFalse(vm.ShowWireframe, "defaults to solid shading");

        vm.ShowWireframe = true;
        Assert.IsTrue(vm.ShowWireframe);
        vm.ShowWireframe = false;
        Assert.IsFalse(vm.ShowWireframe);
    }

    [TestMethod]
    [CoversNode("model3d-wireframe")]
    public void DescribeInfo_ReflectsRenderMode()
    {
        var vm = Make();
        StringAssert.Contains(vm.DescribeInfo(), "Render mode: solid.");

        vm.ShowWireframe = true;
        StringAssert.Contains(vm.DescribeInfo(), "Render mode: wireframe.");
    }

    [TestMethod]
    [CoversNode("model3d-inspector-toggle")]
    public void ShowInspector_IsIndependentObservableState()
    {
        var vm = Make();
        Assert.IsFalse(vm.ShowInspector, "no inspector content before a model loads");

        vm.ShowInspector = true;
        Assert.IsTrue(vm.ShowInspector);
        vm.ShowInspector = false;
        Assert.IsFalse(vm.ShowInspector);
    }

    [TestMethod]
    [CoversNode("model3d-ai-context")]
    public void GetContext_GatedUntilLoaded()
    {
        var vm = Make();
        Assert.IsFalse(vm.IsContextReady, "context is gated until the model has loaded");
        StringAssert.Contains(vm.GetContext(), "still loading");
    }

    [TestMethod]
    [CoversNode("model3d-ai-act")]
    [CoversNode("model3d-wireframe")]
    public async Task SetRenderMode_Tool_TogglesAndSetsWireframe()
    {
        var vm = Make();
        var tool = Tool(vm, "set_render_mode");

        // No argument → toggles from the current (solid) state.
        await tool.InvokeAsync(new JsonObject(), default);
        Assert.IsTrue(vm.ShowWireframe);

        // Explicit false → solid.
        await tool.InvokeAsync(new JsonObject { ["wireframe"] = false }, default);
        Assert.IsFalse(vm.ShowWireframe);

        // Explicit true → wireframe.
        await tool.InvokeAsync(new JsonObject { ["wireframe"] = true }, default);
        Assert.IsTrue(vm.ShowWireframe);
    }

    [TestMethod]
    [CoversNode("model3d-ai-act")]
    public async Task CameraTools_FailGracefully_BeforeAModelIsFramed()
    {
        var vm = Make(); // nothing loaded, no stage → no opening view, no capture

        foreach (var name in new[] { "orbit_model", "roll_model", "zoom_model", "pan_model", "reset_view", "capture_viewport_image" })
        {
            var result = await Tool(vm, name).InvokeAsync(new JsonObject { ["yaw"] = 10, ["degrees"] = 10, ["factor"] = 2, ["dx"] = 0.1 }, default);
            Assert.IsFalse(result.Success, $"'{name}' should report a friendly error when no model is framed.");
        }
    }

    [TestMethod]
    [CoversNode("model3d-ai-act-orbit-model")]
    [CoversNode("model3d-ai-act-zoom-model")]
    [CoversNode("model3d-ai-act-reset-view")]
    public async Task CameraTools_MoveThePagesCamera_AndResetBringsItHome()
    {
        var vm = await TetraOnAStageAsync();
        var home = vm.Camera.Home;

        Assert.IsTrue((await Tool(vm, "orbit_model").InvokeAsync(new JsonObject { ["yaw"] = 90 }, default)).Success);
        Assert.AreNotEqual(home, vm.Camera.Pose, "the orbit moved the camera the stage looks through");
        Assert.AreEqual(home.Distance, vm.Camera.Pose.Distance, 1e-3, "around the model");

        Assert.IsTrue((await Tool(vm, "zoom_model").InvokeAsync(new JsonObject { ["factor"] = 2 }, default)).Success);
        Assert.AreEqual(home.Distance / 2, vm.Camera.Pose.Distance, 1e-3, "twice as close");

        Assert.IsTrue((await Tool(vm, "roll_model").InvokeAsync(new JsonObject { ["degrees"] = 30 }, default)).Success);
        Assert.IsTrue((await Tool(vm, "pan_model").InvokeAsync(new JsonObject { ["dx"] = 0.25 }, default)).Success);

        Assert.IsTrue((await Tool(vm, "reset_view").InvokeAsync(new JsonObject(), default)).Success);
        Assert.AreEqual(home, vm.Camera.Pose, "at once, so a capture straight after shows the opening view");
        Assert.IsFalse(vm.Camera.IsGliding);
    }

    [TestMethod]
    [CoversNode("model3d-reset")]
    public async Task ResetView_GlidesHome()
    {
        var vm = await TetraOnAStageAsync();
        vm.Camera.Orbit(45, 20);

        vm.ResetViewCommand.Execute(null);

        Assert.IsTrue(vm.Camera.IsGliding, "the toolbar's Reset view eases back rather than jumping");
    }

    [TestMethod]
    [CoversNode("model3d-ai-act-get-model-info")]
    public async Task GetModelInfo_Tool_ReportsLoadedMeshStats()
    {
        // Mesh parsing needs no stage, so a real sample loads headlessly and the tool can report exact facts instead of the empty
        // pre-load state.
        var vm = new Model3DViewModel(
            Path.Combine(TestSampleData.Path("model3d"), "tetra.stl"), VirtualFileSystem.Instance,
            new ModelLoaderRegistry());
        await vm.LoadAsync();
        Assert.IsFalse(vm.HasError, vm.ErrorMessage);

        var result = await Tool(vm, "get_model_info").InvokeAsync(new JsonObject(), default);

        Assert.IsFalse(result.IsError, "get_model_info reads the loaded model — it never fails.");
        Assert.IsTrue(result.Success);
        StringAssert.Contains(result.ModelText, "tetra.stl", "reports the model name");
        StringAssert.Contains(result.ModelText, "Triangles: 4", "reports the real tetrahedron facet count");
    }

    private static IClientTool Tool(Model3DViewModel vm, string name) =>
        vm.GetClientTools().Single(t => t.Name == name);
}
