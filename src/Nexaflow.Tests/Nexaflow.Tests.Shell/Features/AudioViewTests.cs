using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Nexaflow.Features.Audio;
using Nexaflow.Features.Audio.Controls;
using Nexaflow.Features.Audio.ViewModels;
using Nexaflow.Features.Audio.Views;
using Nexaflow.Features.Common;
using Nexaflow.IO.Common;
using Nexaflow.Shell.Themes;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;
using Nexaflow.Visuals.Avalonia.Common.Viewing;

using NSubstitute;
using SkiaSharp;

using KeyModifiers = Nexaflow.Interaction.KeyModifiers;
using Nexaflow.Session;
using Avalonia.Media;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;

namespace Nexaflow.Tests.Shell.Features;

/// <summary>
/// The audio player as the Avalonia shell draws it, on the shell's own application and themes, with no audio device in the room:
/// every control its journey names carries its AutomationId where it shows; the drawers open and shut and leave the layout once
/// shut; the waveform seeks where it is pressed and scrubs as it is dragged; the keys drive the transport and the volume; a dragged
/// playlist row moves the queue and not what is playing; a cover is decoded at the size it is shown; and the context preview is a
/// fresh view of the page's own queue.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("audio-ui")]
public class AudioViewTests
{
    private static IShellServices Shell()
    {
        var shell = Substitute.For<IShellServices>();
        shell.RunOnUiAsync(Arg.Any<Action>()).Returns(call => Dispatcher.UIThread.InvokeAsync(call.Arg<Action>()).GetTask());
        return shell;
    }

    /// <summary>The player on the sample tracks — two of them, so the queue's own controls show.</summary>
    private static AudioViewModel Player() =>
        new(TestSampleData.Files("audio").ToList(), 0, Shell(), VirtualFileSystem.Instance, new AudioConfig(), HeadlessShell.Native.Sound, HeadlessShell.Songs);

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

