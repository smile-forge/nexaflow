using Nexaflow.IO.Common;
using System;
using Nexaflow.Features.Common;            // IShellServices
using Nexaflow.Features.Video.Models;       // SubtitleTrackOption
using Nexaflow.Features.Video.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Video;

/// <summary>
/// Headless command/state logic behind the Video transport &amp; overlay buttons. The constructor builds no
/// libvlc engine (that happens in <c>LoadAsync</c>), and every pure-state command guards a null player — so
/// the toggles, the speed/rate state, the subtitle list and the derived visibility flags all run here
/// without a native device. The engine-bound commands (TogglePlayPause / Step / Mute / SeekToKeyframe /
/// LoadAsync / keyframe generation / frame capture) need a real MediaPlayer + decodable clip and are covered
/// by the UI journey instead.
/// </summary>
[TestClass]
public class VideoViewModelTests
{
    private static VideoViewModel Make()
        => new("clip.mp4", Substitute.For<IShellServices>(), VirtualFileSystem.Instance);

    [TestMethod]
    [CoversNode("video-infopanel-toggle")]
    public void ToggleInfoPanel_FlipsVisibility()
    {
        var vm = Make();
        Assert.IsFalse(vm.IsInfoPanelVisible);
        vm.ToggleInfoPanelCommand.Execute(null);
        Assert.IsTrue(vm.IsInfoPanelVisible);
        vm.ToggleInfoPanelCommand.Execute(null);
        Assert.IsFalse(vm.IsInfoPanelVisible);
    }

    [TestMethod]
    [CoversNode("video-scenestrip-toggle")]
    public void ToggleSceneStrip_FlipsVisibility_AndShowSceneStripFollowsKeyframes()
    {
        var vm = Make();
        Assert.IsTrue(vm.IsSceneStripVisible);   // default: strip on
        Assert.IsFalse(vm.HasKeyframes);
        Assert.IsFalse(vm.ShowSceneStrip);       // visible flag on, but no frames yet → hidden

        vm.Keyframes.Add(new KeyframeViewModel { Position = TimeSpan.FromSeconds(1) });
        Assert.IsTrue(vm.HasKeyframes);
        Assert.IsTrue(vm.ShowSceneStrip);        // now both true

        vm.ToggleSceneStripCommand.Execute(null);
        Assert.IsFalse(vm.IsSceneStripVisible);
        Assert.IsFalse(vm.ShowSceneStrip);       // toggled off even though frames exist
    }

    [TestMethod]
    [CoversNode("video-fullscreen-toggle")]
    [CoversNode("video-fullscreen")]
    public void ToggleFullScreen_FlipsState_AndExitForcesItOff()
    {
        var vm = Make();
        Assert.IsFalse(vm.IsFullScreen);
        vm.ToggleFullScreenCommand.Execute(null);
        Assert.IsTrue(vm.IsFullScreen);
        vm.ExitFullScreen();
        Assert.IsFalse(vm.IsFullScreen);
    }

    [TestMethod]
    [CoversNode("video-speed")]
    public void SetSpeed_UpdatesRateAndLabel_EngineSafe()
    {
        var vm = Make();

        vm.SetSpeedCommand.Execute("1.5");        // OnPlaybackRateChanged must not throw with no engine
        Assert.AreEqual(1.5, vm.PlaybackRate, 1e-9);
        Assert.AreEqual("1.5×", vm.RateLabel);

        vm.SetSpeedCommand.Execute("1");
        Assert.AreEqual(1.0, vm.PlaybackRate, 1e-9);
        Assert.AreEqual("1×", vm.RateLabel);      // exactly 1.0 renders as the bare "1×"
    }

    [TestMethod]
    [CoversNode("video-speed")]
    public void SetSpeed_IgnoresAFactorThatIsNoRate()
    {
        var vm = Make();
        vm.SetSpeedCommand.Execute("not-a-number");
        vm.SetSpeedCommand.Execute("0");
        Assert.AreEqual(1.0, vm.PlaybackRate, 1e-9);   // unchanged
    }

