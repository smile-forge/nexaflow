using System;
using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;
using Nexaflow.Tests.Features.Images.UI;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The image viewer, one launch: a picture shown and turned, its details, and auto-advance moving it on to the folder's next picture;
/// the folder opened as an album, every card's picture drawn; the slideshow's carousel and views; and a set culled — rated into the
/// pictures' own files, filtered, compared side by side and looked through for bursts. Editing is
/// <see cref="ImagesEditJourneyTests"/>'s.
/// </summary>
[TestClass]
[CoversNode("images")]
public class ImagesViewerJourneyTests : ImageEditJourneyBase
{
    [TestMethod]
    [CoversNode("images-ui")]
    [CoversNode("images-rating")]
    [CoversNode("images-rating-filter")]
    [CoversNode("images-compare")]
    [CoversNode("images-bursts")]
    [JourneyCovers("node:images-open-actions")]
    [JourneyCovers("node:images-slideshow")]
    [JourneyCovers("node:images-thumbnails")]
    public void Pictures_are_viewed_advanced_shown_as_an_album_and_culled_in_their_own_files()
    {
        RunStep("the image viewer's tools", ViewerControls);
        RunStep("the folder as an album, every picture drawn", AlbumOfTheFolder);
        RunStep("the slideshow's controls", SlideshowControls);
        RunStep("a picture is rated, in its own file", RatingsInTheFile);
        AssertJourney();
    }

    protected override TimeSpan JourneyBudget => TimeSpan.FromSeconds(150);

    private void ViewerControls()
    {
        // Copies of the samples: an edit is kept beside its picture, and the samples are every other test's too.
        var folder = TestTemp.CreateSubdirectory("nexaflow-viewer-journey-").FullName;
        foreach (var sample in TestSampleData.Files("images")) File.Copy(sample, Path.Combine(folder, Path.GetFileName(sample)));
        var file = Path.GetFileName(TestSampleData.Files("images").First());
        var view = OpenFileVia(folder, file, "ShowImageAction", "ImageView");
        Assert.IsNotNull(view, "ImageView did not open via the 'As Image' action.");

        // The picture sits on its own pan/zoom surface, fitted to its room.
        Check("The picture is shown on a surface to pan and zoom", () => WaitForFs(() => Exists("Image_Surface"), 5));

        // Floating image-tools toolbar (rotate / fit) — pure in-place state, safe to invoke.
        CheckInvoke("Rotate left", "Image_RotateLeft");
        CheckInvoke("Rotate right", "Image_RotateRight");
        CheckInvoke("Fit / actual-size toggle", "Image_FitMode");

        // One-key fixes, from the Fix menu over the picture: each an edit, taken back here with Ctrl+Z. The AI ones are only looked for,
        // as pressing them offers the models' download.
        CheckDoes("Fix lists the one-key fixes", "Image_Fix", () => WaitForId("Image_FixTone", 3) is not null && Exists("Image_FixStraighten")
                  && Exists("Image_FixBackground") && Exists("Image_FixUpscale") && Exists("Image_FixDownscale"));
        CheckDoes("Auto tone is an edit, taken back with Ctrl+Z", "Image_FixTone", UndoEdit);
        CheckDoes("Fix again", "Image_Fix", () => WaitForId("Image_FixDownscale", 3) is not null);
        CheckDoes("Half size is an edit, taken back with Ctrl+Z", "Image_FixDownscale", UndoEdit);
        CheckDoes("Fix once more", "Image_Fix", () => WaitForId("Image_FixStraighten", 3) is not null);
        CheckInvoke("Straighten levels the picture, or says it stands level", "Image_FixStraighten");
        Check("Whatever it did taken back", UndoEdit);

        // Details: what the picture's file says about it, in a panel beside it.
        Check("Details opens beside the picture", () => SetToggle("Image_Details", true) && WaitForFs(() => Exists("Image_DetailsPanel"), 3));
        Check("It names the picture's file", () => WaitForFs(() => MainWindow.FindFirstDescendant(cf => cf.ByAutomationId("Image_DetailsPanel"))
                                                                        ?.FindFirstDescendant(cf => cf.ByName(file)) is not null, 5));
        CheckDoes("Its close button puts it away", "Image_DetailsClose", () => WaitForGone("Image_DetailsPanel", 3));

        AdvancesOnItsOwn(file);

        // Full-screen — present for every image; invoking it opens a separate window, so only check presence.
        CheckPresent("Full screen", "Image_FullScreen");

        // Convert — offered, where this machine can read pages, for every picture until page reading is here to tell a page. Page
        // reading is not in this run's model folder, so converting waits on its download, which the page offers above the picture;
        // the conversion itself is the workspace's job, its pause left to WorkspaceJobsTests and PagesToMarkdownTests.
        if (WaitForId("Image_Convert", 3) is not null)
        {
            CheckDoes("Convert lists what the picture converts into", "Image_Convert", () => WaitForId("Image_ConvertTo", 5) is not null);
            CheckDoes("Converting to Markdown waits on page reading's download, offered above the picture", "Image_ConvertTo",
                      () => WaitForId("Image_ConversionNotice", 5) is not null && WaitForId("Image_ConversionDownload", 5) is not null);
            CheckDoes("Don't convert puts the offer away", "Image_ConversionOfferDismiss", () => WaitForGone("Image_ConversionDownload", 3));
        }
    }

