using System.IO;
using System.Numerics;
using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Model3D.Controls;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.ViewModels;
using Nexaflow.Features.Model3D.Viewing;
using Nexaflow.Features.Model3D.Views;
using Nexaflow.IO.Common;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Previews;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;
using Nexaflow.Session;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The 3D model page as the Avalonia shell draws it, on the shell's own application and themes. Every control its journey names carries
/// its AutomationId. The toolbar's switches and Reset view drive the page. A drag on the stage turns the model, Shift-drag slides it and
/// the wheel zooms toward the pointer. The view cube looks at the side clicked. Ctrl with + − 0 zoom and go home. The footer says what the
/// file holds, and the inspector lists it. A file that cannot be read says why in place of the model, and so does a display with no GPU
/// (the headless one). The context preview reminds of the model by its snapshot.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("model3d-ui")]
public class Model3DViewTests
{
    /// <summary>A clock the test steps by hand, so a glide lands when the test says.</summary>
    private sealed class SteppedClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 900, Height = 600, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Waits on the real file read, off the UI thread, by the clock — turning the dispatcher between looks.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var waited = 0; waited < 200 && !done(); waited++)
        {
            await Task.Delay(30);
            Settle(window);
        }
        Assert.IsTrue(done(), because);
    }

    private static async Task<(Model3DViewModel Page, Model3DView View, Window Window, SteppedClock Clock)> OpenAsync(string name = "triangle.gltf")
    {
        var clock = new SteppedClock();
        var page = new Model3DViewModel(TestSampleData.Path("model3d", name), VirtualFileSystem.Instance, new ModelLoaderRegistry(), clock);
        var view = new Model3DView(page);
        var window = Show(view);
        await Until(window, () => page.IsLoaded, "the file is read once the page is shown");
        Settle(window);
        return (page, view, window, clock);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static List<string> VisibleTexts(Control root) =>
        root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();

    private static void Press(ToggleButton toggle) => ((IToggleProvider)ControlAutomationPeer.CreatePeerForElement(toggle)).Toggle();

    private static void Invoke(Button button) => ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(button)).Invoke();

    /// <summary>Where on the window a point of a control is, as a fraction of its width and height.</summary>
    private static Point OnWindow(Control control, Window window, double x, double y) =>
        control.TranslatePoint(new Point(control.Bounds.Width * x, control.Bounds.Height * y), window)!.Value;

    /// <summary>A PNG of the given size, as the stage hands one over.</summary>
    private static byte[] Png(int width, int height)
    {
        using var bitmap = new WriteableBitmap(new PixelSize(width, height), new Avalonia.Vector(96, 96), PixelFormats.Rgba8888, AlphaFormat.Opaque);
        using var stream = new MemoryStream();
        bitmap.Save(stream);
        return stream.ToArray();
    }

    [TestMethod]
    public void TheViews_DrawThePageAndItsPreview()
    {
        CollectionAssert.Contains(typeof(Model3DView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(Model3DViewModel));
        Assert.AreEqual(typeof(PagePreview<Model3DViewModel>), typeof(Model3DContextPreview).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the shell finds the preview's view by the model the page hands it");
    }

    [TestMethod]
    [CoversNode("model3d-toolbar")]
    public void Opening_DrawsEveryIdTheJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();

        var ids = Ids(view);
        foreach (var id in new[] { "Model3DView", "Model3D_Wireframe", "Model3D_ResetView", "Model3D_InspectorToggle", "Model3D_Stage", "Model3D_ViewCube" })
            Assert.IsTrue(ids.Contains(id), $"{id} is drawn");
        Assert.IsTrue(page.Camera.HasHome, "the stage told the camera its shape, so the model is framed");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-wireframe")]
    [CoversNode("model3d-inspector-toggle")]
    public void TheToolbarSwitches_DriveThePage() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();
        var stage = view.GetVisualDescendants().OfType<StageViewport>().Single();

        Press(Named<ToggleButton>(view, "Model3D_Wireframe"));
        Settle(window);
        Assert.IsTrue(page.ShowWireframe);
        Assert.IsTrue(stage.ShowWireframe, "the stage draws edges only");

        Assert.IsTrue(page.ShowInspector, "a model with a material opens with its inspector");
        Press(Named<ToggleButton>(view, "Model3D_InspectorToggle"));
        Settle(window);
        Assert.IsFalse(page.ShowInspector);
        CollectionAssert.DoesNotContain(VisibleTexts(view), "Red", "the inspector and its materials are hidden");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-navigate")]
    public void DraggingOnTheStage_TurnsTheModel_AndShiftDragSlidesIt() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();
        var stage = Named<StageViewport>(view, "Model3D_Stage");
        var home = page.Camera.Pose;

        window.MouseDown(OnWindow(stage, window, 0.4, 0.5), MouseButton.Left);
        window.MouseMove(OnWindow(stage, window, 0.5, 0.5), RawInputModifiers.LeftMouseButton);
        window.MouseUp(OnWindow(stage, window, 0.5, 0.5), MouseButton.Left);
        Settle(window);

        var turned = page.Camera.Pose;
        Assert.AreNotEqual(home, turned, "a drag turns the model");
        Assert.AreEqual(home.Distance, turned.Distance, 1e-3, "on its turntable, neither nearer nor further");
        Assert.IsTrue(Vector3.Distance(home.Target, turned.Target) < 1e-3, "about the point it looks at");

        window.MouseDown(OnWindow(stage, window, 0.4, 0.5), MouseButton.Left, RawInputModifiers.Shift);
        window.MouseMove(OnWindow(stage, window, 0.5, 0.5), RawInputModifiers.LeftMouseButton | RawInputModifiers.Shift);
        window.MouseUp(OnWindow(stage, window, 0.5, 0.5), MouseButton.Left, RawInputModifiers.Shift);
        Settle(window);

        Assert.IsTrue(Vector3.Distance(turned.Target, page.Camera.Pose.Target) > 1e-3, "Shift-drag slides the model");
        Assert.AreEqual(Vector3.Normalize(turned.LookDirection), Vector3.Normalize(page.Camera.Pose.LookDirection), "without turning it");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-navigate")]
    public void TheWheel_ZoomsTowardThePointer() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();
        var stage = Named<StageViewport>(view, "Model3D_Stage");
        var home = page.Camera.Pose;

        window.MouseWheel(OnWindow(stage, window, 0.5, 0.5), new Avalonia.Vector(0, 2));
        Settle(window);

        Assert.IsTrue(page.Camera.Pose.Distance < home.Distance, "a notch forward comes closer");
        Assert.IsTrue(Vector3.Distance(home.Target, page.Camera.Pose.Target) < 1e-3, "toward the middle when the pointer is there");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-view-cube")]
    public void ClickingAFaceOfTheViewCube_LooksAtTheModelFromThatSide() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, clock) = await OpenAsync();
        var cube = Named<ViewCube>(view, "Model3D_ViewCube");

        // From the opening view the face nearest the viewer sits in the cube's middle: the top (the camera looks down on the model).
        window.MouseDown(OnWindow(cube, window, 0.5, 0.5), MouseButton.Left);
        window.MouseUp(OnWindow(cube, window, 0.5, 0.5), MouseButton.Left);
        Settle(window);
        Assert.IsTrue(page.Camera.IsGliding, "the camera glides round");

        clock.Advance(StageCamera.GlideTime);
        page.Camera.Advance();
        var (direction, _) = ViewCube.LookAt("Model3D.ViewCube.Top");
        Assert.IsTrue(Vector3.Dot(Vector3.Normalize(page.Camera.Pose.LookDirection), direction) > 0.999f, "and looks straight down on the top");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void ASceneWithItsOwnCamera_OpensFromIt() => HeadlessShell.RunAsync(async () =>
    {
        var (page, _, window, _) = await OpenAsync("scene.gltf");

        Assert.IsTrue(page.Camera.HasHome);
        Assert.AreEqual(new Vector3(1.25f, -4f, 0.5f), page.Camera.Home.Position, "where the file's camera stands");
        Assert.IsTrue(Vector3.Dot(Vector3.Normalize(page.Camera.Home.LookDirection), Vector3.UnitY) > 0.9999f, "looking the way it looks");
        CollectionAssert.DoesNotContain(page.UnsupportedElements.ToList(), "1 camera(s)", "so it is not listed as left out");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-textures")]
    public void AMeshesPicture_IsDecodedForTheGpu_AsRgbaTopRowFirst()
    {
        var mesh = new GltfModelLoader().Load(TestSampleData.Path("model3d", "scene.gltf"), CategoricalPalette.Fallback)
                                        .Scene.Meshes.Single(m => m.Texture is not null);

        var picture = TexturePictures.Decode(mesh.Texture!);

        Assert.IsNotNull(picture, "a PNG the codec reads");
        Assert.AreEqual((8, 8), (picture!.Width, picture.Height));
        byte[] At(int x, int y) => picture.Rgba.AsSpan(((y * 8) + x) * 4, 4).ToArray();
        CollectionAssert.AreEqual(new byte[] { 230, 120, 40, 255 }, At(0, 0), "orange at the top-left, red first: the GPU takes RGBA");
        CollectionAssert.AreEqual(new byte[] { 40, 90, 200, 255 }, At(4, 0), "blue beside it");
        CollectionAssert.AreEqual(new byte[] { 40, 90, 200, 255 }, At(0, 4), "and below it");
    }

    [TestMethod]
    [CoversNode("model3d-reset")]
    public void ResetView_AndCtrlZero_GlideHome_AndCtrlPlusZooms() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, clock) = await OpenAsync();
        var home = page.Camera.Home;

        page.Camera.Orbit(60, 15);
        Invoke(Named<Button>(view, "Model3D_ResetView"));
        clock.Advance(StageCamera.GlideTime);
        page.Camera.Advance();
        Assert.AreEqual(home, page.Camera.Pose, "Reset view lands on the opening view");

        Assert.IsTrue(view.ProcessKey(ConsoleKey.OemPlus, KeyModifiers.Control));
        Assert.IsTrue(page.Camera.Pose.Distance < home.Distance, "Ctrl and + zoom in");

        Assert.IsTrue(view.ProcessKey(ConsoleKey.D0, KeyModifiers.Control));
        clock.Advance(StageCamera.GlideTime);
        page.Camera.Advance();
        Assert.AreEqual(home, page.Camera.Pose, "Ctrl+0 glides home");
        Assert.IsFalse(view.CanProcessKey(ConsoleKey.D0, KeyModifiers.None), "a plain key is left to whatever has focus");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-stats-footer")]
    [CoversNode("model3d-materials")]
    public void TheFooterAndInspector_SayWhatTheFileHolds() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();

        var shown = VisibleTexts(view);
        foreach (var said in new[] { "glTF", page.TrianglesText, page.VerticesText, page.MeshesText, page.DimensionsText, page.FileSizeText })
            CollectionAssert.Contains(shown, said, $"the footer says {said}");
        CollectionAssert.Contains(shown, "Red", "the inspector names the material");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-error-overlay")]
    public void AFileThatCannotBeRead_SaysWhy_InPlaceOfTheModel() => HeadlessShell.RunAsync(async () =>
    {
        var path = TestTemp.CreateFile(".unknownformat");
        var page = new Model3DViewModel(path, VirtualFileSystem.Instance, new ModelLoaderRegistry());
        var view = new Model3DView(page);
        var window = Show(view);
        await Until(window, () => page.IsLoaded, "the file is read once the page is shown");

        CollectionAssert.Contains(VisibleTexts(view), page.ErrorMessage, "why the file shows nothing");
        StringAssert.Contains(page.ErrorMessage, ".unknownformat");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-viewport")]
    public void ADisplayWithNoGpu_SaysSo_AndTheFooterStillDescribesTheModel() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();
        var stage = Named<StageViewport>(view, "Model3D_Stage");
        await Until(window, () => stage.CannotDraw, "the headless compositor has no GPU to share");

        var shown = VisibleTexts(view);
        CollectionAssert.Contains(shown, Nexaflow.Localization.Str.Get("Model3D.Error.NoGpu"), "the stage says why it is empty");
        CollectionAssert.Contains(shown, page.TrianglesText, "and the footer still describes the file");
        Assert.IsNull(await stage.CaptureAsync(default), "with nothing drawn there is no picture to hand the assistant");
        window.Close();
    });

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("model3d-ai-preview")]
    public void TheFramedModel_IsPictured_SmallEnoughForThePanel() => HeadlessShell.RunAsync(async () =>
    {
        var page = new Model3DViewModel(TestSampleData.Path("model3d", "tetra.stl"), VirtualFileSystem.Instance, new ModelLoaderRegistry());
        await page.LoadAsync();
        var captures = 0;
        page.CaptureViewportPngAsync = _ => { captures++; return Task.FromResult<byte[]?>(Png(1200, 800)); };

        await page.TakeSnapshotAsync(default);

        Assert.AreEqual(1, captures);
        Assert.AreEqual(PageSnapshot.MaxEdge, page.Snapshot!.PixelSize.Width, "the full-size capture is not kept");
        Assert.AreEqual(320, page.Snapshot.PixelSize.Height, "its shape is");
    });

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("model3d-ai-preview")]
    public void WithNothingLoaded_NothingIsPictured() => HeadlessShell.RunAsync(async () =>
    {
        var page = new Model3DViewModel("model.stl", VirtualFileSystem.Instance, new ModelLoaderRegistry());
        var captures = 0;
        page.CaptureViewportPngAsync = _ => { captures++; return Task.FromResult<byte[]?>(Png(64, 48)); };

        await page.TakeSnapshotAsync(default);

        Assert.AreEqual(0, captures, "an empty stage reminds no one of anything");
        Assert.IsNull(page.Snapshot);
    });

    [TestMethod]
    [CoversNode("model3d-ai-preview")]
    public void ThePreview_RemindsOfTheModel_AndIsFreshEachTime() => HeadlessShell.RunAsync(async () =>
    {
        var page = new Model3DViewModel(TestSampleData.Path("model3d", "tetra.stl"), VirtualFileSystem.Instance, new ModelLoaderRegistry());
        await page.LoadAsync();

        var first  = new Model3DContextPreview((PagePreview<Model3DViewModel>)page.CreateContextPreview());
        var second = new Model3DContextPreview((PagePreview<Model3DViewModel>)page.CreateContextPreview());
        Assert.AreNotSame(first, second, "a fresh control per selection; the last one was discarded");
        Assert.AreSame(page, first.DataContext, "the preview binds to the page's own snapshot");

        var window = Show(first);
        var shown = VisibleTexts(first);
        CollectionAssert.Contains(shown, page.FormatName, "the model's format");
        CollectionAssert.DoesNotContain(shown, "tetra.stl", "the panel's header names the file");
        CollectionAssert.Contains(shown, "🧊", "with no picture taken yet, the placeholder holds its place");

        page.CaptureViewportPngAsync = _ => Task.FromResult<byte[]?>(Png(64, 48));
        await page.TakeSnapshotAsync(default);
        Settle(window);
        Assert.AreSame(page.Snapshot, first.GetVisualDescendants().OfType<Image>().Single().Source, "the picture of the model is shown");
        CollectionAssert.DoesNotContain(VisibleTexts(first), "🧊", "in place of the placeholder");
        window.Close();
    });

    [TestMethod]
    [CoversNode("model3d-viewport")]
    public void ClosingThePage_StopsLendingTheStage() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window, _) = await OpenAsync();
        Assert.IsNotNull(page.CaptureViewportPngAsync, "the open page borrows the stage's picture");

        window.Close();
        view.Dispose();

        Assert.IsNull(page.CaptureViewportPngAsync, "a closed page cannot be pictured");
    });
}