    [TestMethod]
    [CoversNode("video-subtitles")]
    public void RefreshSubtitleTracks_ListsOffFirst_EngineSafe()
    {
        var vm = Make();

        vm.RefreshSubtitleTracks();    // with no player, only "Off"
        Assert.AreEqual(1, vm.SubtitleTracks.Count);
        Assert.IsNull(vm.SubtitleTracks[0].Id);
        Assert.AreEqual("Off", vm.SubtitleTracks[0].Label);

        vm.RefreshSubtitleTracks();    // read again as the menu opens again, not added to
        Assert.AreEqual(1, vm.SubtitleTracks.Count);
    }

    [TestMethod]
    [CoversNode("video-subtitles")]
    public void SetSubtitle_WithoutEngine_IsANoOp()
    {
        var vm = Make();
        vm.SetSubtitleCommand.Execute(new SubtitleTrackOption(null, "Off"));
        vm.SetSubtitleCommand.Execute(new SubtitleTrackOption("3", "English"));
        vm.SetSubtitleCommand.Execute(null);
    }

    [TestMethod]
    [CoversNode("video-subtitles")]
    public void SetSubtitle_TicksThePickedTrack_AndOnlyIt()
    {
        var vm = Make();
        vm.SubtitleTracks.Add(new SubtitleTrackOption(null, "Off") { IsShown = true });
        vm.SubtitleTracks.Add(new SubtitleTrackOption("spu/3", "English"));

        vm.SetSubtitleCommand.Execute(vm.SubtitleTracks[1]);
        Assert.IsTrue(vm.SubtitleTracks[1].IsShown, "the track picked is the one ticked");
        Assert.IsFalse(vm.SubtitleTracks[0].IsShown, "and Off no longer is");

        vm.SetSubtitleCommand.Execute(vm.SubtitleTracks[0]);
        Assert.IsTrue(vm.SubtitleTracks[0].IsShown);
        Assert.IsFalse(vm.SubtitleTracks[1].IsShown);
    }

    [TestMethod]
    [CoversNode("video-volume")]
    public void Volume_RoundTrips_AndSetterIsEngineSafe()
    {
        var vm = Make();
        vm.Volume = 40;                            // OnVolumeChanged must not throw with no engine
        Assert.AreEqual(40, vm.Volume);
    }

    [TestMethod]
    [CoversNode("video-volume")]
    public void StepVolume_MovesItWithinNoneToFull()
    {
        var vm = Make();
        vm.StepVolume(VideoViewModel.VolumeStep);
        Assert.AreEqual(100, vm.Volume, "full stays full");
        vm.StepVolume(-VideoViewModel.VolumeStep);
        Assert.AreEqual(95, vm.Volume);
        for (var i = 0; i < 30; i++) vm.StepVolume(-VideoViewModel.VolumeStep);
        Assert.AreEqual(0, vm.Volume, "and silent stays silent");
    }

    [TestMethod]
    [CoversNode("video-scrubber")]
    public void PositionSeconds_RoundTrips_AndSeekSetterIsEngineSafe()
    {
        var vm = Make();
        vm.PositionSeconds = 12.5;                  // OnPositionSecondsChanged must not throw with no engine
        Assert.AreEqual(12.5, vm.PositionSeconds, 1e-9);
    }

    [TestMethod]
    [CoversNode("video-poster")]
    [CoversNode("video-states")]
    public void DerivedVisibility_ReflectsLoadedPlayingErrorState()
    {
        var vm = Make();
        Assert.IsFalse(vm.ShowBigPlayButton);      // not loaded yet
        Assert.IsFalse(vm.ShowPoster);

        vm.IsLoaded = true;
        Assert.IsTrue(vm.ShowBigPlayButton);       // loaded, not playing, no error
        Assert.IsFalse(vm.ShowPoster);             // still no poster image

        vm.IsPlaying = true;
        Assert.IsFalse(vm.ShowBigPlayButton);      // playing hides the centre affordance

        vm.IsPlaying = false;
        vm.HasError = true;
        Assert.IsFalse(vm.ShowBigPlayButton);      // an error hides it too
    }

    [TestMethod]
    [CoversNode("video-ai-context")]
    public void Context_DescribesFileAndState()
    {
        var vm = Make();
        StringAssert.Contains(vm.GetContext(), "clip.mp4");
    }
}
