using Nexaflow.Features.Common;            // IShellServices
using Nexaflow.Features.Images.ViewModels;
using NSubstitute;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Localization;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing;
using Nexaflow.IO.Common;
using System.IO;
using Nexaflow.Features.Images.Model;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// Headless command/state logic behind the image viewer's toolbar buttons — rotation stepping, fit/actual
/// toggle, sub-view selection, navigation and the dot-window paging. None of these need a decoded image
/// surface or GPU: the view-model's <c>LoadImage</c> tolerates missing files (try/catch → null bitmap), so
/// every observable state transition runs without touching a real image. The full pixel/full-screen path is
/// covered by the UI journey instead.
/// </summary>
[TestClass]
public class ImagesViewModelTests
{
    /// <summary>The editing engine every viewer here shares, as a registration's tabs do.</summary>
    private static readonly ImageEditingServices Editing = new(VirtualFileSystem.Instance);

    private static ImageViewModel Make(params string[] paths)
        => new(paths, Substitute.For<IShellServices>(), ImageViewMode.Carousel, Editing);

    // ── Edit: the picture on show handed to Artist ─────────────────────────

    [TestMethod]
    [CoversNode("images-toolbar-edit")]
    public void Edit_OpensThePictureOnShow_InAnArtistTabOfItsOwn()
    {
        var shell = Substitute.For<IShellServices>();
        var vm = new ImageViewModel(["a.png", "b.png"], shell, ImageViewMode.Carousel, Editing);
        vm.StepNext();

        Assert.IsTrue(vm.OpenInArtistCommand.CanExecute(null));
        vm.OpenInArtistCommand.Execute(null);

        shell.Received(1).OpenTab("Artist", Arg.Is<Dictionary<string, string>>(p => p.Count == 1 && p["path"] == "b.png"));
        Assert.AreEqual(2, vm.TotalImages, "the viewer's set stays where it was");
        Assert.AreEqual(1, vm.CurrentIndex);
    }

    // ── Rotation (90° steps, wrapping both ways) ──────────────────────────

    [TestMethod]
    [CoversNode("images-rotate")]
    public void RotateRight_IsAQuarterTurnInTheRecipe_AndWrapsAfterFour()
    {
        var vm = Make("a.png");
        Assert.AreEqual(0, vm.Stage.CurrentRecipe.Geometry.QuarterTurns);

        vm.Stage.RotateRightCommand.Execute(null);
        Assert.AreEqual(1, vm.Stage.CurrentRecipe.Geometry.QuarterTurns);
        Assert.IsTrue(vm.IsEdited, "a turn is an edit, remembered with the photo");

        vm.Stage.RotateRightCommand.Execute(null);
        vm.Stage.RotateRightCommand.Execute(null);
        vm.Stage.RotateRightCommand.Execute(null);   // four quarters: no turn at all
        Assert.AreEqual(0, vm.Stage.CurrentRecipe.Geometry.QuarterTurns);
        Assert.IsFalse(vm.IsEdited);
    }

    [TestMethod]
    [CoversNode("images-rotate")]
    [CoversNode("images-flip")]
    [CoversNode("images-edit-history")]
    public void RotateLeftAndFlips_AreUndoableEditsOfThePhoto()
    {
        var vm = Make("a.png");
        vm.Stage.RotateLeftCommand.Execute(null);
        Assert.AreEqual(3, vm.Stage.CurrentRecipe.Geometry.QuarterTurns, "a quarter anticlockwise is three clockwise");

        vm.Stage.FlipHorizontalCommand.Execute(null);
        Assert.IsTrue(vm.Stage.CurrentRecipe.Geometry.FlipHorizontal);
        vm.Stage.FlipVerticalCommand.Execute(null);
        Assert.AreEqual(new RecipeGeometry { QuarterTurns = 1 }, vm.Stage.CurrentRecipe.Geometry, "both flips are a half turn");

        Assert.IsTrue(vm.UndoEditCommand.CanExecute(null));
        vm.UndoEditCommand.Execute(null);
        vm.UndoEditCommand.Execute(null);
        vm.UndoEditCommand.Execute(null);
        Assert.IsFalse(vm.IsEdited);
        Assert.IsFalse(vm.UndoEditCommand.CanExecute(null));
        vm.RedoEditCommand.Execute(null);
        Assert.AreEqual(3, vm.Stage.CurrentRecipe.Geometry.QuarterTurns);
    }

