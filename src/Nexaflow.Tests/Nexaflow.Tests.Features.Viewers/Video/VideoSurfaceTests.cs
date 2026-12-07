using Nexaflow.IO.Common;
using System;
using System.Collections.Generic;
using System.Linq;

using Nexaflow.Features.Common;
using Nexaflow.Features.Video.FileActions;
using Nexaflow.Features.Video.Models;
using Nexaflow.Features.Video.ViewModels;
using Nexaflow.Tests.Fixtures;
using NSubstitute;

namespace Nexaflow.Tests.Features.Video;

/// <summary>
/// The video tab before and around playback: the overlays that stand in for a picture that isn't running
/// yet, the controls that must survive being pressed before the engine exists, and the entry point that
/// opens a file.
/// <para>
/// The tab is constructed and painted before <c>LoadAsync</c> builds any libVLC engine, so every one of
/// these can be reached with <c>_mp</c> still null. That window is exactly where a video player throws, and
/// it needs no native device to test.
/// </para>
/// </summary>
[TestClass]
public class VideoSurfaceTests
{
    private static VideoViewModel Make() => new("clip.mp4", Substitute.For<IShellServices>(), VirtualFileSystem.Instance);

    /// <summary>Some bytes — enough to stand in for a decoded poster's PNG without a decoder; the view decodes it, not the page.</summary>
    private static byte[] Frame() => [0x89, (byte)'P', (byte)'N', (byte)'G'];

    private static KeyframeViewModel At(double seconds) =>
        new() { Position = TimeSpan.FromSeconds(seconds) };

    // ── Overlays ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("video-states")]
    public void ItOpensInTheLoadingState_AndAnErrorReplacesEveryAffordance()
    {
        var vm = Make();
        Assert.IsTrue(vm.IsLoading, "the placeholder shows while the engine builds and parses");
        Assert.IsFalse(vm.HasError);

        vm.IsLoaded = true;
        vm.IsLoading = false;
        Assert.IsTrue(vm.ShowBigPlayButton);

        vm.HasError = true;
        vm.ErrorMessage = "Could not open this file.";
        Assert.IsFalse(vm.ShowBigPlayButton, "an error card must not sit behind a play button that does nothing");
        Assert.IsFalse(vm.ShowPoster);
    }

    [TestMethod]
    [CoversNode("video-poster")]
    public void ThePosterCoversTheSurfaceOnlyUntilPlaybackHasStarted()
    {
        var vm = Make();
        vm.IsLoaded = true;
        Assert.IsFalse(vm.ShowPoster, "there is nothing to show until the first keyframe is decoded");

        vm.PosterPicture = Frame();
        Assert.IsTrue(vm.ShowPoster);

        vm.HasPlayed = true;
        Assert.IsFalse(vm.ShowPoster, "the still must get out of the way of the moving picture");
    }

    // ── Controls pressed before the engine exists ─────────────────────────────

    [TestMethod]
    [CoversNode("video-click-pause")]
    [CoversNode("video-playpause")]
    public void ClickingThePictureBeforeTheEngineIsUp_IsANoOp_NotACrash()
    {
        var vm = Make();   // the tab paints before LoadAsync builds anything

        vm.TogglePlayPauseCommand.Execute(null);

        Assert.IsFalse(vm.IsPlaying);
    }

    [TestMethod]
    [CoversNode("video-step")]
    public void SteppingBeforeTheEngineIsUp_IsANoOp_NotACrash()
    {
        var vm = Make();

        vm.StepForwardCommand.Execute(null);
        vm.StepBackCommand.Execute(null);

        Assert.AreEqual(0, vm.PositionSeconds);
    }

    [TestMethod]
    [CoversNode("video-scene-seek")]
    public void SeekingToASceneBeforeTheEngineIsUp_IsANoOp_NotACrash()
    {
        var vm = Make();
        vm.SeekToKeyframeCommand.Execute(At(30));
        vm.SeekToKeyframeCommand.Execute(null);

        Assert.AreEqual(0, vm.PositionSeconds);
    }

