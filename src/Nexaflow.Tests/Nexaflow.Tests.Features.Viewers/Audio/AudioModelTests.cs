using System;
using System.Linq;
using Nexaflow.Features.Audio.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Audio;

/// <summary>
/// What the player stands on with no page in sight: the play queue (which track is current, and that it stays current however the
/// list moves), where a typed seek lands, and which lyrics a track has.
/// </summary>
[TestClass]
public class AudioModelTests
{
    // ── Play queue ────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("audio-queue")]
    public void AQueue_HoldsOnlyTheAudio_OnTheStartTrack_ClampedIntoIt()
    {
        var queue = new PlayQueue(["a.mp3", "cover.jpg", "b.flac", "c.ogg"], 99);

        CollectionAssert.AreEqual(new[] { "a.mp3", "b.flac", "c.ogg" }, queue.Tracks.ToList());
        Assert.AreEqual(2, queue.CurrentIndex, "a start past the end lands on the last track");
        Assert.AreEqual("c.ogg", queue.Current);
        Assert.AreEqual("3 / 3", queue.PositionText);
        Assert.IsFalse(queue.HasNext);
        Assert.IsTrue(queue.HasPrevious);
    }

    [TestMethod]
    [CoversNode("audio-queue")]
    public void AnEmptyQueue_HasNoCurrentTrack_AndNothingEitherSide()
    {
        var queue = new PlayQueue(["notes.txt"], 0);

        Assert.AreEqual(-1, queue.CurrentIndex);
        Assert.IsNull(queue.Current);
        Assert.IsFalse(queue.HasNext);
        Assert.IsFalse(queue.HasPrevious);
        Assert.AreEqual(string.Empty, queue.PositionText);
    }

    [TestMethod]
    [CoversNode("audio-queue")]
    public void Moving_KeepsTheCurrentTrackCurrent_WhereverItNowStands()
    {
        var queue = new PlayQueue(["a.mp3", "b.mp3", "c.mp3"], 1);

        Assert.IsTrue(queue.Move(1, 2), "the current track itself moves");
        Assert.AreEqual("b.mp3", queue.Current);
        Assert.AreEqual(2, queue.CurrentIndex);

        Assert.IsTrue(queue.Move(0, 2), "another track moves past it");
        Assert.AreEqual("b.mp3", queue.Current);
        Assert.AreEqual(1, queue.CurrentIndex);

        Assert.IsFalse(queue.Move(0, 0), "moving nowhere is no move");
        Assert.IsFalse(queue.Move(0, 9), "nor is moving off the end");
    }

    [TestMethod]
    [CoversNode("audio-queue")]
    public void Replacing_WithNoAudio_KeepsTheQueue_SoAStrayRequestNeverBlanksThePlayer()
    {
        var queue = new PlayQueue(["a.mp3", "b.mp3"], 1);

        Assert.IsFalse(queue.Replace(["readme.txt"], 0));
        Assert.AreEqual("b.mp3", queue.Current);

        Assert.IsTrue(queue.Replace(["x.wav", "y.wav", "z.wav"], 2));
        Assert.AreEqual("z.wav", queue.Current);
        Assert.IsTrue(queue.Holds(["x.wav", "y.wav", "z.wav", "liner.pdf"]), "what is not audio never counted");
        Assert.IsFalse(queue.Holds(["y.wav", "x.wav", "z.wav"]), "the same tracks in another order are another queue");
    }

    [TestMethod]
    [CoversNode("audio-queue")]
    public void MovingTo_ATrackOutsideTheQueue_IsRefused()
    {
        var queue = new PlayQueue(["a.mp3", "b.mp3"], 0);

        Assert.IsFalse(queue.MoveTo(2));
        Assert.IsFalse(queue.MoveTo(-1));
        Assert.IsTrue(queue.MoveTo(1));
        Assert.AreEqual("2 / 2", queue.PositionText);
    }

    // ── Where a typed seek lands ──────────────────────────────────────────────

    [TestMethod]
    [CoversNode("audio-ai-act-seek")]
    [DataRow("90", 90.0)]
    [DataRow(" 1:30 ", 90.0)]
    [DataRow("1:02:03", 3723.0)]
    [DataRow("12.5", 12.5)]
    public void APosition_IsSecondsOrClockTime(string text, double seconds)
        => Assert.AreEqual(TimeSpan.FromSeconds(seconds), PlayheadPosition.Parse(text));

    [TestMethod]
    [CoversNode("audio-ai-act-seek")]
    [DataRow((string?)null)]
    [DataRow("")]
    [DataRow("soon")]
    [DataRow("-5")]
    [DataRow("1:2:3:4")]
    [DataRow("1:-30")]
    public void WhatNamesNoPosition_IsNone(string? text) => Assert.IsNull(PlayheadPosition.Parse(text));

    // ── Which lyrics a track has ──────────────────────────────────────────────

    [TestMethod]
    [CoversNode("audio-lyrics-sync")]
    public void AnLrcBesideTheTrack_WinsOverTheTags_AndKeepsTime()
    {
        var lyrics = TrackLyrics.Choose("[00:01.00]one\n[00:02.00]two", embedded: "from the tags");

        Assert.IsTrue(lyrics.Synced);
        CollectionAssert.AreEqual(new[] { "one", "two" }, lyrics.Lines.Select(l => l.Text).ToList());
    }

    [TestMethod]
    [CoversNode("audio-lyrics-sync")]
    public void WithNoLrc_TheTagsLyricsAreShown_ALineEach_Unsynced()
    {
        var lyrics = TrackLyrics.Choose(lrc: null, embedded: "first\r\nsecond");

        Assert.IsFalse(lyrics.Synced);
        CollectionAssert.AreEqual(new[] { "first", "second" }, lyrics.Lines.Select(l => l.Text).ToList());
    }

    [TestMethod]
    [CoversNode("audio-lyrics-sync")]
    public void AnUnreadableLrc_IsNoLyrics_NotTheTagsInItsPlace()
    {
        var lyrics = TrackLyrics.Choose(lrc: string.Empty, embedded: "from the tags");

        Assert.AreEqual(0, lyrics.Lines.Count);
        Assert.AreSame(TrackLyrics.None, TrackLyrics.Choose(null, "  "));
    }
}