    // ── Fit ↔ actual size ─────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-fit")]
    public void ToggleFit_FlipsFitToWindow()
    {
        var vm = Make("a.png");
        Assert.IsTrue(vm.FitToWindow);          // default: fit to window
        vm.ToggleFitCommand.Execute(null);
        Assert.IsFalse(vm.FitToWindow);
        vm.ToggleFitCommand.Execute(null);
        Assert.IsTrue(vm.FitToWindow);
    }

    // ── Sub-view selection + derived flags ────────────────────────────────

    [TestMethod]
    [CoversNode("images-mode-selector")]
    public void ViewMode_DrivesMutuallyExclusiveFlags()
    {
        var vm = Make("a.png", "b.png", "c.png");
        Assert.IsTrue(vm.IsCarousel);           // default sub-view

        vm.ViewMode = ImageViewMode.Album;
        Assert.IsTrue(vm.IsAlbum);
        Assert.IsFalse(vm.IsCarousel);
        Assert.IsFalse(vm.IsExplore);
        Assert.IsFalse(vm.IsCollage);

        vm.ViewMode = ImageViewMode.Collage;
        Assert.IsTrue(vm.IsCollage);
        Assert.IsFalse(vm.IsAlbum);
    }

    // ── Full-screen flag (window creation is a view concern) ──────────────

    [TestMethod]
    [CoversNode("images-fullscreen-btn")]
    [CoversNode("images-fullscreen-nav")]
    public void EnterThenExitFullScreen_TogglesFlag_AndStopsAuto()
    {
        var vm = Make("a.png", "b.png");
        vm.IsAuto = true;

        vm.EnterFullScreenCommand.Execute(null);
        Assert.IsTrue(vm.IsFullScreen);

        vm.ExitFullScreen();                    // Esc handler
        Assert.IsFalse(vm.IsFullScreen);
        Assert.IsFalse(vm.IsAuto);              // exiting also stops the slideshow
    }

    // ── Navigation (manual stepping is clamped, can-execute reflects ends) ─

    [TestMethod]
    [CoversNode("images-navigation")]
    [CoversNode("images-prevnext")]
    [CoversNode("images-wheel-keys")]
    public void Navigation_ClampsAtEnds_AndCanExecuteTracksPosition()
    {
        var vm = Make("a.png", "b.png", "c.png");
        Assert.AreEqual(0, vm.CurrentIndex);
        Assert.IsFalse(vm.PreviousCommand.CanExecute(null));
        Assert.IsTrue(vm.NextCommand.CanExecute(null));

        vm.NextCommand.Execute(null);
        Assert.AreEqual(1, vm.CurrentIndex);
        Assert.IsTrue(vm.PreviousCommand.CanExecute(null));

        vm.NextCommand.Execute(null);           // → last
        Assert.AreEqual(2, vm.CurrentIndex);
        Assert.IsFalse(vm.NextCommand.CanExecute(null));

        vm.StepNext();                          // clamped — stays on the last
        Assert.AreEqual(2, vm.CurrentIndex);
    }

    [TestMethod]
    [CoversNode("images-navigation")]
    [CoversNode("images-slideshow")]
    public void Advance_WrapsToFirst_UnlikeManualStep()
    {
        var vm = Make("a.png", "b.png");
        vm.StepNext();                          // → last
        Assert.AreEqual(1, vm.CurrentIndex);
        vm.Advance();                           // slideshow wraps
        Assert.AreEqual(0, vm.CurrentIndex);
    }

    [TestMethod]
    [CoversNode("images-dot-indicator")]
    public void GoToIndex_JumpsWithinRange_IgnoresOutOfRange()
    {
        var vm = Make("a.png", "b.png", "c.png");
        vm.GoToIndexCommand.Execute(2);
        Assert.AreEqual(2, vm.CurrentIndex);

        vm.GoToIndexCommand.Execute(99);        // ignored
        Assert.AreEqual(2, vm.CurrentIndex);
    }

    // ── Dot-window paging (windows at 20) ─────────────────────────────────

