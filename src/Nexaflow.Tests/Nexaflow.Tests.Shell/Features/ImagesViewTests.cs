using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Images;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.ViewModels;
using Nexaflow.Features.Images.Views;
using Nexaflow.IO.Common;
using Nexaflow.Session;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

using NSubstitute;
using SkiaSharp;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The image viewer and the Artist editor as the Avalonia shell draws them, on the shell's own application and themes: every control a
/// journey names carries its AutomationId; the featured picture opens fitted, a zoom past the fit shows it at its own pixels with the
/// zoom's chips, and Fit puts it back; the plain wheel steps through a fitted carousel; the collage is a board of its own; and the
/// context preview is a fresh view of the page's own thumbnails each time.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("images")]
public class ImagesViewTests
{
    private string _folder = string.Empty;

    [TestInitialize]
    public void Begin() => _folder = TestTemp.CreateSubdirectory("imagesview").FullName;

    [TestCleanup]
    public void End()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { }
    }

    /// <summary>A flat picture of <paramref name="width"/> by <paramref name="height"/>, saved as a PNG in the test's folder.</summary>
    private string Picture(string name, int width, int height, SKColor colour)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(colour);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, png.ToArray());
        return path;
    }

    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Action>()).GetTask());
        return shell;
    }

    private static ImageEditingServices Editing() =>
        new(VirtualFileSystem.Instance, new ImageRecipeStore(TimeSpan.FromHours(1)));

    private ImageViewModel Viewer(IShellServices? shell = null) =>
        new([Picture("a.png", 64, 48, SKColors.SteelBlue), Picture("b.png", 48, 64, SKColors.Orange)], shell ?? Shell(), ImageViewMode.Carousel, Editing());

    private static Window Show(Control view)
    {
        new ThemeManager(Application.Current!).Apply(ThemeOption.Dark);
        var window = new Window { Width = 1200, Height = 800, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
    }

    /// <summary>
    /// Turns the dispatcher, giving the decode off it a moment each turn, until <paramref name="done"/> holds — so many turns of it, not
    /// so much time.
    /// </summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var turn = 0; turn < 200 && !done(); turn++)
        {
            await Task.Delay(10);
            await Dispatcher.UIThread.InvokeAsync(static () => { }, DispatcherPriority.Background);
            Settle(window);
        }

        Assert.IsTrue(done(), because);
    }

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static T Named<T>(Control root, string automationId) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => AutomationProperties.GetAutomationId(c) == automationId);

    /// <summary>A press as UI Automation makes one: the button's click, then its command.</summary>
    private static void Press(Button button) =>
        ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(button)).Invoke();

    [TestMethod]
    public void TheViews_DrawTheirPages()
    {
        CollectionAssert.Contains(typeof(ImageView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(ImageViewModel));
        CollectionAssert.Contains(typeof(ArtistView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(ArtistViewModel));
        Assert.AreEqual(typeof(PagePreview<ImageViewModel>), typeof(ImageContextPreview).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the shell finds the preview's view by the model the page hands it");
    }

    [TestMethod]
    [CoversNode("images-ui")]
    public void TheViewer_CarriesTheIdsItsJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var page = Viewer();
        var view = new ImageView(page);
        var window = Show(view);
        await Until(window, () => page.Stage.Canvas is not null, "the first picture is shown");

        CollectionAssert.IsSubsetOf(new[]
        {
            "ImageView", "Image_ViewCarousel", "Image_ViewAlbum", "Image_ViewExplore", "Image_ViewCollage", "Image_Details", "Image_Edit",
            "Image_AutoAdvance", "Image_FullScreen", "Image_Previous", "Image_Next", "Image_DotJump",
            "Image_Surface", "Image_RotateLeft", "Image_RotateRight", "Image_FlipHorizontal", "Image_FlipVertical", "Image_FitMode",
        }, Ids(view).ToArray());

        page.ViewMode = ImageViewMode.Collage;
        Settle(window);
        Assert.IsTrue(Ids(view).Contains("Image_Collage"), "the collage is a board of its own");
        Assert.IsFalse(Ids(view).Contains("Image_Surface"), "and the featured picture is put away");

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("images-fit")]
    public void ThePicture_OpensFitted_AZoomPastTheFitShowsItsOwnPixels_AndFitPutsItBack() => HeadlessShell.RunAsync(async () =>
    {
        var page = Viewer();
        var view = new ImageView(page);
        var window = Show(view);
        await Until(window, () => page.Stage.Canvas is not null, "the first picture is shown");
        var surface = Named<PanZoomSurface>(view, "Image_Surface");

        Assert.IsTrue(page.FitToWindow, "a picture opens fitted to its room");
        Assert.IsFalse(surface.ShowZoomChrome, "and, fitted, the zoom's chips stay out of the way");
        var fitted = surface.View.Scale;

        surface.ZoomBy(1.5);
        Settle(window);
        Assert.IsFalse(page.FitToWindow, "zoomed past the fit, it is no longer fitted");
        Settle(window);
        Assert.AreEqual(fitted * 1.5, surface.View.Scale, fitted * 0.01, "and stays where the reader zoomed it, not put at its own size");
        Assert.IsTrue(surface.ShowZoomChrome, "and the zoom's chips are there to read and set it");

        Press(Named<Button>(view, "Image_FitMode"));
        await Until(window, () => page.FitToWindow && Math.Abs(surface.View.Scale - fitted) < fitted * 0.05, "Fit fits it again");
        Assert.IsFalse(surface.ShowZoomChrome);

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("images-ui")]
    public void ThePlainWheel_StepsThroughAFittedCarousel() => HeadlessShell.RunAsync(async () =>
    {
        var page = Viewer();
        var view = new ImageView(page);
        var window = Show(view);
        await Until(window, () => page.Stage.Canvas is not null, "the first picture is shown");
        var surface = Named<PanZoomSurface>(view, "Image_Surface");
        var middle = surface.TranslatePoint(new Point(surface.Bounds.Width / 2, surface.Bounds.Height / 2), window)!.Value;

        window.MouseWheel(middle, new Vector(0, -1));
        Settle(window);
        Assert.AreEqual(1, page.CurrentIndex, "a notch down is the next picture");

        window.MouseWheel(middle, new Vector(0, 1));
        Settle(window);
        Assert.AreEqual(0, page.CurrentIndex, "and a notch up the one before");

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("images-ai-preview")]
    public void ThePreview_LoadsTheThumbnail_EvenForASingleImageThatNeverLeavesTheCarousel() => HeadlessShell.Run(() =>
    {
        // A single image stays in the carousel, which never asks for thumbnails, so the preview has to or the context panel would show a
        // placeholder where the picture belongs.
        var shell = Shell();
        var page = new ImageViewModel(["only.png"], shell, ImageViewMode.Carousel, Editing());
        try
        {
            shell.DidNotReceiveWithAnyArgs().QueueBackgroundTask(default!, ct: default);

            var first  = new ImageContextPreview((PagePreview<ImageViewModel>)page.CreateContextPreview());
            var second = new ImageContextPreview((PagePreview<ImageViewModel>)page.CreateContextPreview());

            Assert.AreSame(page, first.DataContext, "the preview binds to the page's own thumbnails");
            Assert.AreNotSame(first, second, "a fresh control per selection; the last one was discarded");
            shell.Received(1).QueueBackgroundTask(Arg.Any<Nexaflow.Features.Images.Services.ThumbnailLoadTask>(), ct: Arg.Any<CancellationToken>());
        }
        finally
        {
            page.Dispose();
        }
    });

    [TestMethod]
    [CoversNode("images-edit")]
    public void TheEditor_CarriesTheIdsItsJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var page = new ArtistViewModel(Picture("photo.png", 64, 48, SKColors.SeaGreen), Shell(), Editing(), config: new ImagesConfig());
        var view = new ArtistView(page);
        var window = Show(view);
        await Until(window, () => page.Canvas is not null, "the photo is shown to edit");

        CollectionAssert.IsSubsetOf(new[]
        {
            "ArtistView", "ImageEditView", "Image_EditUndo", "Image_EditRedo", "Image_EditSave", "Image_EditSaveCopy", "Image_EditCompare",
            "Image_EditToolAdjust", "Image_EditToolCrop", "Image_EditToolMarkup", "Image_EditToolPaint", "Image_EditToolRetouch",
            "Image_EditToolSelect", "Image_EditToolResize",
        }, Ids(view).ToArray());

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("images-start")]
    public void AChoiceAListShowsByItsLabel_IsNamedByIt_OpenOrClosed() => HeadlessShell.Run(() =>
    {
        var setup = new CanvasSetup();
        var view = new CanvasSetupView { DataContext = setup };
        var window = Show(view);
        var units = Named<ComboBox>(view, "Images_CanvasUnit");
        string NameOf(int index) => ControlAutomationPeer.CreatePeerForElement((Control)units.ContainerFromIndex(index)!).GetName();

        units.IsDropDownOpen = true;
        Settle(window);
        CollectionAssert.AreEqual(setup.Units.Select(u => u.Label).ToArray(), Enumerable.Range(0, setup.Units.Count).Select(NameOf).ToArray(),
            "a screen reader reads each unit, and a journey finds it, by what the list shows");

        // Picked through UI Automation as a journey picks it, and read back from the closed list as a journey reads it.
        ((ISelectionItemProvider)ControlAutomationPeer.CreatePeerForElement((Control)units.ContainerFromIndex(1)!)).Select();
        units.IsDropDownOpen = false;
        Settle(window);
        var selected = ((Avalonia.Automation.Provider.ISelectionProvider)ControlAutomationPeer.CreatePeerForElement(units)).GetSelection();
        Assert.AreEqual(1, selected.Count, "the closed list still says what is chosen");
        Assert.AreEqual(setup.Units[1].Label, selected[0].GetName(), "by the name it had while the list was open");
    });

    [TestMethod]
    [CoversNode("images-ui")]
    public void AStep_DissolvesFromOnePictureToTheNext() => HeadlessShell.RunAsync(async () =>
    {
        var page = Viewer();
        var view = new ImageView(page);
        var window = Show(view);
        await Until(window, () => page.Stage.Canvas is not null, "the first picture is shown");
        var fade = view.GetVisualDescendants().OfType<PictureCrossFade>().First(f => f.IsEffectivelyVisible);

        page.StepNext();
        Assert.AreEqual(1, fade.Opacity, "the picture going away is held over the one coming, as it was drawn");

        await Until(window, () =>
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            return fade.Opacity < 0.01;
        }, "and fades away once the next picture is drawn");

        view.Dispose();
    });

    [TestMethod]
    [CoversNode("images-compare")]
    public void ComparedPictures_ZoomAndPanTogether() => HeadlessShell.RunAsync(async () =>
    {
        var page = Viewer();
        page.TogglePickCommand.Execute(0);
        page.TogglePickCommand.Execute(1);
        page.CompareCommand.Execute(null);
        var view = new ImageView(page);
        var window = Show(view);
        await Until(window, () => page.ComparePanes.All(p => p.Stage.Canvas is not null), "both pictures are shown");
        var surfaces = view.GetVisualDescendants().OfType<FeaturedPicture>().Where(p => p.IsEffectivelyVisible)
                           .Select(p => p.PictureSurface).ToList();
        Assert.AreEqual(2, surfaces.Count, "side by side");
        await Until(window, () => surfaces.All(s => s.Extent is not null && s.Bounds.Width > 0), "both laid out");
        var fits = surfaces.Select(s => s.View.Scale).ToList();

        surfaces[0].GlideDuration = TimeSpan.Zero;
        surfaces[0].ZoomBy(2);
        Settle(window);

        Assert.AreEqual(fits[0] * 2, surfaces[0].View.Scale, fits[0] * 0.01, "the picture zoomed");
        Assert.AreEqual(fits[1] * 2, surfaces[1].View.Scale, fits[1] * 0.02, "and the other with it, twice its own fit");

        page.CloseCompareCommand.Execute(null);
        view.Dispose();
    });
}