    /// <summary>Turns the dispatcher, giving the reads off it a moment each turn, until <paramref name="done"/> holds.</summary>
    private static async Task Until(Window window, Func<bool> done, string because)
    {
        for (var turn = 0; turn < 300 && !done(); turn++)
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

    private static T Named<T>(Control root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    [TestMethod]
    public void TheViews_DrawTheirModels()
    {
        CollectionAssert.Contains(typeof(AudioView).GetCustomAttributes<ViewForAttribute>().Select(a => a.ModelType).ToArray(), typeof(AudioViewModel));
        Assert.AreEqual(typeof(PagePreview<AudioViewModel>), typeof(AudioContextPreview).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the shell finds the preview's view by the model the page hands it");
        Assert.AreEqual(typeof(AudioRemote), typeof(AudioMiniTransport).GetCustomAttribute<ViewForAttribute>()?.ModelType,
            "the chrome draws the background remote by the model the page registers");
    }

    [TestMethod]
    [CoversNode("audio-transport")]
    [CoversNode("audio-tageditor")]
    public void ThePlayer_CarriesTheIdsItsJourneyNames() => HeadlessShell.RunAsync(async () =>
    {
        var page = Player();
        var view = new AudioView(page);
        var window = Show(view);
        await Until(window, () => page.TagEditor is not null, "the first track's tags are read");

        CollectionAssert.IsSubsetOf(new[]
        {
            "AudioView", "Audio_PlaylistToggle", "Audio_BackgroundToggle", "Audio_TagsToggle", "Audio_LyricsToggle",
            "Audio_QueuePosition", "Audio_Waveform", "Audio_Position", "Audio_Previous", "Audio_PlayPause", "Audio_Stop", "Audio_Next",
            "Audio_Volume", "Audio_TagChangeArt", "Audio_TagRemoveArt", "Audio_TagSave",
        }, Ids(view).ToList());
        Assert.AreEqual("1 / 2", page.QueueText);

        page.TogglePlaylistCommand.Execute(null);
        page.TogglePanelCommand.Execute("Lyrics");
        Settle(window);
        var ids = Ids(view);
        Assert.IsTrue(ids.Contains("Audio_Playlist"), "the playlist drawer shows its queue");
        Assert.IsTrue(ids.Contains("Audio_LyricsEmpty"), "a tone has no lyrics, and the drawer says so");
        Assert.IsFalse(ids.Contains("Audio_TagSave"), "the lyrics take the drawer the tags were in");
        Assert.AreEqual(2, Named<ListBox>(view, "PlaylistList").ItemCount);

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("audio-tags-toggle")]
    [CoversNode("audio-playlist-toggle")]
    public void AShutDrawer_SlidesShut_ThenLeavesTheLayout_AndOpensAgain() => HeadlessShell.RunAsync(async () =>
    {
        var page = Player();
        var view = new AudioView(page);
        var window = Show(view);
        var side = Named<Border>(view, "SideDrawer");
        var playlist = Named<Border>(view, "PlaylistDrawer");
        Assert.IsTrue(side.IsVisible && side.Classes.Contains("open"), "the tags drawer starts open, as the page has it");
        Assert.IsFalse(playlist.IsVisible, "the playlist drawer starts shut, and takes no room");

        page.TogglePanelCommand.Execute("Tags");   // the open panel's own toggle shuts the drawer
        Settle(window);
        Assert.IsFalse(side.Classes.Contains("open"), "the drawer slides shut");
        await Until(window, () => !side.IsVisible, "once it has slid, it leaves the layout — and the keyboard's way round it");

        page.TogglePlaylistCommand.Execute(null);
        Settle(window);
        Assert.IsTrue(playlist.IsVisible && playlist.Classes.Contains("open"), "the playlist drawer is in the layout as it slides open");

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("audio-seek")]
    public void TheWaveform_SeeksWhereItIsPressed_AndScrubsWhileDragged() => HeadlessShell.Run(() =>
    {
        var waveform = new WaveformControl { Width = 400, Height = 64, Peaks = [0.2f, 0.8f, 0.5f] };
        var window = Show(new Border { Child = waveform, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                                       VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top });
        var seeks = new List<double>();
        waveform.SeekRequested += (_, fraction) => seeks.Add(fraction);

        Point At(double fraction) => waveform.TranslatePoint(new Point(400 * fraction, 32), window)!.Value;

        window.MouseMove(At(0.75));
        Assert.AreEqual(0, seeks.Count, "passing over it seeks nothing");

        window.MouseDown(At(0.75), MouseButton.Left);
        window.MouseMove(At(0.25), RawInputModifiers.LeftMouseButton);
        window.MouseMove(new Point(-50, 32), RawInputModifiers.LeftMouseButton);   // dragged past the start, the pointer held
        window.MouseUp(new Point(-50, 32), MouseButton.Left);
        window.MouseMove(At(0.5));

        Assert.AreEqual(3, seeks.Count, "the press, then each move while it is held; nothing once let go");
        Assert.AreEqual(0.75, seeks[0], 0.01);
        Assert.AreEqual(0.25, seeks[1], 0.01);
        Assert.AreEqual(0.0, seeks[2], "a drag past the start lands on the start");

        // To UI Automation it is a seek bar: a slider from the track's start to its end, set to seek.
        var peer = ControlAutomationPeer.CreatePeerForElement(waveform);
        Assert.AreEqual(AutomationControlType.Slider, peer.GetAutomationControlType());
        ((IRangeValueProvider)peer).SetValue(0.6);
        Assert.AreEqual(0.6, seeks[^1], 1e-9, "setting the slider seeks there");
        window.Close();
    });

    [TestMethod]
    [CoversNode("audio-volume")]
    [CoversNode("audio-next")]
    public void TheKeys_DriveTheVolumeAndTheQueue_ButNotATextBox() => HeadlessShell.RunAsync(async () =>
    {
        var page = Player();
        page.Volume = 0.5;
        var view = new AudioView(page);
        var window = Show(view);
        await Until(window, () => page.TagEditor is not null, "the first track's tags are read");

        Assert.IsTrue(view.ProcessKey(ConsoleKey.UpArrow, KeyModifiers.None));
        Assert.AreEqual(0.55, page.Volume, 1e-9);
        for (var i = 0; i < 20; i++) view.ProcessKey(ConsoleKey.UpArrow, KeyModifiers.None);
        Assert.AreEqual(1.0, page.Volume, "the volume stops at full");

        Assert.IsFalse(view.CanProcessKey(ConsoleKey.LeftArrow, KeyModifiers.Control), "there is no track before the first");
        Assert.IsTrue(view.ProcessKey(ConsoleKey.RightArrow, KeyModifiers.Control));
        await Until(window, () => page.QueueText == "2 / 2", "Ctrl+→ skips to the next track");
        Assert.IsFalse(view.CanProcessKey(ConsoleKey.RightArrow, KeyModifiers.Control), "nor one after the last");
        Assert.IsFalse(view.CanProcessKey(ConsoleKey.A, KeyModifiers.None), "a key the player has no use for is left to the shell");

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("audio-volume")]
    public void TheWheelOverTheVolume_StepsIt() => HeadlessShell.RunAsync(async () =>
    {
        var page = Player();
        page.Volume = 0.5;
        var view = new AudioView(page);
        var window = Show(view);
        await Until(window, () => page.TagEditor is not null, "the first track's tags are read");

        var slider = Named<Slider>(view, "VolumeSlider");
        var over = slider.TranslatePoint(new Point(slider.Bounds.Width / 2, slider.Bounds.Height / 2), window)!.Value;
        window.MouseMove(over);
        window.MouseWheel(over, new Vector(0, 1));
        Assert.AreEqual(0.55, page.Volume, 1e-9, "a notch up is a step up");
        window.MouseWheel(over, new Vector(0, -1));
        window.MouseWheel(over, new Vector(0, -1));
        Assert.AreEqual(0.45, page.Volume, 1e-9, "a notch down is a step down");

        window.Close();
        page.Dispose();
    });

    [TestMethod]
    [CoversNode("audio-playlist-reorder")]
    public void ARowDroppedInAGap_MovesThere_AndWhatIsPlayingStaysCurrent()
    {
        var page = new AudioViewModel(["a.mp3", "b.mp3", "c.mp3"], 0, Shell(), VirtualFileSystem.Instance, new AudioConfig(), HeadlessShell.Native.Sound, HeadlessShell.Songs);

        // The drop's gap counts the list as it stood: gap 3 is after the last row.
        page.ReorderCommand.Execute(new ReorderRequest(page.Playlist[0], 3));
        CollectionAssert.AreEqual(new[] { "b", "c", "a" }, page.Playlist.Select(p => p.Display).ToList());
        Assert.AreEqual("3 / 3", page.QueueText, "the playing track went with its row");

        page.ReorderCommand.Execute(new ReorderRequest(page.Playlist[1], 0));
        CollectionAssert.AreEqual(new[] { "c", "b", "a" }, page.Playlist.Select(p => p.Display).ToList());
        Assert.IsTrue(page.Playlist[2].IsCurrent);
        page.Dispose();
    }

    [TestMethod]
    [CoversNode("audio-albumart")]
    public void ACover_IsDecodedAtTheSizeItIsShown_AndOneThatWillNotDecodeShowsNothing() => HeadlessShell.Run(() =>
    {
        using var scan = new SKBitmap(1200, 1200);
        scan.Erase(SKColors.Orange);
        using var png = scan.Encode(SKEncodedImageFormat.Png, 100);

        var shown = CoverArtConverter.Instance.Convert(png.ToArray(), typeof(IImage), "240", System.Globalization.CultureInfo.InvariantCulture) as Bitmap;
        Assert.IsNotNull(shown);
        Assert.AreEqual(240, shown!.PixelSize.Width, "a big scan is not held whole for a small box");

        Assert.IsNull(CoverArtConverter.Instance.Convert(new byte[] { 1, 2, 3 }, typeof(IImage), "240", System.Globalization.CultureInfo.InvariantCulture));
        Assert.IsNull(CoverArtConverter.Instance.Convert(null, typeof(IImage), "240", System.Globalization.CultureInfo.InvariantCulture));
    });

    /// <summary>The words a control shows: the text of every text block on screen in it.</summary>
    private static List<string> Shown(Control root) =>
        root.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!).ToList();

    [TestMethod]
    [CoversNode("audio-ai-preview")]
    public void ThePreview_RemindsOfTheTrack_FreshEachTime_AndALineWithNothingToSayTakesNoRoom() => HeadlessShell.RunAsync(async () =>
    {
        var files = TestSampleData.Files("audio").ToList();
        var page = new AudioViewModel(files, 1, Shell(), VirtualFileSystem.Instance, new AudioConfig(), HeadlessShell.Native.Sound, HeadlessShell.Songs)
        {
            FileName = Path.GetFileName(files[1]),
            Title    = "Tone",
            Artist   = "Nexaflow",
        };

        var first = new AudioContextPreview((PagePreview<AudioViewModel>)page.CreateContextPreview());
        var second = new AudioContextPreview((PagePreview<AudioViewModel>)page.CreateContextPreview());
        Assert.AreNotSame(first, second, "a fresh control per selection; the last one was discarded");
        Assert.AreSame(page, first.DataContext, "it binds to the page's own now-playing state; it owns nothing of its own");

        var window = Show(first);
        var queue = files.Select(Path.GetFileNameWithoutExtension).OfType<string>().ToList();
        await Until(window, () => queue.All(Shown(first).Contains), "the whole queue is listed");
        CollectionAssert.IsSubsetOf(new[] { "Tone", "Nexaflow" }, Shown(first), "the track's own title and artist");
        CollectionAssert.DoesNotContain(Shown(first), page.FileName, "the panel's header names the file");
        Assert.AreEqual(queue[1], first.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("current")).Text,
                        "the current track is picked out");

        page.Title  = page.FileName;   // what an untagged track's title falls back to
        page.Artist = string.Empty;
        Settle(window);
        Assert.AreEqual(string.Empty, page.TagTitle);
        Assert.IsFalse(first.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Classes.Contains("line")),
                       "lines with nothing to say take no room");

        window.Close();
        page.Dispose();
    });
}