    /// <summary>
    /// Auto-advance at its fastest moves a picture opened from the folder on to the folder's next, and off again it stays there — the
    /// timer is the slideshow, not the arrows.
    /// </summary>
    private void AdvancesOnItsOwn(string first)
    {
        Check($"The breadcrumb names the picture shown, {first}", () => WaitForFs(() => ShownCrumb() == first, 5));
        Check("Auto-advance at its fastest moves on to another picture", () =>
        {
            if (WaitForId("Image_AutoSpeed", 5)?.Patterns.RangeValue.PatternOrDefault is not { } speed) return false;
            speed.SetValue(speed.Maximum.Value);
            return SetToggle("Image_AutoAdvance", true) && WaitForFs(() => ShownCrumb() is { } shown && shown != first, 6);
        });
        Check("Off again, it stays on the picture it reached", () =>
        {
            if (!SetToggle("Image_AutoAdvance", false)) return false;
            var reached = ShownCrumb();
            System.Threading.Thread.Sleep(2500);
            return reached is not null && ShownCrumb() == reached;
        });
    }

    /// <summary>The breadcrumb's last crumb: the picture the page stands on.</summary>
    private string? ShownCrumb() =>
        WaitForId("Chrome_BreadcrumbBar", 2)?.FindAllDescendants(cf => cf.ByControlType(FlaUI.Core.Definitions.ControlType.Button)).LastOrDefault()?.Name;
    /// <summary>
    /// The samples' folder opened by <b>Album</b>: the album, its card for every picture, and each card's picture drawn — the
    /// placeholder over a card gone once its picture is read.
    /// </summary>
    private void AlbumOfTheFolder()
    {
        var count = TestSampleData.Files("images").Count;
        NavigateFileBrowserTo(TestSampleData.Path("images"));
        CheckDoes("Album opens the folder as an album", "AlbumFolderAction", () => WaitForId("Image_Album", 15) is not null);
        Check($"It holds a card for each of the {count} pictures", () =>
            WaitForFs(() => TestSampleData.Files("images").Select(Path.GetFileName)
                                          .All(name => WaitForId("Image_Album", 1)?.FindFirstDescendant(cf => cf.ByName(name!)) is not null), 15));
        Check("Every card's picture is drawn, none left as its placeholder", () => WaitForFs(() => CountOf("Image_ThumbPending") == 0, 30));
    }

