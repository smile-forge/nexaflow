using System.Text.Json.Nodes;

using Nexaflow.Features.Audio.ViewModels;

namespace Nexaflow.Tests.Agent;

/// <summary>
/// The agent on the audio player, on two tracks of the <c>audio</c> samples: what the model is told of the queue, and that each tool
/// drives the player as its buttons do. Where something is to be played it is a silent track written for the test, at no volume.
/// </summary>
[TestClass]
[DoNotParallelize]
[CoversNode("audio-ai-act")]
public class AudioAgentTests
{
    private static AudioViewModel ModelOf(OpenedPage page) => (AudioViewModel)page.ViewModel;

    /// <summary>A track of ten seconds of nothing: long enough to move about in, and silent whatever the volume.</summary>
    private static PageSample Silence()
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("agent-").FullName, "silence.wav");
        const int rate = 8000, seconds = 10, bytes = rate * seconds * 2;
        using (var wav = new BinaryWriter(File.Create(path)))
        {
            wav.Write("RIFF"u8);
            wav.Write(36 + bytes);
            wav.Write("WAVEfmt "u8);
            wav.Write(16);
            wav.Write((short)1);
            wav.Write((short)1);
            wav.Write(rate);
            wav.Write(rate * 2);
            wav.Write((short)2);
            wav.Write((short)16);
            wav.Write("data"u8);
            wav.Write(bytes);
            wav.Write(new byte[bytes]);
        }
        return new PageSample("Audio", new Dictionary<string, string> { ["paths"] = path });
    }

    /// <summary>The page's player turned right down, before anything is played through it.</summary>
    private static AudioViewModel Hushed(OpenedPage page)
    {
        var player = ModelOf(page);
        player.Volume = 0;
        return player;
    }

    private static void NeedsSomethingToPlayThrough(PageAgentRun run)
    {
        if (run.AnswerToStep(0).Contains("could not be", StringComparison.Ordinal) || run.AnswerToStep(0).Contains("couldn't be", StringComparison.Ordinal))
            Assert.Inconclusive("this machine has nothing to play sound through");
    }

    [TestMethod]
    [AgentCovers("context:Audio")]
    [CoversNode("audio-ai-context")]
    public void TheModelIsToldTheTrackAndItsPlaceInTheQueue() => AgentTest.OnUi(PageSamples.Audio(), async page =>
    {
        var asked = await page.AskAsync("What is this?", ModelPlays.Answering("A tone."));

        var told = asked.Instructions();
        StringAssert.Contains(told, page.Context.Trim(), "the request holds what the page says of itself, whole");
        StringAssert.Contains(told, "tone_mono");
        StringAssert.Contains(told, "(track 1 of 2)");
        StringAssert.Contains(told, "paused");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/read_now_playing")]
    [CoversNode("audio-ai-act-read-now-playing")]
    public void ReadNowPlaying_GivesTheStateThePageShows() => AgentTest.OnUi(PageSamples.Audio(), async page =>
    {
        var run = await page.CalledAsync("read_now_playing");

        run.AssertCalledOnce("read_now_playing");
        var answer = run.AnswerToStep(0);
        StringAssert.Contains(answer, "State: paused");
        StringAssert.Contains(answer, "tone_mono");
        StringAssert.Contains(answer, $"Position: {ModelOf(page).PositionText} / {ModelOf(page).DurationText}");
        StringAssert.Contains(answer, "Queue: track 1 of 2");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/next_track")]
    [AgentCovers("tool:Audio/previous_track")]
    [CoversNode("audio-ai-act-next-track")]
    [CoversNode("audio-ai-act-previous-track")]
    public void NextAndPrevious_MoveThroughTheQueue_AndStopAtItsEnds() => AgentTest.OnUi(PageSamples.Audio(), async page =>
    {
        var next = await page.CalledAsync("next_track");

        next.AssertCalledOnce("next_track");
        StringAssert.Contains(next.AnswerToStep(0), "track 2 of 2");
        StringAssert.EndsWith(ModelOf(page).GetSecurityContext(), "tone_stereo.wav");
        StringAssert.Contains(page.Context, "tone_stereo");
        StringAssert.Contains((await page.CalledAsync("next_track")).AnswerToStep(0), "Already at the last track");

        var back = await page.CalledAsync("previous_track");

        back.AssertCalledOnce("previous_track");
        StringAssert.Contains(back.AnswerToStep(0), "track 1 of 2");
        StringAssert.EndsWith(ModelOf(page).GetSecurityContext(), "tone_mono.wav");
        StringAssert.Contains((await page.CalledAsync("previous_track")).AnswerToStep(0), "Already at the first track");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/control_playback")]
    [CoversNode("audio-ai-act-control-playback")]
    public void ControlPlayback_StartsPausesAndStopsThePlayer() => AgentTest.OnUi(Silence(), async page =>
    {
        var player = Hushed(page);

        var started = await page.CalledAsync("control_playback", new JsonObject { ["action"] = "play" });
        NeedsSomethingToPlayThrough(started);

        started.AssertCalledOnce("control_playback");
        Assert.IsTrue(player.IsPlaying);
        StringAssert.Contains(page.Context, "playing");

        StringAssert.Contains((await page.CalledAsync("control_playback", new JsonObject { ["action"] = "pause" })).AnswerToStep(0), "Playback paused");
        Assert.IsFalse(player.IsPlaying);
        StringAssert.Contains((await page.CalledAsync("control_playback", new JsonObject { ["action"] = "toggle" })).AnswerToStep(0), "Playback playing");
        Assert.IsTrue(player.IsPlaying);
        StringAssert.Contains((await page.CalledAsync("control_playback", new JsonObject { ["action"] = "stop" })).AnswerToStep(0), "Playback stopped");
        Assert.IsFalse(player.IsPlaying);
        Assert.AreEqual(TimeSpan.Zero, player.Position);

        StringAssert.Contains((await page.CalledAsync("control_playback", new JsonObject { ["action"] = "rewind" })).AnswerToStep(0), "Unknown action");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/control_playback")]
    [CoversNode("audio-ai-act-control-playback")]
    public void ControlPlayback_SaysWhenATrackCouldNotBeStarted() => UiTurns.OnUi(async () =>
    {
        var broken = Path.Combine(TestTemp.CreateSubdirectory("agent-").FullName, "broken.wav");
        File.WriteAllText(broken, "not a recording");
        using var page = await OpenedPage.OpenAsync(new PageSample("Audio", new Dictionary<string, string> { ["paths"] = broken }));
        Hushed(page);

        var run = await page.CalledAsync("control_playback", new JsonObject { ["action"] = "play" });

        StringAssert.Contains(run.AnswerToStep(0), "could not be started");
        Assert.IsFalse(ModelOf(page).IsPlaying);
    });

    [TestMethod]
    [AgentCovers("tool:Audio/seek")]
    [CoversNode("audio-ai-act-seek")]
    public void Seek_MovesThePlayhead() => AgentTest.OnUi(Silence(), async page =>
    {
        var player = Hushed(page);

        var run = await page.CalledAsync("seek", new JsonObject { ["position"] = "0:04" });
        NeedsSomethingToPlayThrough(run);

        run.AssertCalledOnce("seek");
        Assert.AreEqual(4, player.Position.TotalSeconds, 0.1);
        StringAssert.Contains(run.AnswerToStep(0), $"Seeked to {player.PositionText}");
        Assert.IsFalse(player.IsPlaying, "moving about starts nothing");
        StringAssert.Contains((await page.CalledAsync("seek", new JsonObject { ["position"] = "later" })).AnswerToStep(0), "Couldn't read a position");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/listen_to_track")]
    [CoversNode("audio-ai-act-listen")]
    public void ListenToTrack_HandsAModelThatHearsTheStretchAsked_AndIsNotOfferedToOneThatDoesNot() => AgentTest.OnUi(Silence(), async page =>
    {
        (await page.CalledAsync("listen_to_track")).AssertNotOffered("listen_to_track");   // it cannot hear, and there is no speech model

        var run = await page.AskAsync("Use listen_to_track.",
                                      ModelPlays.Calling(new ScriptedToolCall("listen_to_track", new JsonObject { ["start"] = "2", ["seconds"] = "3" })),
                                      hearsSound: true);

        run.AssertCalledOnce("listen_to_track");
        StringAssert.Contains(run.AnswerToStep(0), "Attached 3 s of \"silence");
        Assert.IsTrue(run.Model.Conversations[1].Any(message => message.Attachments is { Count: > 0 }), "the recording rides the turn after the call");
        Assert.AreEqual(TimeSpan.Zero, ModelOf(page).Position, "hearing a stretch moves nothing on the page");
    });

    // ── The same as the user ──────────────────────────────────────────────────

    [TestMethod]
    [AgentCovers("action:Audio/Audio_Next")]
    [AgentCovers("action:Audio/Audio_Previous")]
    [CoversNode("audio-ai-act-next-track")]
    public void NextAndPrevious_LeaveThePlayerAsItsButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(PageSamples.Audio());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Audio());

        byHand.Press("Audio_Next");
        await byHand.SettleUntilAsync(() => byHand.ViewModel.IsContextReady, "the next track is read");
        await byAgent.CalledAsync("next_track");
        Assert.AreEqual(byHand.Context, byAgent.Context);

        byHand.Press("Audio_Previous");
        await byHand.SettleUntilAsync(() => byHand.ViewModel.IsContextReady, "the track before is read");
        await byAgent.CalledAsync("previous_track");
        Assert.AreEqual(byHand.Context, byAgent.Context);
    });

    [TestMethod]
    [AgentCovers("action:Audio/Audio_PlayPause")]
    [AgentCovers("action:Audio/Audio_Stop")]
    [CoversNode("audio-ai-act-control-playback")]
    public void PlayingAndStopping_LeaveThePlayerAsItsButtonsDo() => UiTurns.OnUi(async () =>
    {
        using var byHand  = await OpenedPage.OpenAsync(Silence());
        using var byAgent = await OpenedPage.OpenAsync(Silence());
        Hushed(byHand);
        Hushed(byAgent);

        NeedsSomethingToPlayThrough(await byAgent.CalledAsync("control_playback", new JsonObject { ["action"] = "play" }));
        byHand.Press("Audio_PlayPause");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).IsPlaying, "the button plays");
        Assert.AreEqual(byHand.Context, byAgent.Context);

        byHand.Press("Audio_Stop");
        await byAgent.CalledAsync("control_playback", new JsonObject { ["action"] = "stop" });
        Assert.AreEqual(byHand.Context, byAgent.Context);
        Assert.AreEqual(ModelOf(byHand).Position, ModelOf(byAgent).Position);
    });
}
