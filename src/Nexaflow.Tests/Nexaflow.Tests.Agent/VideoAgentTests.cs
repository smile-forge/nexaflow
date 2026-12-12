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
}