    [TestMethod]
    [CoversNode("images-dot-indicator")]
    [CoversNode("images-dot-paging")]
    public void DotWindow_PagesInBlocksOfTwenty()
    {
        var paths = new string[45];
        for (int i = 0; i < paths.Length; i++) paths[i] = $"img_{i}.png";
        var vm = Make(paths);

        Assert.AreEqual(20, vm.VisibleDots.Count);   // first block
        Assert.IsFalse(vm.CanPageDotsLeft);
        Assert.IsTrue(vm.CanPageDotsRight);

        vm.PageDotsRightCommand.Execute(null);       // → second block (index 20)
        Assert.AreEqual(20, vm.CurrentIndex);
        Assert.IsTrue(vm.CanPageDotsLeft);

        vm.PageDotsLeftCommand.Execute(null);        // → first block (index 0)
        Assert.AreEqual(0, vm.CurrentIndex);
        Assert.IsFalse(vm.CanPageDotsLeft);
    }

    // ── Multiplicity ──────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-mode-selector")]
    public void SingleImage_HasNoMultipleAndStaysCarousel()
    {
        var vm = Make("only.png");
        Assert.IsFalse(vm.HasMultiple);
        Assert.IsTrue(vm.IsCarousel);
        Assert.AreEqual(1, vm.TotalImages);
    }

    [TestMethod]
    [CoversNode("images-speed-slider")]
    public void AutoSpeed_RoundTrips_AndLabelsCorrectly()
    {
        var vm = Make("a.png", "b.png");
        Assert.AreEqual(Str.Get("Images.Speed.Medium"), vm.AutoSpeedLabel);   // default speed = 1
        vm.AutoSpeed = 0;
        Assert.AreEqual(Str.Get("Images.Speed.Slow"), vm.AutoSpeedLabel);
        vm.AutoSpeed = 2;
        Assert.AreEqual(Str.Get("Images.Speed.Fast"), vm.AutoSpeedLabel);
    }

    // ── One picture opened, walking its folder ─────────────────────────────

    [TestMethod]
    [CoversNode("images-open-as-image")]
    public void OnePictureOpened_JoinsItsFolder_StillOnIt_AndTheTabFollowsThePictureOnShow()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-walk-").FullName;
        try
        {
            foreach (var name in new[] { "IMG_10.png", "IMG_2.png", "IMG_1.png", "notes.txt" }) File.WriteAllText(Path.Combine(dir, name), "x");
            var shell = Substitute.For<IShellServices>();
            shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
            var page = new Page();
            var vm = new ImageViewModel([Path.Combine(dir, "IMG_2.png")], shell, ImageViewMode.Carousel, Editing) { Host = page };
            Assert.AreEqual(1, vm.TotalImages, "the picture is shown at once, on its own");

            vm.WalkFolderAround();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (vm.TotalImages == 1 && clock.Elapsed < TimeSpan.FromSeconds(10)) Thread.Sleep(10);

            Assert.AreEqual(3, vm.TotalImages, "then its folder's pictures, and only those, are the set");
            Assert.AreEqual(1, vm.CurrentIndex, "in Explorer's order, still on the picture opened");
            Assert.AreEqual("IMG_2.png", vm.CurrentFileName);
            Assert.IsTrue(vm.HasMultiple && vm.NextCommand.CanExecute(null) && vm.PreviousCommand.CanExecute(null), "with a step either way");

            vm.StepNext();
            Assert.AreEqual("IMG_10.png", vm.CurrentFileName);
            Assert.AreEqual("IMG_10.png", page.Title, "the tab is named for the picture on show");
            vm.Dispose();
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Decoded ahead ──────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-wheel-keys")]
    public async Task ThePicturesAStepAway_AreDecodedAhead_TheWayTheReaderSteps_SoAStepShowsOneAtOnce()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-ahead-").FullName;
        try
        {
            var paths = Enumerable.Range(0, 6).Select(i => Path.Combine(dir, $"p{i}.png")).ToArray();
            foreach (var path in paths)
            {
                using var bitmap = EditingFixtures.Flat(64, 48, new SkiaSharp.SKColor(40, 120, 200));
                File.WriteAllBytes(path, EditingFixtures.EncodePng(bitmap));
            }
            var shell = Substitute.For<IShellServices>();
            shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
            await using var vm = new ImageViewModel(paths, shell, ImageViewMode.Carousel, new ImageEditingServices(VirtualFileSystem.Instance));

            bool Decoded(int index) => vm.SessionOpenFor(paths[index])?.Proxy is not null;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!(Decoded(1) && Decoded(2)) && clock.Elapsed < TimeSpan.FromSeconds(10)) Thread.Sleep(10);

            Assert.IsTrue(Decoded(1) && Decoded(2), "the two pictures ahead are decoded before anyone asks for them");
            Assert.IsNull(vm.SessionOpenFor(paths[3]), "and none further");

            vm.StepNext();
            Assert.IsNotNull(vm.CurrentSession!.Proxy, "so a step shows its picture at once, with no decode to wait for");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Ratings ─────────────────────────────────────────────────────────────

    private static string[] Photos(string dir, int count)
    {
        var paths = Enumerable.Range(0, count).Select(i => Path.Combine(dir, $"p{i}.jpg")).ToArray();
        foreach (var path in paths)
        {
            using var bitmap = EditingFixtures.Flat(48, 32, new SkiaSharp.SKColor(40, 120, 200));
            using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Jpeg, 90);
            File.WriteAllBytes(path, data.ToArray());
        }
        return paths;
    }

