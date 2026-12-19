using System.Text.Json.Nodes;

using Nexaflow.Features.Audio.ViewModels;
using NSubstitute;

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

    // ── What the player shows beside the transport ────────────────────────────

    /// <summary>A copy of a sample track in a folder of its own, which its tags can be written to.</summary>
    private static PageSample Writable()
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("agent-").FullName, "tone.wav");
        File.Copy(TestSampleData.Path("audio", "tone_mono.wav"), path);
        return new PageSample("Audio", new Dictionary<string, string> { ["paths"] = path });
    }

    private static string Picture() => TestSampleData.Files("images").First(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase));

    [TestMethod]
    [AgentCovers("tool:Audio/read_playlist")]

    [CoversNode("audio-ai-act-read-playlist")]
    public void ReadPlaylist_ListsTheQueueThePlaylistShows() => AgentTest.OnUi(PageSamples.Audio(), async page =>
    {
        var answer = (await page.CalledAsync("read_playlist")).AnswerToStep(0);

        var rows = ModelOf(page).Playlist;
        Assert.AreEqual(2, rows.Count);
        StringAssert.Contains(answer, $"1. {rows[0].Display} (current)");
        StringAssert.Contains(answer, $"2. {rows[1].Display}");
        Assert.IsFalse(answer.Contains($"{rows[1].Display} (current)"));
    });

    [TestMethod]
    [AgentCovers("tool:Audio/read_lyrics")]

    [CoversNode("audio-ai-act-read-lyrics")]
    public void ReadLyrics_GivesTheLinesThePanelShows_OrSaysThereAreNone() => UiTurns.OnUi(async () =>
    {
        using (var bare = await OpenedPage.OpenAsync(Silence()))
        {
            await bare.SettleUntilAsync(() => bare.ViewModel.IsContextReady, "the track is read");
            Assert.IsFalse(ModelOf(bare).Lyrics.HasLyrics);
            StringAssert.Contains((await bare.CalledAsync("read_lyrics")).AnswerToStep(0), "has no lyrics");
        }

        var sung = Silence();
        File.WriteAllText(Path.ChangeExtension(sung.Params["paths"], ".lrc"), "[00:01.00]first line\n[00:05.00]second line\n");
        using var page = await OpenedPage.OpenAsync(sung);
        await page.SettleUntilAsync(() => ModelOf(page).Lyrics.HasLyrics, "the lyrics are read");

        var answer = (await page.CalledAsync("read_lyrics")).AnswerToStep(0);

        StringAssert.Contains(answer, "Synced lyrics");
        StringAssert.Contains(answer, "[0:01] first line");
        StringAssert.Contains(answer, "[0:05] second line");
        Assert.AreEqual(ModelOf(page).Lyrics.Lines.Count, System.Text.RegularExpressions.Regex.Matches(answer, @"\[\d+:\d\d\] ").Count, "every line the panel lists");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/read_tags")]

    [CoversNode("audio-ai-act-read-tags")]
    public void ReadTags_GivesTheFieldsTheTagEditorShows() => AgentTest.OnUi(Writable(), async page =>
    {
        await page.SettleUntilAsync(() => ModelOf(page).TagEditor is not null, "the tags are read");
        var editor = ModelOf(page).TagEditor!;

        var answer = (await page.CalledAsync("read_tags")).AnswerToStep(0);

        StringAssert.Contains(answer, $"Title: {editor.Title}");
        StringAssert.Contains(answer, $"Artist: {editor.Artist}");
        StringAssert.Contains(answer, "Cover art: none");
        StringAssert.Contains(answer, "can be changed");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/play_track")]
    [AgentCovers("action:Audio/Audio_Playlist")]
    [CoversNode("audio-ai-act-play-track")]
    public void PlayTrack_PlaysARowOfTheQueue_AsTheRowDoes() => UiTurns.OnUi(async () =>
    {
        using var byHand = await OpenedPage.OpenAsync(PageSamples.Audio());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Audio());
        Hushed(byHand);
        Hushed(byAgent);

        var run = await byAgent.CalledAsync("play_track", new JsonObject { ["track"] = 2 });
        NeedsSomethingToPlayThrough(run);
        await byHand.SettleUntilAsync(() => byHand.ViewModel.IsContextReady, "the first track is read");
        ModelOf(byHand).PlayTrackCommand.Execute(ModelOf(byHand).Playlist[1]);
        await byHand.SettleUntilAsync(() => ModelOf(byHand).IsPlaying && byHand.ViewModel.IsContextReady, "the row plays its track");

        run.AssertCalledOnce("play_track");
        Assert.IsTrue(ModelOf(byAgent).IsPlaying);
        Assert.AreEqual(byHand.Context, byAgent.Context);
        StringAssert.Contains((await byAgent.CalledAsync("play_track", new JsonObject { ["track"] = 9 })).AnswerToStep(0), "from 1 to 2");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/set_player_options")]
    [AgentCovers("action:Audio/Audio_Volume")]
    [AgentCovers("action:Audio/Audio_BackgroundToggle")]
    [CoversNode("audio-ai-act-set-player-options")]
    public void SetPlayerOptions_SetsVolumeAndBackgroundPlay_AsTheSliderAndTheButtonDo() => UiTurns.OnUi(async () =>
    {
        using var byHand = await OpenedPage.OpenAsync(PageSamples.Audio());
        using var byAgent = await OpenedPage.OpenAsync(PageSamples.Audio());

        byHand.Slide("Audio_Volume", 0.4);
        byHand.Toggle("Audio_BackgroundToggle");
        var run = await byAgent.CalledAsync("set_player_options", new JsonObject { ["volume"] = 40, ["background_play"] = true });
        byAgent.Settle();

        run.AssertCalledOnce("set_player_options");
        Assert.AreEqual(0.4, ModelOf(byHand).Volume, 0.001);
        Assert.AreEqual(ModelOf(byHand).Volume, ModelOf(byAgent).Volume, 0.001);
        Assert.IsTrue(ModelOf(byHand).BackgroundPlay);
        Assert.AreEqual(ModelOf(byHand).BackgroundPlay, ModelOf(byAgent).BackgroundPlay);
        Assert.AreEqual(byHand.Context, byAgent.Context);
        StringAssert.Contains((await byAgent.CalledAsync("set_player_options", new JsonObject { ["volume"] = 400 })).AnswerToStep(0), "0 to 100");
        StringAssert.Contains((await byAgent.CalledAsync("set_player_options")).AnswerToStep(0), "Provide");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/edit_tags")]
    [AgentCovers("action:Audio/Audio_TagSave")]
    [AgentCovers("action:Audio/Audio_TagTitle")]
    [CoversNode("audio-ai-act-edit-tags")]
    public void EditTags_WritesTheTitleTheFieldAndSaveWrite_OnceTheUserAllows() => UiTurns.OnUi(async () =>
    {
        using var byHand = await OpenedPage.OpenAsync(Writable());
        using var byAgent = await OpenedPage.OpenAsync(Writable());
        foreach (var page in new[] { byHand, byAgent })
            await page.SettleUntilAsync(() => ModelOf(page).TagEditor is not null, "the tags are read");
        var before = ModelOf(byAgent).TagEditor!.Title;

        byHand.TypeInto("Audio_TagTitle", "Hum");
        byHand.Press("Audio_TagSave");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).TagEditor is { IsDirty: false } e && e.Title == "Hum", "Save writes the title");

        var answer = await byAgent.AskedFirstAsync("edit_tags", new JsonObject { ["title"] = "Hum", ["artist"] = "Nobody", ["year"] = "1999" },
                                                   () => ModelOf(byAgent).TagEditor!.Title == before && !ModelOf(byAgent).TagEditor!.IsDirty);
        await byAgent.SettleUntilAsync(() => ModelOf(byAgent).TagEditor is { IsDirty: false } e && e.Title == "Hum", "the tool writes the title");

        StringAssert.Contains(answer, "Saved the tags");
        Assert.AreEqual("Nobody", ModelOf(byAgent).TagEditor!.Artist);
        Assert.AreEqual("1999", ModelOf(byAgent).TagEditor!.Year);
        Assert.AreEqual(ModelOf(byHand).Title, ModelOf(byAgent).Title, "the page shows the new title as after Save");
        StringAssert.Contains((await byAgent.CalledAsync("edit_tags", new JsonObject { ["year"] = "soon" })).AnswerToStep(0), "whole number");
        StringAssert.Contains((await byAgent.CalledAsync("edit_tags")).AnswerToStep(0), "at least one tag");
    });

    [TestMethod]
    [AgentCovers("tool:Audio/edit_tags")]
    [AgentCovers("action:Audio/Audio_TagChangeArt")]
    [AgentCovers("action:Audio/Audio_TagRemoveArt")]
    [CoversNode("audio-ai-act-edit-tags")]
    public void EditTags_ChangesAndRemovesTheCoverArt_AsTheArtButtonsDo() => UiTurns.OnUi(async () =>
    {
        var pickers = Substitute.For<IFilePickers>();
        pickers.PickOpenFileAsync(default, default!, default, default, default).ReturnsForAnyArgs(Task.FromResult<string?>(Picture()));
        var (runtime, _) = AgentTest.Windowed(pickers: pickers);
        using var byHand = await OpenedPage.OpenAsync(Writable(), runtime);
        using var byAgent = await OpenedPage.OpenAsync(Writable());
        foreach (var page in new[] { byHand, byAgent })
            await page.SettleUntilAsync(() => ModelOf(page).TagEditor is not null, "the tags are read");

        byHand.Press("Audio_TagChangeArt");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).TagEditor!.IsDirty, "the picture is picked");
        byHand.Press("Audio_TagSave");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).AlbumArt is not null, "Save writes the cover");

        await byAgent.AskedFirstAsync("edit_tags", new JsonObject { ["art_path"] = Picture() }, () => ModelOf(byAgent).AlbumArt is null);
        await byAgent.SettleUntilAsync(() => ModelOf(byAgent).AlbumArt is not null, "the tool writes the cover");
        Assert.AreEqual(ModelOf(byHand).AlbumArt!.Length, ModelOf(byAgent).AlbumArt!.Length, "the same cover");
        StringAssert.Contains((await byAgent.CalledAsync("read_tags")).AnswerToStep(0), "Cover art: yes");

        byHand.Press("Audio_TagRemoveArt");
        byHand.Press("Audio_TagSave");
        await byHand.SettleUntilAsync(() => ModelOf(byHand).AlbumArt is null, "Remove art then Save takes it off");
        await byAgent.CalledAsync("edit_tags", new JsonObject { ["remove_art"] = true });
        await byAgent.SettleUntilAsync(() => ModelOf(byAgent).AlbumArt is null, "the tool takes it off");
        StringAssert.Contains((await byAgent.CalledAsync("edit_tags", new JsonObject { ["art_path"] = "notes.txt" })).AnswerToStep(0), "picture");
    });
}