    [TestMethod]
    [CoversNode("video-scenestrip-toggle")]
    public void TheStripToggleCanBeOnWithNothingToShow()
    {
        var vm = Make();
        Assert.IsTrue(vm.IsSceneStripVisible, "the strip is on by default");
        Assert.IsFalse(vm.ShowSceneStrip, "but an empty strip would just be a grey bar");

        vm.Keyframes.Add(At(0));

        Assert.IsTrue(vm.ShowSceneStrip);
    }

    [TestMethod]
    [CoversNode("video-scene-current")]
    public void TheSceneThePlayheadIsIn_IsTheCurrentOne_WhereverThePlayheadIsMoved()
    {
        var vm = Make();
        vm.Keyframes.Add(At(5));
        vm.Keyframes.Add(At(15));
        vm.Keyframes.Add(At(25));

        vm.PositionSeconds = 17;
        Assert.AreSame(vm.Keyframes[1], vm.CurrentKeyframe, "the last still taken at or before the playhead");
        Assert.IsTrue(vm.Keyframes[1].IsCurrent);

        vm.PositionSeconds = 30;
        Assert.AreSame(vm.Keyframes[2], vm.CurrentKeyframe);
        Assert.IsFalse(vm.Keyframes[1].IsCurrent, "only one scene is lit at a time");

        vm.PositionSeconds = 0;
        Assert.AreSame(vm.Keyframes[0], vm.CurrentKeyframe, "before the first still, the first scene is the one coming");
    }

    // ── Info panel ────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("video-info-sections")]
    public void TheInfoPanelIsEmptyUntilTheMediaHasBeenParsed()
    {
        var vm = Make();

        Assert.IsNull(vm.MediaInfo, "there is nothing honest to list before libVLC has read the tracks");

        vm.MediaInfo = new MediaInfo
        {
            FileName = "clip.mp4",
            Summary = "1920×1080 H264, 00:00:10, AAC stereo",
            Sections = [new MediaInfoSection { Header = "Video", Rows = { new MediaInfoRow("Codec", "H264") } }],
        };

        Assert.AreEqual("Video", vm.MediaInfo.Sections.Single().Header);
        Assert.AreEqual("Codec", vm.MediaInfo.Sections.Single().Rows.Single().Label);
    }

    // ── Open action ───────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("video-open")]
    public async Task PlayVideo_OpensTheTabOnTheFileItWasInvokedOn()
    {
        var shell = Substitute.For<IShellServices>();
        var opened = new List<Dictionary<string, string>>();
        shell.When(s => s.OpenTab("Video", Arg.Any<Dictionary<string, string>>()))
             .Do(ci => opened.Add(ci.Arg<Dictionary<string, string>>()));

        Assert.IsTrue(await new ShowVideoAction(shell).PerformActionAsync(@"C:\clips\holiday.mp4"));

        Assert.AreEqual(@"C:\clips\holiday.mp4", opened.Single()["path"]);
    }

    [TestMethod]
    [CoversNode("video-open")]
    public async Task PlayVideo_OnASelection_OpensTheFirstRatherThanATabPerFile()
    {
        var shell = Substitute.For<IShellServices>();
        var opened = new List<Dictionary<string, string>>();
        shell.When(s => s.OpenTab("Video", Arg.Any<Dictionary<string, string>>()))
             .Do(ci => opened.Add(ci.Arg<Dictionary<string, string>>()));
        var action = new ShowVideoAction(shell);

        Assert.IsTrue(await action.PerformActionAsync([@"C:\clips\a.mp4", @"C:\clips\b.mkv"]));

        Assert.AreEqual(1, opened.Count, "two players competing for the audio device helps nobody");
        Assert.IsFalse(action.SupportsMultipleFiles);
        Assert.IsFalse(await action.PerformActionAsync([]));
    }
}
