using System.IO;
using System.Linq;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Tests.UIJourneys.Infrastructure;

namespace Nexaflow.Tests.UIJourneys.UxJourneys;

/// <summary>
/// The Video player does what it is for, end to end, on a clip that decodes — six frames of a test pattern. <b>Play Video</b> opens it
/// loaded, with the centre play button up and a seek bar as long as the clip; the scene strip holds the stills sampled across it, and
/// its toggle takes them away and brings them back; each speed picked is read back off the speed button; fullscreen opens its own
/// window and Escape leaves it; played, it runs without an engine error and the centre play button stands ready again.
/// <para>
/// Last, a container that holds no video: pressing play makes the engine try to decode it, and a fatal answer closes the tab with a
/// notice by design, so what is asserted after it is what holds either way — the app is still up.
/// </para>
/// Interactive desktop only — run with --filter "TestCategory=UI".
/// </summary>
[TestClass]
[CoversNode("video")]
public class VideoJourneyTests : UiJourneyTestBase
{
    private const string Clip = "pattern.mkv";

    [TestMethod]
    [CoversNode("video-ui")]
    [JourneyCovers("node:video-open")]
    [JourneyCovers("node:video-engine")]
    [JourneyCovers("node:video-keyframes")]
    public void A_clip_opens_loaded_its_stills_are_sampled_and_it_plays_to_its_end()
    {
        var view = OpenFileVia(TestSampleData.Path("video-formats"), Clip, "ShowVideoAction", "VideoView");
        Assert.IsNotNull(view, "VideoView did not open via the 'Play Video' action.");

        // ── Loaded ────────────────────────────────────────────────────────────
        Check("Loaded, it offers the centre play button", () => WaitForId("Video_BigPlay", 15) is not null);
        Check("The seek bar runs the clip's length", () =>
            WaitForFs(() => WaitForId("Video_SeekBar", 1)?.Patterns.RangeValue.PatternOrDefault is { } bar && bar.Maximum.Value > 0, 5));

        // ── The scene strip ───────────────────────────────────────────────────
        Check("The scene strip holds the stills sampled across the clip", () =>
            WaitForFs(() => CountOf("Video_Keyframe") is >= 1 and <= 32, 15));
        CheckDoes("The strip's toggle takes the stills away", "Video_SceneStripToggle", () => WaitForFs(() => CountOf("Video_Keyframe") == 0, 3));
        CheckDoes("and brings them back", "Video_SceneStripToggle", () => WaitForFs(() => CountOf("Video_Keyframe") >= 1, 5));

        // ── Transport ─────────────────────────────────────────────────────────
        CheckPresent("Volume slider", "Video_Volume");
        CheckInvoke("Step back", "Video_StepBack");
        CheckInvoke("Step forward", "Video_StepForward");
        CheckInvoke("Mute", "Video_Mute");
        CheckInvoke("Speed menu open", "Video_Speed");
        CheckInvoke("Speed menu close", "Video_Speed");
        foreach (var (id, label) in new[]
                 { ("Video_Speed_2x", "2×"), ("Video_Speed_1_5x", "1.5×"), ("Video_Speed_1_25x", "1.25×"), ("Video_Speed_1x", "1×") })
        {
            Check($"Speed {label} is picked from the menu", () => PickSpeed(id));
            Check($"The speed button reads {label}", () => WaitForFs(() => FindInAppWindows("Video_Speed")?.Name == label, 3));
        }
        CheckInvoke("Info-panel toggle", "Video_InfoToggle");
        CheckInvoke("Info-panel toggle (back)", "Video_InfoToggle");
        // Present only: pressing it opens the frame in an Artist tab, which would take the journey elsewhere.
        CheckPresent("Cut something out of this frame", "Video_CutOutFrame");
        CheckPresent("Picture click-catcher", "Video_ClickCatcher");

        CheckInvoke("Fullscreen toggle", "Video_Fullscreen");
        Check("Fullscreen opens its window, with the picture's click-catcher", () =>
            WaitForFs(() => FindInAppWindows("Video_FullscreenClickCatcher") is not null, 5));
        Check("Escape leaves fullscreen", LeaveFullScreen);

        // ── Played to its end ─────────────────────────────────────────────────
        // The clip is a quarter of a second, too short to catch playing; what holds once it has run is that the engine raised no error —
        // a fatal one closes the tab — and the player stands ready to play it again.
        CheckDoes("Played, it runs without an engine error and stands ready to play again", "Video_BigPlay", () =>
        {
            System.Threading.Thread.Sleep(1000);
            return WaitForId("VideoView", 1) is not null && WaitForId("Video_BigPlay", 5) is not null;
        });

        // ── A container with no video ─────────────────────────────────────────
        Check("A container with no video opens on the player", () =>
            OpenFileVia(TestSampleData.Path("video"), "minimal.mp4", "ShowVideoAction", "VideoView") is not null);
        CheckInvoke("Play / Pause on it", "Video_PlayPause");
        Check("The app survives pressing play on a file that cannot decode", () => !App.HasExited);

        AssertJourney();
    }

    /// <summary>Opens the speed menu and presses one of its entries.</summary>
    private bool PickSpeed(string entryId)
    {
        var speed = WaitForId("Video_Speed", 5);
        if (speed is null) return false;
        speed.AsButton().Invoke();
        Wait.UntilInputIsProcessed();

        var entry = WaitFor(() => FindInAppWindows(entryId), 4);
        if (entry is null) return false;
        entry.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return true;
    }

    /// <summary>
    /// Presses Escape in the fullscreen window and waits for it to go. If Escape did not land, the tab's own toggle is pressed instead,
    /// so a missed key never leaves a topmost window over the rest.
    /// </summary>
    private bool LeaveFullScreen()
    {
        Keyboard.Type(VirtualKeyShort.ESCAPE);
        Wait.UntilInputIsProcessed();
        if (WaitForFs(() => FindInAppWindows("Video_FullscreenClickCatcher") is null, 3)) return true;
        WaitForId("Video_Fullscreen", 2)?.AsButton().Invoke();
        Wait.UntilInputIsProcessed();
        return false;
    }
}
