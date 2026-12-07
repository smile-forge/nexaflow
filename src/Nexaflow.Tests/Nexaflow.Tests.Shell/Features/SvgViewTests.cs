using System.Reflection;
using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Svg.ViewModels;
using Nexaflow.Features.Svg.Views;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The SVG page as the Avalonia shell draws it, on the shell's own application and themes: every control its journey names carries its
/// AutomationId; the artwork is painted, fitted and centred on the pan/zoom surface; the checkerboard comes and goes with its toggle; Reset
/// view and Ctrl+0 fit again after a zoom, and Ctrl with + and − zoom; the overview shows the art; a file that cannot be drawn says why in
/// its place; the footer says what the file declares; the context preview reminds of the artwork; and closing the page lets it go.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("svg-ui")]
public class SvgViewTests
{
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
        for (var waited = 0; waited < 100 && !done(); waited++)
        {
            await Task.Delay(30);
            Settle(window);
        }
        Assert.IsTrue(done(), because);
    }

    private static async Task<(SvgViewModel Page, SvgView View, Window Window)> OpenAsync(string name = "sample.svg")
    {
        var page = new SvgViewModel(TestSampleData.Path("svg", name), VirtualFileSystem.Instance);
        var view = new SvgView(page);
        var window = Show(view);
        await Until(window, () => page.IsLoaded, "the file is read once the page is shown");
        Settle(window);
        return (page, view, window);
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

    /// <summary>How many of the frame's pixels are the sample's blue square (#1E88E5).</summary>
    private static int BluePixels(WriteableBitmap frame)
    {
        using var held = frame.Lock();
        var stride = held.RowBytes;
        var pixels = new byte[stride * held.Size.Height];
        Marshal.Copy(held.Address, pixels, 0, pixels.Length);

        var (red, blue) = held.Format == PixelFormats.Rgba8888 ? (0, 2) : (2, 0);
        var count = 0;
        for (var y = 0; y < held.Size.Height; y++)
            for (var x = 0; x < held.Size.Width; x++)
            {
                var at = (y * stride) + (x * 4);
                if (pixels[at + red] < 60 && pixels[at + 1] is > 110 and < 165 && pixels[at + blue] > 200) count++;
            }
        return count;
    }

    [TestMethod]
    public void TheViews_DrawThePageAndItsPreview()
    {
        CollectionAssert.Contains(typeof(SvgView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(SvgViewModel));
        Assert.AreEqual(typeof(PagePreview<SvgViewModel>), typeof(SvgContextPreview).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the shell finds the preview's view by the model the page hands it");
    }

    [TestMethod]
    [CoversNode("svg-toolbar")]
    public void Opening_DrawsEveryIdTheJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync();

        var ids = Ids(view);
        foreach (var id in new[] { "SvgView", "Svg_ResetView", "Svg_Checkerboard", "Svg_Canvas" })
            Assert.IsTrue(ids.Contains(id), $"{id} is drawn");
        window.Close();
    });

    [TestMethod]
    [CoversNode("svg-canvas")]
    public void TheArtwork_IsPainted_FittedAndCentredOnTheCanvas() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var surface = view.FindControl<PanZoomSurface>("Surface")!;
        var picture = view.FindControl<Image>("Picture")!;

        Assert.IsInstanceOfType<SvgArtworkImage>(picture.Source, "the image is the page's artwork");
        Assert.AreSame(page.Artwork, ((SvgArtworkImage)picture.Source!).Artwork);

        var fitted = surface.View;
        var side = 120 * fitted.Scale;
        Assert.AreEqual(Math.Min(surface.Bounds.Width, surface.Bounds.Height), side, 1,
            "a small drawing is fitted up to fill the canvas, as far as the zoom allows");
        Assert.AreEqual(surface.Bounds.Width / 2, fitted.X + side / 2, 1, "centred across");
        Assert.AreEqual(surface.Bounds.Height / 2, fitted.Y + side / 2, 1, "and down");

        var frame = window.CaptureRenderedFrame();
        Assert.IsNotNull(frame);
        Assert.IsTrue(BluePixels(frame) > side * side / 4, "the vector art is painted, at the fitted size");
        window.Close();
    });

    [TestMethod]
    [CoversNode("svg-checkerboard")]
    public void TheCheckerboard_ShowsUntilTurnedOff_AndBackOn() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var toggle  = Named<ToggleButton>(view, "Svg_Checkerboard");
        var checker = view.FindControl<Border>("Checkerboard")!;

        Assert.IsTrue(toggle.IsChecked == true && checker.IsEffectivelyVisible, "on by default: transparent art shows as transparent");

        Press(toggle);
        Settle(window);
        Assert.IsFalse(page.ShowCheckerboard);
        Assert.IsFalse(checker.IsEffectivelyVisible, "off: the plain canvas");

        Press(toggle);
        Settle(window);
        Assert.IsTrue(page.ShowCheckerboard && checker.IsEffectivelyVisible, "and back");
        window.Close();
    });

    [TestMethod]
    [CoversNode("svg-reset-view")]
    public void ResetView_FitsTheDrawingAgain_AfterAZoom() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync();
        var surface = view.FindControl<PanZoomSurface>("Surface")!;
        var fitted = surface.View;

        surface.ZoomBy(0.5);
        Assert.AreNotEqual(fitted, surface.View);

        Invoke(Named<Button>(view, "Svg_ResetView"));
        Settle(window);
        Assert.AreEqual(fitted.Scale, surface.View.Scale, 1e-6, "back to the fit");
        Assert.AreEqual(fitted.X, surface.View.X, 0.5);
        Assert.AreEqual(fitted.Y, surface.View.Y, 0.5);
        window.Close();
    });

    [TestMethod]
    [CoversNode("svg-canvas")]
    public void CtrlPlusAndMinus_Zoom_AndCtrlZero_Fits() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync();
        var surface = view.FindControl<PanZoomSurface>("Surface")!;
        var fitted = surface.View;

        Assert.IsFalse(view.ProcessKey(ConsoleKey.OemPlus, KeyModifiers.None), "a plain + is not the page's");

        Assert.IsTrue(view.ProcessKey(ConsoleKey.OemMinus, KeyModifiers.Control));
        Assert.AreEqual(fitted.Scale / 1.25, surface.View.Scale, 1e-6);
        Assert.IsTrue(view.ProcessKey(ConsoleKey.Add, KeyModifiers.Control));
        Assert.IsTrue(view.ProcessKey(ConsoleKey.Add, KeyModifiers.Control));
        Assert.AreEqual(fitted.Scale * 1.25, surface.View.Scale, 1e-6);

        Assert.IsTrue(view.ProcessKey(ConsoleKey.D0, KeyModifiers.Control));
        Assert.AreEqual(fitted.Scale, surface.View.Scale, 1e-6, "Ctrl+0 fits, as Reset view does");
        window.Close();
    });

    [TestMethod]
    [CoversNode("svg-canvas")]
    public void TheOverview_ShowsTheArtwork() => HeadlessShell.RunAsync(async () =>
    {
        var (_, view, window) = await OpenAsync();
        var surface = view.FindControl<PanZoomSurface>("Surface")!;

        Assert.IsInstanceOfType<ArtworkOverview>(surface.Overview, "the overview draws the art itself, not an outline");

        surface.ZoomBy(4);
        Settle(window);
        Assert.IsNotNull(window.CaptureRenderedFrame(), "zoomed past the window, the overview paints over the canvas");
        window.Close();
    });

    [TestMethod]
    [CoversNode("svg-error-overlay")]
    public void AFileThatCannotBeRead_SaysWhy_InPlaceOfTheDrawing() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync("does-not-exist.svg");
        var problem = view.FindControl<Border>("Problem")!;

        Assert.IsTrue(problem.IsEffectivelyVisible, "the reason stands where the drawing would");
        CollectionAssert.Contains(VisibleTexts(problem), page.ErrorMessage);
        Assert.IsNull(view.FindControl<Image>("Picture")!.Source, "and there is no drawing behind it");
        Assert.IsNull(view.FindControl<PanZoomSurface>("Surface")!.Overview);
        window.Close();
    });

    [TestMethod]
    [CoversNode("svg-footer")]
    public void TheFooter_SaysWhatTheFileDeclares() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();

        var shown = VisibleTexts(view);
        foreach (var said in new[] { "SVG", "120 × 120", "viewBox 0 0 120 120", "3 elements", page.FileSizeText })
            CollectionAssert.Contains(shown, said, $"the footer says {said}");
        window.Close();
    });

    [TestMethod]
    [CoversNode("svg-ai-preview")]
    public void ThePreview_RemindsOfTheArtwork_AndIsFreshEachTime() => HeadlessShell.RunAsync(async () =>
    {
        var (page, _, pageWindow) = await OpenAsync();
        using var loading = new SvgViewModel(TestSampleData.Path("svg", "sample.svg"), VirtualFileSystem.Instance);

        var first  = new SvgContextPreview((PagePreview<SvgViewModel>)page.CreateContextPreview());
        var second = new SvgContextPreview((PagePreview<SvgViewModel>)page.CreateContextPreview());
        Assert.AreNotSame(first, second, "a fresh control per selection; the last one was discarded");
        Assert.AreSame(page, first.DataContext, "the preview draws the page's own artwork");

        var window = Show(first);
        var shown = VisibleTexts(first);
        CollectionAssert.Contains(shown, page.DimensionsText, "the artwork's size");
        CollectionAssert.DoesNotContain(shown, "sample.svg", "the panel's header names the file");
        CollectionAssert.DoesNotContain(shown, "🖼", "the art can be transparent, so the placeholder steps aside for it");
        Assert.IsInstanceOfType<SvgArtworkImage>(first.GetVisualDescendants().OfType<Image>().Single().Source);
        window.Close();

        var unloaded = new SvgContextPreview((PagePreview<SvgViewModel>)loading.CreateContextPreview());
        var unloadedWindow = Show(unloaded);
        CollectionAssert.Contains(VisibleTexts(unloaded), "🖼", "with no art yet, the placeholder holds its place");
        unloadedWindow.Close();
        pageWindow.Close();
    });

    [TestMethod]
    [CoversNode("svg-canvas")]
    public void ClosingThePage_LetsTheArtworkGo() => HeadlessShell.RunAsync(async () =>
    {
        var (page, view, window) = await OpenAsync();
        var artwork = page.Artwork!;

        window.Close();
        view.Dispose();
        Settle(window);

        Assert.IsNull(artwork.Hold(), "nothing new may draw it once the page has closed");
        Assert.IsNull(view.FindControl<PanZoomSurface>("Surface")!.Overview);
    });
}
