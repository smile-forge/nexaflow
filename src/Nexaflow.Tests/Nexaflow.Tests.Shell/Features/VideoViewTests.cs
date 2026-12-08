using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Common;
using Nexaflow.Features.Video.Controls;
using Nexaflow.Features.Video.Rendering;
using Nexaflow.Features.Video.ViewModels;
using Nexaflow.Features.Video.Views;
using Nexaflow.IO.Common;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;
using SkiaSharp;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;
using Nexaflow.Session;
using Nexaflow.Features.Video.Models;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The video player as the Avalonia shell draws it, on the shell's own application and themes, with no video decoded: every control
/// its journey names carries its AutomationId where it shows; the picture paints the frames it is handed, fitted and on black, and
/// copies only a frame newer than the one it holds; the speed menu sets the rate and closes; fullscreen is a window of its own over
/// the same page; the keys drive the page; the scene the playhead is in is framed; a still is decoded at the size it is shown; and
/// the context preview is a fresh view of the page's own poster.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("video-ui")]
public class VideoViewTests
{
    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Action>()).GetTask());
        return shell;
    }

    /// <summary>A page on the sample clip, which is a container with nothing in it to decode.</summary>
    private static VideoViewModel Page() => new(TestSampleData.Files("video").First(), Shell(), VirtualFileSystem.Instance);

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

    private static HashSet<string> Ids(Control root) =>
        root.GetSelfAndVisualDescendants().OfType<Control>()
            .Where(c => c.IsEffectivelyVisible)
            .Select(AutomationProperties.GetAutomationId).OfType<string>().ToHashSet();

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static Button ById(Control root, string id) =>
        root.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetAutomationId(b) == id);

    /// <summary>Frames of one colour at one size, counted as they are copied.</summary>
    private sealed class SolidFrames(int width, int height, SKColor colour) : IVideoFrames
    {
        public long Displayed { get; set; } = 1;
        public int Copies { get; private set; }
        public int Width => width;
        public int Height => height;
        public event Action? FrameArrived;

        public void Arrive() { Displayed++; FrameArrived?.Invoke(); }

        public bool CopyLatest(IntPtr destination, int destinationStride, int w, int h, ref long seen)
        {
            if (seen == Displayed || w != width || h != height) return false;
            var pixel = unchecked((int)(uint)colour);   // BGRA in memory, as an SKColor's ARGB little-endian word is
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                    System.Runtime.InteropServices.Marshal.WriteInt32(destination, y * destinationStride + x * 4, pixel);
            seen = Displayed;
            Copies++;
            return true;
        }
    }

    [TestMethod]
    public void TheViews_DrawTheirModels()
    {
        Assert.AreEqual(typeof(VideoViewModel), typeof(VideoView).GetCustomAttribute<ViewForAttribute>()?.ModelType);
        Assert.AreEqual(typeof(PagePreview<VideoViewModel>), typeof(VideoContextPreview).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the shell finds the preview's view by the model the page hands it");
        Assert.AreEqual(typeof(GenerateVideoOptions), typeof(GenerateVideoOptionsView).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the New picker finds Gen Video's options by their model");
    }

    [TestMethod]
    [CoversNode("video-transport")]
    [CoversNode("video-click-pause")]
    public void ThePage_CarriesTheIdsItsJourneyNames() => HeadlessShell.Run(() =>
    {
        var page = Page();
        var view = new VideoView(page);
        var window = Show(view);

        CollectionAssert.IsSubsetOf(new[]
        {
            "VideoView", "Video_ClickCatcher", "Video_PlayPause", "Video_StepBack", "Video_StepForward", "Video_SeekBar", "Video_Mute",
            "Video_Volume", "Video_Speed", "Video_SceneStripToggle", "Video_InfoToggle", "Video_CutOutFrame", "Video_Fullscreen",
        }, Ids(view).ToList());
        Assert.IsFalse(Ids(view).Contains("Video_Subtitles"), "a file with no text tracks has no CC button");
        Assert.AreEqual("1×", ById(view, "Video_Speed").Content, "the speed button reads the rate it is on");

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("video-surface")]
    public void ThePicture_PaintsTheLatestFrame_FittedOnBlack_AndCopiesOnlyANewerOne() => HeadlessShell.Run(() =>
    {
        var frames = new SolidFrames(40, 10, SKColors.Red);
        var picture = new VideoPicture { Width = 200, Height = 200 };
        var window = Show(new Border
        {
            Child = picture,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
        });

        picture.Frames = frames;
        Settle(window);
        Assert.AreEqual(new PixelSize(40, 10), picture.PictureSize, "the frame on hand is copied as soon as the frames are given");
        Assert.AreEqual(1, frames.Copies);

        frames.FrameArrived += () => { };
        Dispatcher.UIThread.RunJobs();
        Assert.AreEqual(1, frames.Copies, "with nothing newer, nothing is copied");

        frames.Arrive();
        frames.Arrive();
        Settle(window);
        Assert.AreEqual(2, frames.Copies, "two frames arriving before the UI thread turns are one copy of the latest");

        using var shot = window.CaptureRenderedFrame()!;
        var at = picture.TranslatePoint(new Point(100, 100), window)!.Value;
        var bar = picture.TranslatePoint(new Point(100, 20), window)!.Value;
        Assert.AreEqual(SKColors.Red, Pixel(shot, at), "a 4:1 frame fills the middle of a square picture's width");
        Assert.AreEqual(SKColors.Black, Pixel(shot, bar), "and leaves black above and below it");

        picture.Frames = null;
        Settle(window);
        frames.Arrive();
        Dispatcher.UIThread.RunJobs();
        Assert.AreEqual(2, frames.Copies, "frames no longer bound are no longer heard");
        window.Close();
    });

    /// <summary>The colour at <paramref name="at"/> in a frame captured from the window, whichever byte order it was captured in.</summary>
    private static SKColor Pixel(WriteableBitmap shot, Point at)
    {
        using var buffer = shot.Lock();
        var word = (uint)System.Runtime.InteropServices.Marshal.ReadInt32(buffer.Address, (int)at.Y * buffer.RowBytes + (int)at.X * 4);
        byte first = (byte)word, second = (byte)(word >> 8), third = (byte)(word >> 16), alpha = (byte)(word >> 24);
        return buffer.Format == Avalonia.Platform.PixelFormat.Rgba8888
            ? new SKColor(first, second, third, alpha)
            : new SKColor(third, second, first, alpha);
    }

    /// <summary>Presses <paramref name="button"/> as UI Automation does: its Invoke, which clicks it.</summary>
    private static void Invoke(Button button) =>
        ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(button)).Invoke();

    [TestMethod]
    [CoversNode("video-speed")]
    public void TheSpeedMenu_SetsTheRate_TicksIt_AndClosesAsItIsPicked() => HeadlessShell.Run(() =>
    {
        var page = Page();
        var view = new VideoView(page);
        var window = Show(view);
        var speed = ById(view, "Video_Speed");
        var menu = (MenuFlyout)speed.Flyout!;
        MenuItem Entry(string id) => menu.Items.OfType<MenuItem>().Single(m => AutomationProperties.GetAutomationId(m) == id);

        Invoke(speed);
        Settle(window);
        Assert.IsTrue(menu.IsOpen, "the button opens its menu");
        Assert.IsTrue(Entry("Video_Speed_1x").IsChecked, "with the rate it is on ticked");
        Invoke(speed);
        Settle(window);
        Assert.IsFalse(menu.IsOpen, "and pressed again, closes it");

        // Picked, then the button pressed straight away: the menu closed itself as the entry ran, so the press opens it again.
        Invoke(speed);
        Settle(window);
        ((IInvokeProvider)ControlAutomationPeer.CreatePeerForElement(Entry("Video_Speed_2x"))).Invoke();
        Assert.IsFalse(menu.IsOpen, "picking a rate closes the menu at once");
        Invoke(speed);
        Settle(window);
        Assert.IsTrue(menu.IsOpen, "so the next press opens it, whatever has yet to run");

        Assert.AreEqual(2.0, page.PlaybackRate, 1e-9);
        Assert.AreEqual("2×", speed.Content, "the button reads the rate picked");
        Assert.IsTrue(Entry("Video_Speed_2x").IsChecked, "and the menu ticks it");
        Assert.IsFalse(Entry("Video_Speed_1x").IsChecked, "and only it");

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("video-subtitles")]
    public void TheSubtitleMenu_HoldsThePagesTracksBeforeItIsPressed_TheShownOneTicked() => HeadlessShell.Run(() =>
    {
        var page = Page();
        var view = new VideoView(page);
        var window = Show(view);
        var menu = (MenuFlyout)ById(view, "Video_Subtitles").Flyout!;
        List<MenuItem> Entries() => menu.Items.OfType<MenuItem>().ToList();

        page.SubtitleTracks.Clear();
        page.SubtitleTracks.Add(new SubtitleTrackOption(null, "Off") { IsShown = true });
        page.SubtitleTracks.Add(new SubtitleTrackOption("spu/3", "English"));
        Settle(window);
        CollectionAssert.AreEqual(new[] { "Off", "English" }, Entries().Select(e => e.Header).ToList(),
            "a menu with no entries will not open, so they are there before it is pressed");
        Assert.IsTrue(Entries().All(e => AutomationProperties.GetAutomationId(e) == "Video_SubtitleTrack"));
        Assert.IsTrue(Entries()[0].IsChecked);

        Entries()[1].Command!.Execute(Entries()[1].CommandParameter);
        Settle(window);
        Assert.IsTrue(Entries()[1].IsChecked, "the track picked is ticked");
        Assert.IsFalse(Entries()[0].IsChecked);

        window.Content = null;
        Assert.AreEqual(0, menu.Items.Count, "a bar out of its window lets the page's tracks go");
        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("video-fullscreen")]
    [CoversNode("video-fullscreen-toggle")]
    public void Fullscreen_IsAWindowOverTheSamePage_AndGoesWhenThePageLeavesIt() => HeadlessShell.Run(() =>
    {
        var page = Page();
        var view = new VideoView(page);
        var window = Show(view);

        page.ToggleFullScreenCommand.Execute(null);
        Settle(window);
        var fullScreen = window.OwnedWindows.OfType<FullScreenVideoWindow>().SingleOrDefault();
        Assert.IsNotNull(fullScreen, "fullscreen opens a window of its own, owned by the shell's");
        Assert.AreSame(page, fullScreen!.DataContext, "over the same page, painting the same frames");
        Assert.AreEqual(WindowState.FullScreen, fullScreen.WindowState);
        CollectionAssert.IsSubsetOf(new[] { "Video_FullscreenClickCatcher", "Video_PlayPause", "Video_Fullscreen" },
                                    Ids((Control)fullScreen.Content!).ToList(), "with the same transport bar");

        fullScreen.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
        Settle(window);
        Assert.IsFalse(page.IsFullScreen, "Esc leaves it");
        Assert.AreEqual(0, window.OwnedWindows.OfType<FullScreenVideoWindow>().Count(), "and the window goes");
        Assert.IsNull(fullScreen.DataContext, "letting go of the page, so nothing of it holds the closed window");

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("video-keys")]
    public void TheKeys_DriveThePage_AndLeaveTheRestToTheShell() => HeadlessShell.Run(() =>
    {
        var page = Page();
        var view = new VideoView(page);
        var window = Show(view);

        Assert.IsTrue(view.ProcessKey(ConsoleKey.DownArrow, KeyModifiers.None));
        Assert.AreEqual(95, page.Volume, "↓ steps the volume down");
        view.ProcessKey(ConsoleKey.UpArrow, KeyModifiers.None);
        Assert.AreEqual(100, page.Volume);

        view.ProcessKey(ConsoleKey.I, KeyModifiers.None);
        Assert.IsTrue(page.IsInfoPanelVisible, "I shows the info panel");

        Assert.IsTrue(view.CanProcessKey(ConsoleKey.Spacebar, KeyModifiers.None), "Space plays and pauses");
        Assert.IsTrue(view.CanProcessKey(ConsoleKey.RightArrow, KeyModifiers.None), "→ steps forward");
        Assert.IsFalse(view.CanProcessKey(ConsoleKey.Escape, KeyModifiers.None), "Esc is the shell's while the page is in its tab");
        Assert.IsFalse(view.CanProcessKey(ConsoleKey.F, KeyModifiers.Control), "a chord the player has no use for is left to the shell");
        Assert.IsFalse(view.CanProcessKey(ConsoleKey.A, KeyModifiers.None));

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("video-volume")]
    public void TheWheelOverTheVolume_StepsIt() => HeadlessShell.Run(() =>
    {
        var page = Page();
        page.Volume = 50;
        var view = new VideoView(page);
        var window = Show(view);

        var slider = Named<Slider>(view, "VolumeSlider");
        var over = slider.TranslatePoint(new Point(slider.Bounds.Width / 2, slider.Bounds.Height / 2), window)!.Value;
        window.MouseMove(over);
        window.MouseWheel(over, new Vector(0, 1));
        Assert.AreEqual(55, page.Volume, "a notch up is a step up");
        window.MouseWheel(over, new Vector(0, -1));
        window.MouseWheel(over, new Vector(0, -1));
        Assert.AreEqual(45, page.Volume, "a notch down is a step down");

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("video-scene-current")]
    public void TheSceneThePlayheadIsIn_IsFramedInTheStrip() => HeadlessShell.Run(() =>
    {
        var page = Page();
        var view = new VideoView(page);
        var window = Show(view);
        page.Keyframes.Add(new KeyframeViewModel { Position = TimeSpan.FromSeconds(0) });
        page.Keyframes.Add(new KeyframeViewModel { Position = TimeSpan.FromSeconds(10) });

        page.PositionSeconds = 12;
        Settle(window);

        var scenes = view.GetVisualDescendants().OfType<Button>().Where(b => AutomationProperties.GetAutomationId(b) == "Video_Keyframe").ToList();
        Assert.AreEqual(2, scenes.Count, "the strip shows once it has scenes");
        Assert.IsFalse(scenes[0].Classes.Contains("current"));
        Assert.IsTrue(scenes[1].Classes.Contains("current"), "the scene the playhead is in is framed");

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("video-keyframes")]
    public void AStill_IsDecodedAtTheSizeItIsShown_AndOneThatWillNotDecodeShowsNothing() => HeadlessShell.Run(() =>
    {
        using var frame = new SKBitmap(640, 360);
        frame.Erase(SKColors.Teal);
        using var png = frame.Encode(SKEncodedImageFormat.Png, 100);

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var whole = FramePictureConverter.Instance.Convert(png.ToArray(), typeof(Bitmap), null, culture) as Bitmap;
        Assert.AreEqual(640, whole?.PixelSize.Width);
        var small = FramePictureConverter.Instance.Convert(png.ToArray(), typeof(Bitmap), "320", culture) as Bitmap;
        Assert.AreEqual(320, small?.PixelSize.Width);

        Assert.IsNull(FramePictureConverter.Instance.Convert(new byte[] { 1, 2, 3 }, typeof(Bitmap), null, culture));
        Assert.IsNull(FramePictureConverter.Instance.Convert(null, typeof(Bitmap), null, culture));
    });

    [TestMethod]
    [CoversNode("video-ai-preview")]
    public void ThePreview_RemindsOfTheVideo_AndIsFreshEachTime() => HeadlessShell.Run(() =>
    {
        var page = Page();
        var first = new VideoContextPreview((PagePreview<VideoViewModel>)page.CreateContextPreview());
        var second = new VideoContextPreview((PagePreview<VideoViewModel>)page.CreateContextPreview());
        Assert.AreNotSame(first, second, "a fresh control per selection; the last one was discarded");
        Assert.AreSame(page, first.DataContext, "the preview binds to the page's own poster and duration");

        var window = Show(first);
        var shown = first.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();
        CollectionAssert.DoesNotContain(shown, page.FileName, "the panel's header names the file");
        CollectionAssert.DoesNotContain(shown, page.DurationDisplay, "no running time is claimed before the video has opened");

        window.Close();
        page.Dispose();
    });
}