    private static IShellServices InlineShell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => { call.Arg<Action>()(); return Task.CompletedTask; });
        return shell;
    }

    private static bool Within(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done() && clock.Elapsed < TimeSpan.FromSeconds(10)) Thread.Sleep(10);
        return done();
    }

    [TestMethod]
    [CoversNode("images-rating")]
    public async Task AKey_RatesThePictureOnShow_AtOnce_AndIntoItsFile_OnceTheReaderSettles()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-rate-").FullName;
        try
        {
            var paths = Photos(dir, 2);
            var editing = new ImageEditingServices(VirtualFileSystem.Instance);
            await using var vm = new ImageViewModel(paths, InlineShell(), ImageViewMode.Carousel, editing);

            vm.RateCommand.Execute(3);
            vm.RateCommand.Execute(4);
            Assert.AreEqual(PictureRating.FromStars(4), vm.CurrentRating, "shown at once");
            Assert.AreEqual("★★★★", vm.Thumbnails[0].RatingMark, "and on its card");
            Assert.IsTrue(Within(() => editing.Ratings.Read(paths[0]) == PictureRating.FromStars(4)), "the last asked for written into its file");

            vm.ToggleStarsCommand.Execute(4);
            Assert.AreEqual(PictureRating.None, vm.CurrentRating, "a star pressed again takes the rating away");
            vm.ToggleRejectCommand.Execute(null);
            Assert.IsTrue(vm.Thumbnails[0].IsRejected, "X rejects it");
            Assert.IsTrue(Within(() => editing.Ratings.Read(paths[0]) == PictureRating.Rejected));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    [CoversNode("images-rating")]
    public async Task TheRatingsTheFilesHold_AreShownOnOpening_AndAPictureThatCannotHoldOneSaysWhy()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-rated-").FullName;
        try
        {
            var paths = Photos(dir, 2);
            var editing = new ImageEditingServices(VirtualFileSystem.Instance);
            editing.Ratings.WriteAsync(paths[1], PictureRating.FromStars(5)).GetAwaiter().GetResult();
            var gif = Path.Combine(dir, "anim.gif");
            File.WriteAllBytes(gif, [0x47, 0x49, 0x46, 0x38, 0x39, 0x61]);

            var shell = InlineShell();
            await using var vm = new ImageViewModel([paths[0], paths[1], gif], shell, ImageViewMode.Carousel, editing);
            Assert.IsTrue(Within(() => vm.Thumbnails[1].Rating == PictureRating.FromStars(5)), "a rating Explorer or Lightroom gave shows on opening");

            vm.GoToIndexCommand.Execute(2);
            Assert.IsFalse(vm.CanRateCurrent, "a GIF has no place for one, so no stars are offered");
            vm.RateCommand.Execute(3);
            shell.Received().ShowNotification(Arg.Is<string>(s => s.Contains("GIF")));
            Assert.AreEqual(PictureRating.None, vm.CurrentRating);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [TestMethod]
    [CoversNode("images-rating-filter")]
    public async Task TheFilter_ShowsThePicturesRatedThatWay_KeepingThePictureOnShowWhereItPasses()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-filter-").FullName;
        try
        {
            var paths = Photos(dir, 4);
            var editing = new ImageEditingServices(VirtualFileSystem.Instance);
            editing.Ratings.WriteAsync(paths[0], PictureRating.FromStars(5)).GetAwaiter().GetResult();
            editing.Ratings.WriteAsync(paths[1], PictureRating.Rejected).GetAwaiter().GetResult();
            editing.Ratings.WriteAsync(paths[3], PictureRating.FromStars(3)).GetAwaiter().GetResult();
            await using var vm = new ImageViewModel(paths, InlineShell(), ImageViewMode.Carousel, editing);
            Assert.IsTrue(Within(() => vm.Thumbnails[3].Rating == PictureRating.FromStars(3)), "the ratings are read as the set opens");

            RatingFilter Named(string key) => vm.RatingFilters.Single(f => f.Label == Nexaflow.Localization.Str.Get(key));

            vm.RatingFilter = Named("Images.Filter.ThreeUp");
            CollectionAssert.AreEqual(new[] { "p0.jpg", "p3.jpg" }, vm.Thumbnails.Select(t => t.FileName).ToArray(), "three stars and up, in the set's order");
            Assert.AreEqual("p0.jpg", vm.CurrentFileName, "the picture on show passes, so it stays");

            vm.RatingFilter = Named("Images.Filter.Rejected");
            Assert.AreEqual(1, vm.TotalImages);
            Assert.AreEqual("p1.jpg", vm.CurrentFileName, "the picture on show did not pass: the next of the set that does");

            vm.RatingFilter = Named("Images.Filter.Unrated");
            Assert.AreEqual("p2.jpg", vm.CurrentFileName);
            vm.RateCommand.Execute(4);
            Assert.AreEqual(1, vm.TotalImages, "rated out of the filter, it stays while the filter does");

            vm.RatingFilter = Named("Images.Filter.Unrated");
            vm.RatingFilter = Named("Images.Filter.All");
            Assert.AreEqual(4, vm.TotalImages, "all of them again");
            Assert.AreEqual("p2.jpg", vm.CurrentFileName, "and on the picture last shown");
            Assert.IsTrue(vm.ShowsRatingFilter);
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    // ── Compare ─────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-compare")]
    public async Task PicturesPicked_AreComparedSideBySide_FourAtMost_AndDoneGoesBack()
    {
        var dir = TestTemp.CreateSubdirectory("nexaflow-compare-").FullName;
        try
        {
            var paths = Photos(dir, 6);
            await using var vm = new ImageViewModel(paths, InlineShell(), ImageViewMode.Album, new ImageEditingServices(VirtualFileSystem.Instance));
            Assert.IsFalse(vm.ShowsCompare, "nothing picked, nothing to compare");

            vm.TogglePickCommand.Execute(1);
            Assert.IsFalse(vm.CompareCommand.CanExecute(null), "one picture is no comparison");
            foreach (var index in new[] { 2, 3, 4, 5 }) vm.TogglePickCommand.Execute(index);
            Assert.IsTrue(vm.ShowsCompare);
            Assert.IsFalse(vm.Thumbnails[1].IsPicked, "a fifth lets the first picked go");
            Assert.AreEqual("Compare 4", vm.CompareText);

            vm.CompareCommand.Execute(null);
            Assert.IsTrue(vm.IsCompare);
            CollectionAssert.AreEqual(new[] { "p2.jpg", "p3.jpg", "p4.jpg", "p5.jpg" }, vm.ComparePanes.Select(p => p.Item.FileName).ToArray(), "in the set's order");
            Assert.AreEqual(2, vm.CompareColumns, "four, two by two");

            vm.ComparePanes[0].ToggleStarsCommand.Execute(5);
            Assert.AreEqual(PictureRating.FromStars(5), vm.Thumbnails[2].Rating, "a pane rates its picture, card and all");

            vm.CloseCompareCommand.Execute(null);
            Assert.IsTrue(vm.IsAlbum, "back where the comparison was opened from");
            Assert.AreEqual(0, vm.ComparePanes.Count, "its panes let go");
            Assert.IsTrue(vm.Thumbnails[2].IsPicked, "the pictures stay picked, to compare again");
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
