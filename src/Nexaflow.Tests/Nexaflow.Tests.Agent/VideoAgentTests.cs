using System.Text.Json.Nodes;

using Nexaflow.Features.Video.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the video page, on <c>video-formats/pattern.mkv</c> of the shared samples: what the model is told of the video, that it
/// can read its facts and see its frame, and that it moves the playhead only with the user's approval. Nothing is played.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("video-ai-act")]
public class VideoAgentTests
{
    private static VideoViewModel ModelOf(OpenedPage page) => (VideoViewModel)page.ViewModel;

    [TestMethod]
    [AgentCovers("context:Video")]
    [CoversNode("video-ai-context")]
    public void TheModelIsToldTheVideoAndWhereItStands() => AgentTest.OnUi(PageSamples.Video(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A test pattern."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "\"pattern.mkv\"");
        StringAssert.Contains(told, ModelOf(page).MediaInfo!.Summary!);
        StringAssert.Contains(told, "paused at 0:00");
    });

    [TestMethod]
    [AgentCovers("tool:Video/get_media_info")]
    [CoversNode("video-ai-act-get-media-info")]
    public void GetMediaInfo_GivesTheFactsTheInfoPanelShows() => AgentTest.OnUi(PageSamples.Video(), async page =>
    {
        var run = await page.CalledAsync("get_media_info");

        run.AssertCalledOnce("get_media_info");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "File: pattern.mkv");
        StringAssert.Contains(answer, "Container: MKV");
        StringAssert.Contains(answer, $"Duration: {ModelOf(page).DurationDisplay}");
        var row = ModelOf(page).InfoSections.First().Rows.First();
        StringAssert.Contains(answer, $"{row.ReportLabel}: {row.ReportValue}");
    });

    [TestMethod]
    [AgentCovers("tool:Video/seek")]
    [CoversNode("video-ai-act-seek")]
    public void Seek_MovesThePlayheadOnceTheUserAllows_BeforeAnythingHasPlayed() => AgentTest.OnUi(PageSamples.Video(), async page =>
    {
        var video = ModelOf(page);
        Assert.IsTrue(video.DurationSeconds > 0, "the sample is a video that can be moved about in");

        await page.CalledAsync("seek", new JsonObject { ["seconds"] = 1 }, approver: new RecordingApprover { BatchResult = false });
        Assert.AreEqual(0, video.PositionSeconds, "a declined seek moves nothing");

        var run = await page.CalledAsync("seek", new JsonObject { ["seconds"] = 3600 });

        run.AssertCalledOnce("seek");
        Assert.AreEqual(1, run.Approver.BatchRequests);
        await page.SettleUntilAsync(() => video.PositionDisplay == video.DurationDisplay, "asked past the end, the video stands at its end");
        StringAssert.Contains(run.AnswerToStep(0), $"Moved playback to {video.DurationDisplay}");
        Assert.IsFalse(video.IsPlaying, "moving about starts nothing");
        StringAssert.Contains((await page.CalledAsync("get_media_info")).AnswerToStep(0), $"Position: {video.DurationDisplay} (paused)");
        StringAssert.Contains((await page.CalledAsync("seek", new JsonObject { ["seconds"] = "soon" })).AnswerToStep(0), "Provide 'seconds'");
    });

    [TestMethod]
    [AgentCovers("tool:Video/video_capture_frame")]
    [CoversNode("video-ai-act-video-capture-frame")]
    public void VideoCaptureFrame_ShowsTheModelTheFrameThePlayheadIsOn() => AgentTest.OnUi(PageSamples.Video(), async page =>
    {
        (await page.CalledAsync("video_capture_frame")).AssertNotOffered("video_capture_frame");   // it cannot see pictures

        var run = await page.CalledAsync("video_capture_frame", seesPictures: true);

        run.AssertCalledOnce("video_capture_frame");
        StringAssert.Contains(run.AnswerToStep(0), "A frame from \"pattern.mkv\" at 0:00");
        Assert.IsTrue(run.Model.Conversations[1].Any(message => message.Attachments is { Count: > 0 }), "the frame rides the turn after the call");
    });

    private static Task<OpenedPage> Fresh() => OpenedPage.OpenAsync(PageSamples.Video());

    [TestMethod]
    [AgentCovers("tool:Video/video_playback")]
    [AgentCovers("action:Video/Video_PlayPause")]
    [AgentCovers("action:Video/Video_BigPlay")]
    [AgentCovers("action:Video/Video_ClickCatcher")]
    [CoversNode("video-ai-act-playback")]
    public void VideoPlayback_PlaysAndPauses_AsTheTransportAndTheSurfaceDo() => UiTurns.OnUi(async () =>
    {
        using var byAgent = await Fresh();
        var agent = ModelOf(byAgent);
        var before = byAgent.Context;
        foreach (var control in new[] { "Video_PlayPause", "Video_BigPlay", "Video_ClickCatcher" })
        {
            using var byHand = await Fresh();
            Assert.AreEqual(before, byHand.Context, "both pages start alike");
            byHand.Press(control);
            await byHand.SettleUntilAsync(() => ModelOf(byHand).IsPlaying, $"{control} plays the video");
            byHand.Press("Video_PlayPause");
            await byHand.SettleUntilAsync(() => !ModelOf(byHand).IsPlaying, "the button pauses it");
            Assert.IsTrue(ModelOf(byHand).HasPlayed);
        }

        (await byAgent.CalledAsync("video_playback", new JsonObject { ["action"] = "play" })).AssertCalledOnce("video_playback");
        await byAgent.SettleUntilAsync(() => agent.IsPlaying, "the tool plays the video");
        (await byAgent.CalledAsync("video_playback", new JsonObject { ["action"] = "pause" })).AssertCalledOnce("video_playback");
        await byAgent.SettleUntilAsync(() => !agent.IsPlaying, "the tool pauses it");
        Assert.IsTrue(agent.HasPlayed, "it has played, as after the buttons");

        (await byAgent.CalledAsync("video_playback", new JsonObject { ["action"] = "toggle" })).AssertCalledOnce("video_playback");
        await byAgent.SettleUntilAsync(() => agent.IsPlaying, "toggling starts it");
        (await byAgent.CalledAsync("video_playback", new JsonObject { ["action"] = "toggle" })).AssertCalledOnce("video_playback");
        await byAgent.SettleUntilAsync(() => !agent.IsPlaying, "and stops it");
        StringAssert.Contains((await byAgent.CalledAsync("video_playback", new JsonObject { ["action"] = "rewind" })).AnswerToStep(0), "Unknown action");
    });

    [TestMethod]
    [AgentCovers("tool:Video/video_playback")]
    [AgentCovers("action:Video/Video_StepBack")]
    [AgentCovers("action:Video/Video_StepForward")]
    [CoversNode("video-ai-act-playback")]
    public void VideoPlayback_StepsThePlayhead_AsTheStepButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand = await Fresh();
        using var byAgent = await Fresh();
        foreach (var page in new[] { byHand, byAgent })
        {
            page.Press("Video_PlayPause");
            await page.SettleUntilAsync(() => ModelOf(page).IsPlaying, "the video plays");
            page.Press("Video_PlayPause");
            await page.SettleUntilAsync(() => !ModelOf(page).IsPlaying, "and stops");
        }

        byHand.Press("Video_StepBack");
        byHand.Press("Video_StepForward");
        await byAgent.CalledAsync("video_playback", new JsonObject { ["action"] = "step_back" });
        await byAgent.CalledAsync("video_playback", new JsonObject { ["action"] = "step_forward" });
        await byHand.SettleUntilAsync(() => ModelOf(byHand).PositionSeconds == ModelOf(byAgent).PositionSeconds, "the tool leaves the playhead where the buttons do");
        Assert.AreEqual(ModelOf(byHand).IsPlaying, ModelOf(byAgent).IsPlaying);
        Assert.AreEqual(ModelOf(byHand).PositionDisplay, ModelOf(byAgent).PositionDisplay);
    });

    [TestMethod]
    [AgentCovers("tool:Video/video_set_sound")]
    [AgentCovers("action:Video/Video_Volume")]
    [AgentCovers("action:Video/Video_Mute")]
    [CoversNode("video-ai-act-set-sound")]
    public void VideoSetSound_SetsVolumeAndMute_AsTheSliderAndTheMuteButtonDo() => UiTurns.OnUi(async () =>
    {
        using var byHand = await Fresh();
        using var byAgent = await Fresh();

        byHand.Slide("Video_Volume", 40);
        byHand.Press("Video_Mute");
        var run = await byAgent.CalledAsync("video_set_sound", new JsonObject { ["volume"] = 40, ["muted"] = true });
        byAgent.Settle();

        run.AssertCalledOnce("video_set_sound");
        Assert.AreEqual(40, ModelOf(byHand).Volume);
        Assert.AreEqual(ModelOf(byHand).Volume, ModelOf(byAgent).Volume);
        Assert.AreEqual(ModelOf(byHand).IsMuted, ModelOf(byAgent).IsMuted);
        Assert.AreEqual(byHand.Context, byAgent.Context);
        await byAgent.CalledAsync("video_set_sound", new JsonObject { ["muted"] = false });
        Assert.IsFalse(ModelOf(byAgent).IsMuted, "unmuting by tool");
        StringAssert.Contains((await byAgent.CalledAsync("video_set_sound", new JsonObject { ["volume"] = 400 })).AnswerToStep(0), "0 to 100");
        StringAssert.Contains((await byAgent.CalledAsync("video_set_sound")).AnswerToStep(0), "Provide");
    });

    [TestMethod]
    [AgentCovers("tool:Video/video_set_speed")]
    [AgentCovers("action:Video/Video_Speed")]
    [AgentCovers("action:Video/Video_Speed_1x")]
    [AgentCovers("action:Video/Video_Speed_1_25x")]
    [AgentCovers("action:Video/Video_Speed_1_5x")]
    [AgentCovers("action:Video/Video_Speed_2x")]
    [CoversNode("video-ai-act-set-speed")]
    public void VideoSetSpeed_SetsThePlaybackSpeed_AsTheSpeedMenuDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand = await Fresh();
        using var byAgent = await Fresh();
        foreach (var (item, rate) in new[] { ("Video_Speed_2x", 2.0), ("Video_Speed_1_25x", 1.25), ("Video_Speed_1_5x", 1.5), ("Video_Speed_1x", 1.0) })
        {
            byHand.Press("Video_Speed");   // opens the menu, whose items run the command a menu item names
            ModelOf(byHand).SetSpeedCommand.Execute(rate.ToString(System.Globalization.CultureInfo.InvariantCulture));
            var run = await byAgent.CalledAsync("video_set_speed", new JsonObject { ["speed"] = rate });
            byAgent.Settle();

            run.AssertCalledOnce("video_set_speed");
            Assert.AreEqual(rate, ModelOf(byHand).PlaybackRate, $"{item} by hand");
            Assert.AreEqual(ModelOf(byHand).RateLabel, ModelOf(byAgent).RateLabel);
            Assert.AreEqual(byHand.Context, byAgent.Context);
        }
        StringAssert.Contains((await byAgent.CalledAsync("video_set_speed", new JsonObject { ["speed"] = 50 })).AnswerToStep(0), "Provide 'speed'");
    });

    [TestMethod]
    [AgentCovers("tool:Video/video_set_subtitles")]
    [AgentCovers("action:Video/Video_Subtitles")]
    [CoversNode("video-ai-act-set-subtitles")]
    public void VideoSetSubtitles_SaysWhenTheVideoHasNone_AsTheCaptionMenuOffersOnlyOff() => AgentTest.OnUi(PageSamples.Video(), async page =>
    {
        Assert.IsFalse(ModelOf(page).HasSubtitles, "the sample carries no subtitles");

        var answer = (await page.CalledAsync("video_set_subtitles")).AnswerToStep(0);

        StringAssert.Contains(answer, "no subtitle tracks");
        StringAssert.Contains((await page.CalledAsync("video_set_subtitles", new JsonObject { ["track"] = "English" })).AnswerToStep(0), "no subtitle tracks");
    });

    [TestMethod]
    [AgentCovers("tool:Video/video_go_to_scene")]
    [AgentCovers("action:Video/Video_Keyframe")]
    [CoversNode("video-ai-act-go-to-scene")]
    public void VideoGoToScene_JumpsAsTheStripDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand = await Fresh();
        using var byAgent = await Fresh();
        foreach (var page in new[] { byHand, byAgent })
            await page.SettleUntilAsync(() => ModelOf(page).Keyframes.Count > 1, "the strip has sampled scenes", turns: 400);

        var list = (await byAgent.CalledAsync("video_go_to_scene")).AnswerToStep(0);
        StringAssert.Contains(list, $"1. {ModelOf(byAgent).Keyframes[0].TimeLabel}");
        StringAssert.Contains(list, $"{ModelOf(byAgent).Keyframes.Count}. {ModelOf(byAgent).Keyframes[^1].TimeLabel}");

        byHand.PressOnRow("Video_Keyframe", row => ReferenceEquals(row, ModelOf(byHand).Keyframes[1]));
        await byHand.SettleUntilAsync(() => ModelOf(byHand).IsPlaying, "the thumbnail plays from its scene");

        var jump = new JsonObject { ["scene"] = 2 };
        await byAgent.AskedFirstAsync("video_go_to_scene", jump, () => !ModelOf(byAgent).IsPlaying);
        await byAgent.SettleUntilAsync(() => ModelOf(byAgent).IsPlaying, "the tool plays from the scene");
        Assert.AreEqual(ModelOf(byHand).HasPlayed, ModelOf(byAgent).HasPlayed);
        StringAssert.Contains((await byAgent.CalledAsync("video_go_to_scene", new JsonObject { ["scene"] = 999 })).AnswerToStep(0), "from 1 to");
    });

    [TestMethod]
    [AgentCovers("action:Video/Video_SeekBar")]
    [CoversNode("video-ai-act-seek")]
    public void SeekBar_MovesThePlayhead_AsTheSeekToolDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand = await Fresh();
        using var byAgent = await Fresh();

        var half = ModelOf(byHand).DurationSeconds / 2;
        Assert.IsTrue(half > 0, "the sample can be moved about in");
        byHand.Slide("Video_SeekBar", half);
        await byAgent.CalledAsync("seek", new JsonObject { ["seconds"] = half });
        byAgent.Settle();

        Assert.AreEqual(half, ModelOf(byHand).PositionSeconds, 0.001);
        Assert.AreEqual(ModelOf(byHand).PositionSeconds, ModelOf(byAgent).PositionSeconds);
        Assert.AreEqual(ModelOf(byHand).PositionDisplay, ModelOf(byAgent).PositionDisplay);
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("tool:Video/video_cut_out_frame")]
    [AgentCovers("action:Video/Video_CutOutFrame")]
    [CoversNode("video-ai-act-cut-out-frame")]
    public void VideoCutOutFrame_OpensTheFrameInThePictureEditor_AsTheButtonDoes_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        var (handRuntime, handWindow) = AgentTest.Windowed();
        using var byHand = await OpenedPage.OpenAsync(PageSamples.Video(), handRuntime);
        var (agentRuntime, agentWindow) = AgentTest.Windowed();
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Video(), agentRuntime);

        byHand.Press("Video_CutOutFrame");
        await byHand.SettleUntilAsync(() => handWindow.Tabs.Count == 1, "the button opens a tab", turns: 400);

        await byAgent.AskedFirstAsync("video_cut_out_frame", null, () => agentWindow.Tabs.Count == 0);
        await byAgent.SettleUntilAsync(() => agentWindow.Tabs.Count == 1, "the tool opens a tab", turns: 400);

        Assert.AreEqual(handWindow.Tabs[0].PageKind, agentWindow.Tabs[0].PageKind, "both open the picture editor");
        Assert.AreEqual("select", agentWindow.Tabs[0].PageParams!["tool"]);
        Assert.IsTrue(File.Exists(agentWindow.Tabs[0].PageParams!["path"]), "on the frame it saved");
    });

    [TestMethod]
    [AgentCovers("context:Video")]
    public void TheVideoToolsAreTheTransportsAndTheOnesThatLook() => AgentTest.OnUi(PageSamples.Video(), page =>
    {
        CollectionAssert.IsSubsetOf(new[]
        {
            "get_media_info", "seek", "video_playback", "video_set_sound", "video_set_speed", "video_set_subtitles", "video_go_to_scene", "video_cut_out_frame",
        }, page.Tools.Select(tool => tool.Name).ToArray());
        return Task.CompletedTask;
    });
}
