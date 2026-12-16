using Nexaflow.IO.Common.Sound;
using Nexaflow.Media.Audio;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// The hand-off between a player's decoding thread and its playback thread, with no device: what is taken is the sound sample for
/// sample, a seek is answered by a jump past what was decoded for the old position, a looping sound comes round again, a sound
/// that fails to decode ends where it failed and says why — and the tap holds what was decoded, folded to one channel, by the same
/// frames.
/// </summary>
[TestClass]
[CoversNode("media-sound-playback")]
public class SoundFeedTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    [TestMethod]
    public void WhatIsTaken_IsTheSound_SampleForSample_ToItsEnd()
    {
        var sound = ComputedSound.Tone(8000, 2, 3.0, 440);   // longer than the ring, so the decoder waits for room on the way
        using var feed = new SoundFeed(sound, loop: false, aheadSeconds: 0.25, tapped: false, tapSeconds: 0);

        Assert.IsTrue(feed.TryJump(out _), "the first look finds the sound's start");
        var taken = TakeUntilEnded(feed);

        Assert.AreEqual(sound.Frames * 2, taken.Length);
        for (int f = 0; f < sound.Frames; f++)
            Assert.IsTrue(taken[2 * f] == sound.At(f) && taken[2 * f + 1] == sound.At(f), $"frame {f}");
    }

    [TestMethod]
    public void ASeek_IsAnsweredByAJump_PastWhatWasDecodedForTheOldPosition()
    {
        var sound = ComputedSound.Tone(8000, 1, 2.0, 440);
        using var feed = new SoundFeed(sound, loop: false, aheadSeconds: 0.5, tapped: false, tapSeconds: 0);
        feed.TryJump(out _);
        WaitFor(() => feed.Available > 1000, "the decoder runs ahead");

        feed.RequestSeek(9000);
        Assert.AreEqual(0, feed.Available, "nothing is offered while the seek is pending: what is there is for the old position");
        WaitFor(() => !feed.SeekPending, "the decoder answers the seek");

        Assert.IsTrue(feed.TryJump(out var mark));
        Assert.AreEqual(9000, mark.SourceFrame);
        Assert.AreEqual(mark.Start, feed.Taken, "the taker resumes where the new position begins");
        WaitFor(() => feed.Available > 0, "the decoder fills on from there");
        var first = new float[16];
        Assert.AreEqual(16, feed.Take(first));
        for (int i = 0; i < 16; i++) Assert.AreEqual(sound.At(9000 + i), first[i]);
        Assert.AreEqual(9000, feed.SourceFrameAt(mark.Start));
    }

    [TestMethod]
    public void ALoopingSound_ComesRoundAgain_AndItsFramesWrap()
    {
        var sound = ComputedSound.Tone(8000, 1, 0.1, 440);   // 800 frames, far shorter than the ring
        using var feed = new SoundFeed(sound, loop: true, aheadSeconds: 0.5, tapped: false, tapSeconds: 0);
        feed.TryJump(out _);

        var taken = new float[2000];
        int got = 0;
        var deadline = DateTime.UtcNow + Patience;
        while (got < taken.Length && DateTime.UtcNow < deadline) got += feed.Take(taken.AsSpan(got));

        Assert.AreEqual(taken.Length, got);
        for (int i = 0; i < taken.Length; i++) Assert.AreEqual(sound.At(i % 800), taken[i], $"frame {i}");
        Assert.IsFalse(feed.Ended, "a looping sound never ends");
        Assert.AreEqual(1999 % 800, feed.SourceFrameAt(1999));
    }

    [TestMethod]
    public void ASoundThatFailsToDecode_EndsWhereItFailed_AndSaysWhy()
    {
        var sound = ComputedSound.Tone(8000, 1, 2.0, 440, failAt: 5000);
        using var feed = new SoundFeed(sound, loop: false, aheadSeconds: 1, tapped: false, tapSeconds: 0);
        feed.TryJump(out _);

        var taken = TakeUntilEnded(feed);

        Assert.AreEqual(5000, taken.Length);
        Assert.IsInstanceOfType<InvalidDataException>(feed.Failure);
    }

    [TestMethod]
    public void TheTap_HoldsWhatWasDecoded_FoldedToOneChannel_ByTheSameFrames()
    {
        var sound = new ComputedSound(8000, 2, 4000, f => f / 4000f);
        using var feed = new SoundFeed(sound, loop: false, aheadSeconds: 1, tapped: true, tapSeconds: 0.5);
        feed.TryJump(out _);
        TakeUntilEnded(feed);

        var heard = new float[100];
        Assert.IsTrue(feed.CopyTapped(3000, heard));
        for (int i = 0; i < 100; i++) Assert.AreEqual(sound.At(2900 + i), heard[i], 1e-6f);
        Assert.IsFalse(feed.CopyTapped(4001, heard), "nothing past what was decoded");
    }

    [TestMethod]
    public void DisposingTheFeed_DisposesItsSound()
    {
        var sound = ComputedSound.Tone(8000, 1, 1.0, 440);
        new SoundFeed(sound, loop: false, aheadSeconds: 0.25, tapped: false, tapSeconds: 0).Dispose();

        Assert.IsTrue(sound.Disposed);
    }

    [TestMethod]
    public void ASongOpenedOnAWindowsThread_IsDecodedOnTheFeedsOwnThread()
    {
        // A page opens a track on its window's thread, an STA; the feed reads it on a thread of its own. A Media Foundation reader
        // made in the STA could not be reached from there.
        ISoundSource? song = null;
        var opener = new Thread(() => song = SystemMedia.Songs.Open(Path.Combine(AppContext.BaseDirectory, "Media", "Audio", "Fixtures", "tone-440hz-44100-stereo.mp3")));
        opener.SetApartmentState(ApartmentState.STA);
        opener.Start();
        opener.Join();

        using var feed = new SoundFeed(song!, loop: false, aheadSeconds: 0.25, tapped: false, tapSeconds: 0);
        feed.TryJump(out _);
        var taken = TakeUntilEnded(feed);

        Assert.IsNull(feed.Failure, feed.Failure?.ToString());
        Assert.IsTrue(taken.Length / 2 > 44100, "the whole song was decoded");
    }

    private static float[] TakeUntilEnded(SoundFeed feed)
    {
        var all = new List<float>();
        var buffer = new float[1500 * feed.Channels];
        var deadline = DateTime.UtcNow + Patience;
        while (!feed.Ended)
        {
            Assert.IsTrue(DateTime.UtcNow < deadline, "the feed reaches the end");
            int frames = feed.Take(buffer);
            all.AddRange(buffer.AsSpan(0, frames * feed.Channels));
            if (frames == 0) Thread.Sleep(1);
        }
        return [.. all];
    }

    private static void WaitFor(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!condition())
        {
            Assert.IsTrue(DateTime.UtcNow < deadline, what);
            Thread.Sleep(1);
        }
    }
}
