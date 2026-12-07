using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Dicom.Models;
using Nexaflow.Features.Dicom.ViewModels;
using Nexaflow.Features.Dicom.Views;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

using NSubstitute;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The DICOM viewer as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries
/// its AutomationId, a new image is fitted to the stage on the pan/zoom surface, a press with a measuring tool armed places points rather
/// than panning and the shape is drawn over the image, a right-drag sets the window by hand, the keyboard steps frames and lets go of a
/// shape half drawn, the drawer closes and opens at the width it was dragged to, and closing the page lets go of its frame.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("dicom-ui")]
public class DicomViewTests
{
    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1400, Height = 800, Content = view };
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

    /// <summary>Waits on real file reads and frames drawn off the UI thread, by the clock — turning the dispatcher between looks.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var waited = 0; waited < 100 && !done(); waited++)
        {
            await Task.Delay(30);
            Settle(window);
        }
        Assert.IsTrue(done(), because);
    }

    /// <summary>The page over a sample, shown, with its first frame drawn and fitted.</summary>
    private static async Task<(DicomViewModel Page, DicomView View, Window Window)> OpenAsync(string sample = "ct.dcm")
    {
        var path = TestSampleData.Path("dicom", sample);
        var page = new DicomViewModel([path], Substitute.For<IShellServices>(), VirtualFileSystem.Instance,
                                      new Dictionary<string, string> { ["path"] = path });
        var view = new DicomView(page);
        var window = Show(view);
        await Until(window, () => !page.IsLoading && page.CurrentBitmap is not null, "the study opens and its first frame is drawn");
        Settle(window);
        return (page, view, window);
    }

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => AutomationProperties.GetAutomationId(c) == automationId);

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    /// <summary>A toggle pressed as UI Automation presses it — what a click and a journey both do.</summary>
    private static void Press(ToggleButton toggle) => ((IToggleProvider)ControlAutomationPeer.CreatePeerForElement(toggle)).Toggle();

    /// <summary>A point of the image, in pixels, where the window shows it.</summary>
    private static Point OnWindow(PanZoomSurface surface, Window window, double x, double y)
    {
        var view = surface.View;
        return surface.TranslatePoint(new Point(x * view.Scale + view.X, y * view.Scale + view.Y), window)!.Value;
    }

    [TestMethod]
    public void TheView_DrawsThePage() =>
        CollectionAssert.Contains(typeof(DicomView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(DicomViewModel));

    [TestMethod]
    [CoversNode("dicom-zoom-pan")]
    [CoversNode("dicom-zoom-buttons")]
    public void Opening_DrawsEveryIdTheJourneyNames_AndFitsTheImageToTheStage() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync();

        var ids = Ids(view);
        foreach (var id in new[] { "DicomView", "Dicom_ContentTree", "Dicom_HidePatient", "Dicom_Surface", "Dicom_Fit", "Dicom_ActualSize",
                                   "Dicom_Invert", "Dicom_Tool_Pan", "Dicom_Tool_Length", "Dicom_Tool_Angle", "Dicom_Tool_Rect",
                                   "Dicom_Tool_Ellipse", "Dicom_Tool_Probe", "Dicom_ClearMeasurements", "Dicom_Preset_Default",
                                   "Dicom_Preset_Bone", "Dicom_Preset_Lung", "Dicom_Preset_Soft", "Dicom_Preset_Brain", "Dicom_TagsToggle" })
            Assert.IsTrue(ids.Contains(id), $"{id} is drawn");
        Assert.IsFalse(ids.Contains("Dicom_FrameSlider"), "a single frame has no cine transport");

        var surface = Named<PanZoomSurface>(view, "Dicom_Surface");
        Assert.AreEqual(4, surface.Extent!.Value.Width, "the surface is reckoned against the image's own pixels");
        Assert.IsTrue(surface.View.Scale > 10, $"a 4×4 image is blown up to fill the stage, not left at 4 pixels ({surface.View.Scale})");

        Named<Button>(view, "Dicom_ActualSize").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.AreEqual(100, surface.ZoomPercent, 1e-6, "1:1 is the image's own pixels");
        window.Close();
    });

    [TestMethod]
    [CoversNode("dicom-measurements")]
    public void APressWithAToolArmed_PlacesPointsRatherThanPanning_AndTheShapeIsDrawn() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var surface = Named<PanZoomSurface>(view, "Dicom_Surface");
        var overlay = view.GetVisualDescendants().OfType<MeasurementOverlay>().Single();
        var before = surface.View;

        page.SetToolCommand.Execute("Length");
        Settle(window);
        Assert.IsTrue(surface.Classes.Contains("measuring"), "the pointer says a press will measure");

        var from = OnWindow(surface, window, 0.5, 0.5);
        window.MouseDown(from, MouseButton.Left);
        window.MouseMove(OnWindow(surface, window, 2.5, 0.5), RawInputModifiers.LeftMouseButton);
        window.MouseUp(OnWindow(surface, window, 2.5, 0.5), MouseButton.Left);
        Settle(window);
        Assert.AreEqual(1, page.Measure.Pending.Count, "the first click is the start of the length");
        Assert.AreEqual(before, surface.View, "and the drag after it did not pan the image");
        Assert.AreSame(page.Measure.Pending, overlay.Pending, "the shape being drawn is what the overlay draws");

        window.MouseMove(OnWindow(surface, window, 3.5, 0.5));
        Settle(window);
        Assert.IsNotNull(overlay.Preview, "the shape is previewed out to the pointer");

        window.MouseDown(OnWindow(surface, window, 3.5, 0.5), MouseButton.Left);
        window.MouseUp(OnWindow(surface, window, 3.5, 0.5), MouseButton.Left);
        Settle(window);
        Assert.AreEqual(1, page.Measure.Current.Count, "the second click commits the length");
        Assert.AreEqual(3, page.Measure.Current[0].Points[1].X - page.Measure.Current[0].Points[0].X, 0.01,
                        "its points are where they were placed on the image, in its pixels");
        StringAssert.Contains(page.Measure.Current[0].Label, "3.0 mm", "the sample's pixels are 1 mm across");
        Assert.AreSame(page.Measure.Current, overlay.Measurements);
        Assert.AreEqual(surface.ShownView, overlay.View, "the annotations are drawn where the image is drawn");
        window.Close();
    });

    [TestMethod]
    [CoversNode("dicom-window-level")]
    public void ARightDrag_SetsTheWindowByHand() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var surface = Named<PanZoomSurface>(view, "Dicom_Surface");
        var (width, center) = (page.WindowWidth, page.WindowCenter);

        var from = OnWindow(surface, window, 2, 2);
        window.MouseDown(from, MouseButton.Right);
        window.MouseMove(new Point(from.X + 40, from.Y - 10), RawInputModifiers.RightMouseButton);
        window.MouseUp(new Point(from.X + 40, from.Y - 10), MouseButton.Right);
        Settle(window);

        Assert.AreEqual(width + 40, page.WindowWidth, 1e-6, "sideways widens the window");
        Assert.AreEqual(center + 10, page.WindowCenter, 1e-6, "and up raises the level's centre");
        Assert.AreEqual(DicomWindowPresets.Custom, page.ActivePreset, "no preset is lit after a drag by hand");
        window.Close();
    });

    [TestMethod]
    [CoversNode("dicom-cine-step")]
    public void TheKeyboard_StepsFrames_AndLetsGoOfAShapeHalfDrawn() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync("cine.dcm");
        Assert.IsTrue(Ids(view).Contains("Dicom_FrameSlider"), "a multi-frame image has its transport");
        view.FindControl<Panel>("Stage")!.Focus();   // the image has the keyboard, as a click on it gives it
        IKeyboardHandler keys = view;

        Assert.IsTrue(keys.ProcessKey(ConsoleKey.RightArrow, KeyModifiers.None));
        Assert.AreEqual(1, page.FrameIndex, "Right steps a frame");
        Assert.IsTrue(keys.ProcessKey(ConsoleKey.LeftArrow, KeyModifiers.None));
        Assert.IsTrue(keys.ProcessKey(ConsoleKey.LeftArrow, KeyModifiers.None));
        Assert.AreEqual(2, page.FrameIndex, "and Left wraps round, as the transport does");

        page.SetToolCommand.Execute("Angle");
        page.Measure.Place(new ImagePoint(1, 1));
        Assert.IsTrue(keys.ProcessKey(ConsoleKey.Escape, KeyModifiers.None));
        Assert.IsFalse(page.Measure.IsDrawing, "Esc lets go of the shape half drawn …");
        Assert.AreEqual(MeasurementTool.Angle, page.Measure.ActiveTool, "… and keeps the tool");
        Assert.IsTrue(keys.ProcessKey(ConsoleKey.Escape, KeyModifiers.None));
        Assert.AreEqual(MeasurementTool.None, page.Measure.ActiveTool, "pressed again, it puts the Pan tool back");
        Assert.IsFalse(keys.CanProcessKey(ConsoleKey.Escape, KeyModifiers.None), "and then has nothing left to do");
        window.Close();
    });

    [TestMethod]
    [CoversNode("dicom-tags-toggle")]
    public void TheDrawer_Closes_AndOpensAgainAtTheWidthItWasDraggedTo() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var panes = view.GetVisualDescendants().OfType<Grid>().Single(g => g.Name == "ImagePanes");
        var drawer = panes.ColumnDefinitions[2];

        var toggle = Named<ToggleButton>(view, "Dicom_TagsToggle");
        Press(toggle);
        Settle(window);
        Assert.IsTrue(page.TagsOpen);
        Assert.IsTrue(Ids(view).Contains("Dicom_TagFilter"), "the drawer is open");
        var surface = Named<PanZoomSurface>(view, "Dicom_Surface");
        Assert.AreEqual(surface.Bounds.Width / 2, surface.View.X + 2 * surface.View.Scale, 1,
                        "the fitted image is fitted again to the narrower stage, still in its middle");

        drawer.Width = new GridLength(400);
        Settle(window);
        Press(toggle);
        Settle(window);
        Assert.IsFalse(Ids(view).Contains("Dicom_TagFilter"), "the drawer is closed");
        Assert.AreEqual(0, drawer.ActualWidth, "and gives its room to the image");

        Press(toggle);
        Settle(window);
        Assert.AreEqual(400, drawer.Width.Value, "it opens again at the width it was dragged to");
        window.Close();
    });

    [TestMethod]
    public void ClosingThePage_LetsGoOfItsFrame() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        window.Close();

        view.Dispose();
        Assert.IsNull(page.CurrentBitmap, "the frame on screen is let go of with the page");
    });
}