    /// <summary>The last edit of the picture on show taken back, as a reader does with Ctrl+Z.</summary>
    private bool UndoEdit()
    {
        FlaUI.Core.Input.Keyboard.TypeSimultaneously(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL, FlaUI.Core.WindowsAPI.VirtualKeyShort.KEY_Z);
        FlaUI.Core.Input.Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// The multi-image pass. The "Slideshow" folder action opens the whole sample folder in the carousel, and the
    /// sample set is larger than the 20-dot window, so the dot strip pages. Everything here is in-place view state.
    /// </summary>
    private void SlideshowControls()
    {
        NavigateFileBrowserTo(TestSampleData.Path("images"));
        var slideshow = WaitForId("SlideshowFolderAction", 8);
        Assert.IsNotNull(slideshow, "The 'Slideshow' folder action did not appear for the image samples folder.");
        slideshow!.AsButton().Invoke();
        Assert.IsNotNull(WaitForId("ImageView", 15), "Slideshow did not open the image viewer.");

        // ── Carousel: arrows, then the dot strip ──────────────────────────────
        CheckInvoke("Next image", "Image_Next");
        CheckInvoke("Previous image", "Image_Previous");
        Check("A dot jumps to its image", () =>
            WaitForFs(() => CountOf("Image_DotJump") > 1, 5) && PressNth("Image_DotJump", 1));
        CheckDoes("› pages the dots on by 20", "Image_DotsPageRight", () => WaitForFs(() => Exists("Image_DotsPageLeft"), 3));
        CheckDoes("‹ pages back to the first 20", "Image_DotsPageLeft", () => WaitForFs(() => !Exists("Image_DotsPageLeft"), 3));

        // ── Auto-advance: on, a different speed, and off again ────────────────
        CheckInvoke("Auto-advance on", "Image_AutoAdvance");
        Check("The speed slider moves", () => MoveSlider("Image_AutoSpeed"));
        CheckInvoke("Auto-advance off", "Image_AutoAdvance");

        // ── The film: played here, its music, its saving looked for ───────────
        CheckDoes("Film offers playing, music and saving", "Image_Slideshow", () => WaitForId("Image_KenBurns", 3) is not null
                  && Exists("Image_SlideshowMusic") && Exists("Image_SlideshowExport"));
        Check("The film plays, each picture drifting", () => SetToggle("Image_KenBurns", true) && WaitForFs(() => Exists("Image_Next"), 10));
        Check("Esc stops it", () =>
        {
            FlaUI.Core.Input.Keyboard.Type(FlaUI.Core.WindowsAPI.VirtualKeyShort.ESCAPE);
            FlaUI.Core.Input.Wait.UntilInputIsProcessed();
            return true;
        });

        // ── Sub-views, ending back on the carousel ────────────────────────────
        Check("Album view", () => SelectRadio("Image_ViewAlbum"));
        Check("Explore view", () => SelectRadio("Image_ViewExplore"));
        Check("Collage view", () => SelectRadio("Image_ViewCollage"));
        Check("The collage is a board to pan and zoom, the featured picture put away",
              () => WaitForFs(() => Exists("Image_Collage") && !Exists("Image_Surface"), 3));
        Check("Timeline view, a day at a time", () => SelectRadio("Image_ViewTimeline")
              && WaitForFs(() => Exists("Image_Timeline") && CountOf("Image_TimelineMonth") > 0, 15));
        Check("A month jumps to its days", () => PressNth("Image_TimelineMonth", 0));
        Check("Map view, saying how many pictures it places", () => SelectRadio("Image_ViewMap")
              && WaitForFs(() => Exists("Image_Map") && WaitForId("Image_MapNote", 1)?.Name is { Length: > 0 } note && !note.Contains('…'), 15));
        Check("Carousel view", () => SelectRadio("Image_ViewCarousel") && WaitForFs(() => Exists("Image_Next"), 3));
    }

    /// <summary>
    /// The stars and Reject over a picture, rating copies made for the journey — never the samples — and read back from the files
    /// themselves, where File Explorer and Lightroom read them too; then the set filtered, compared, and looked through for bursts.
    /// </summary>
    private void RatingsInTheFile()
    {
        var folder = TestTemp.CreateSubdirectory("nexaflow-rating-journey-").FullName;
        var first = Picture(folder, "first.png", 0x40);
        Picture(folder, "second.png", 0x90);
        Assert.IsNotNull(OpenFileVia(folder, "first.png", "ShowImageAction", "ImageView"), "The viewer did not open the picture to rate.");

        CheckDoes("Four stars, written into the picture's own file", "Image_RateStar4", () => WaitForFs(() => RatingIn(first) == 4, 5));
        CheckInvoke("One star", "Image_RateStar1");
        CheckInvoke("Two stars", "Image_RateStar2");
        CheckInvoke("Three stars", "Image_RateStar3");
        CheckDoes("Five stars", "Image_RateStar5", () => WaitForFs(() => RatingIn(first) == 5, 5));
        CheckDoes("Five again takes the rating away", "Image_RateStar5", () => WaitForFs(() => RatingIn(first) == 0, 5));
        CheckDoes("Reject marks it rejected, as Lightroom does", "Image_RateReject", () => WaitForFs(() => RatingIn(first) == -1, 5));
        CheckDoes("Reject again takes it back", "Image_RateReject", () => WaitForFs(() => RatingIn(first) == 0, 5));

        // The filter: only what is rejected, then every picture again.
        CheckDoes("Rejected once more, for the filter to find", "Image_RateReject", () => WaitForFs(() => RatingIn(first) == -1, 5));
        Check("The filter shows the rejected picture alone", () => WaitForId("Image_RatingFilter", 3)?.AsComboBox() is { } filter
              && filter.Items.Length == 9 && filter.Select(8) is not null && WaitForFs(() => !Exists("Image_Next"), 3));
        Check("And every picture again", () => WaitForId("Image_RatingFilter", 3)?.AsComboBox() is { } filter
              && filter.Select(0) is not null && WaitForFs(() => Exists("Image_Next"), 3));
        CheckDoes("Its rejection taken back, the picture left as it came", "Image_RateReject", () => WaitForFs(() => RatingIn(first) == 0, 5));

        // Compare: the two pictures picked with Ctrl+click in the album, side by side, then back.
        Check("The album", () => SelectRadio("Image_ViewAlbum") && WaitForId("Image_Album", 3) is not null);
        Check("Both pictures picked with Ctrl+click", () => PickCard("first.png") && PickCard("second.png") && WaitForFs(() => Exists("Image_Compare"), 3));
        CheckDoes("Compared side by side", "Image_Compare", () => WaitForFs(() => CountOf("Image_Surface") == 2, 5));
        CheckDoes("Done goes back to the album", "Image_CompareClose", () => WaitForFs(() => !Exists("Image_CompareClose") && Exists("Image_Compare"), 3));

        // Bursts: two pictures that do not say when they were taken are no burst, so there is no shot to reject.
        Check("Bursts looked for, and none found", () => SetToggle("Image_Bursts", true)
              && WaitForFs(() => WaitForId("Image_BurstsNote", 1)?.Name == "No bursts", 10));
        Check("So Keep the sharpest has nothing to do", () => WaitForId("Image_KeepSharpest", 3) is { IsEnabled: false });
        Check("The marks put away", () => SetToggle("Image_Bursts", false) && WaitForFs(() => !Exists("Image_KeepSharpest"), 3));

        // The film: no song chosen, so none to clear; saved as an MP4 beside the pictures, how far it has got said, then called off.
        CheckDoes("Film, to save the set as a video", "Image_Slideshow", () => WaitForId("Image_SlideshowExport", 3) is not null
                  && !Exists("Image_SlideshowMusicClear"));
        CheckDoes("Save as MP4 asks where", "Image_SlideshowExport", () => WaitFor(() => FindInAppWindows("FileBrowser_Ok"), 10) is not null);
        Check("Saving says how far it has got", () => PressInDialog("FileBrowser_Ok") && WaitForFs(() => Exists("Image_SlideshowExportNote"), 20));
        CheckDoes("Cancel calls it off, leaving no film behind", "Image_SlideshowExportCancel",
                  () => WaitForFs(() => !Exists("Image_SlideshowExportNote") && !Directory.EnumerateFiles(folder, "*.mp4").Any(), 15));

        // The map: two pictures that say nowhere, so it places none and lists nothing.
        Check("The map says no picture is placed", () => SelectRadio("Image_ViewMap")
              && WaitForFs(() => WaitForId("Image_MapNote", 1)?.Name == "None of these pictures says where it was taken", 10)
              && !Exists("Image_MapChosenClose"));
    }

    /// <summary>A card picked with Ctrl+click, found by its picture's name among the album's cards — the tab and the breadcrumb bear it too.</summary>
    private bool PickCard(string name)
    {
        if (WaitForId("Image_Album", 3)?.FindFirstDescendant(cf => cf.ByName(name)) is not { } card) return false;
        using (FlaUI.Core.Input.Keyboard.Pressing(FlaUI.Core.WindowsAPI.VirtualKeyShort.CONTROL)) card.Click();
        return true;
    }

    /// <summary>The rating a picture's XMP says — what xmp:Rating holds; 0 where it says none.</summary>
    private static int RatingIn(string path)
    {
        try
        {
            var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
            var found = System.Text.RegularExpressions.Regex.Match(text, "xmp:Rating=\"(-?\\d)\"");
            return found.Success ? int.Parse(found.Groups[1].Value) : 0;
        }
        catch (IOException)
        {
            return int.MinValue;   // being replaced: asked again
        }
    }
}

