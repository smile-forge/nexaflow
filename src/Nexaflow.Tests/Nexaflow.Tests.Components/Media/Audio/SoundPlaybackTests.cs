
using Nexaflow.IO.Common.Sound;
using Nexaflow.Media.Audio;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// Playback to the real speakers — dev machines only; where there are none the tests are inconclusive, not passed. What is played is
/// silence, so nothing is heard: the clock still runs, the end still comes, and the tap still holds what was played.
/// </summary>
[TestClass]
[TestCategory("Interactive")]
[DoNotParallelize]
[CoversNode("media-sound-playback")]
public class SoundPlaybackTests
{
    [TestMethod]
    public async Task ASound_PlaysToItsEnd_ThenFromTheBeginningAgain()
    {
        using var playback = Open(Silence(seconds: 0.4));
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        playback.Ended += () => ended.TrySetResult();

        Assert.IsFalse(playback.IsPlaying, "made paused");
        playback.Play();
        await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.IsFalse(playback.IsPlaying);
        Assert.AreEqual(0.4, playback.Position.TotalSeconds, 0.01, "it was heard to the end");

        playback.Play();
        await Task.Delay(100);
        Assert.IsTrue(playback.Position < TimeSpan.FromSeconds(0.35), $"playing again starts over ({playback.Position})");
    }

    [TestMethod]
    public async Task APause_HoldsThePosition_AndASeekMovesIt()
    {
        using var playback = Open(Silence(seconds: 5));
        playback.Play();
        await Task.Delay(400);

        playback.Pause();
        await Task.Delay(100);
        var held = playback.Position;
        Assert.IsTrue(held > TimeSpan.FromSeconds(0.2), $"the clock ran while it played ({held})");
        await Task.Delay(300);
        Assert.AreEqual(held, playback.Position, "and stood still once paused");

        playback.Seek(TimeSpan.FromSeconds(3));
        Assert.AreEqual(3.0, playback.Position.TotalSeconds, 1e-3, "a seek is where it is at once");
        playback.Play();
        await Task.Delay(300);
        Assert.IsTrue(playback.Position.TotalSeconds is > 3.1 and < 3.5, $"and it plays on from there ({playback.Position})");
    }

    [TestMethod]
    public void ASeek_IsNotUndoneByThePlaybackThread_WhileItIsAtWork()
    {
        using var playback = Open(Silence(seconds: 5));

        for (var turn = 0; turn < 3000; turn++)
        {
            var sought = TimeSpan.FromSeconds(1 + turn % 3);
            playback.Volume = turn % 2 * 0.001f;   // wakes the playback thread, which then says where it stands
            playback.Seek(sought);
            Thread.SpinWait(turn % 400);           // long enough, on some turns, for the thread to speak over the seek
            Assert.AreEqual(sought.TotalSeconds, playback.Position.TotalSeconds, 1e-3, $"turn {turn}: the seek was overwritten");
        }
    }

    [TestMethod]
    public async Task WhatWasHeard_IsInTheTap()
    {
        using var playback = Open(Silence(seconds: 2), tapped: true);
        var heard = new float[1024];
        playback.Play();
        await Task.Delay(300);

        Assert.IsTrue(playback.CopyHeard(heard), "the stretch just heard is held");
    }

    [TestMethod]
    public async Task AMonoSound_PlaysOnTheSpeakers_AtTheVolumeAsked_WithoutFailing()
    {
        using var playback = Open(new ComputedSound(8000, 1, 8000, _ => 0f));
        Exception? failed = null;
        playback.Failed += failure => failed = failure;

        playback.Volume = 0.3f;
        playback.Play();
        await Task.Delay(300);
        playback.Volume = 0.6f;
        await Task.Delay(100);

        Assert.IsNull(failed, failed?.ToString());
        Assert.IsTrue(playback.IsPlaying);
        Assert.IsTrue(playback.Position > TimeSpan.FromSeconds(0.1), "it plays");
    }

    private static ComputedSound Silence(double seconds) => new(48000, 2, (long)(seconds * 48000), _ => 0f);

    private static SoundPlayback Open(ISoundSource sound, bool tapped = false)
    {
        try { return new SoundPlayback(SystemMedia.Sound, sound, tapped: tapped); }
        catch (SoundDeviceException ex)
        {
            Assert.Inconclusive($"no speakers here: {ex.Message}");
            throw;
        }
    }
}
