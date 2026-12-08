using Nexaflow.Media.Audio;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// The tap a visualiser reads what was just heard from: frames folded to one channel, copied ending where asked, silence before the
/// first, and a refusal — never a stretch half written over — for frames not written yet or no longer held.
/// </summary>
[TestClass]
[CoversNode("media-sound-playback")]
public class SoundTapTests
{
    [TestMethod]
    public void FramesAreFoldedToOneChannel_AndCopiedEndingWhereAsked()
    {
        var tap = new SoundTap(16);
        tap.Append([1f, 3f, 2f, 4f, 5f, 7f], channels: 2);

        var into = new float[2];
        Assert.IsTrue(tap.CopyEnding(3, into));
        CollectionAssert.AreEqual(new[] { 3f, 6f }, into);
    }

    [TestMethod]
    public void BeforeTheFirstFrame_IsSilence()
    {
        var tap = new SoundTap(16);
        tap.Append([0.5f, 0.25f], channels: 1);

        var into = new float[4];
        Assert.IsTrue(tap.CopyEnding(2, into));
        CollectionAssert.AreEqual(new[] { 0f, 0f, 0.5f, 0.25f }, into);
    }

    [TestMethod]
    public void FramesNotWrittenYet_OrNoLongerHeld_AreRefused()
    {
        var tap = new SoundTap(8);
        Assert.AreEqual(8, tap.Capacity);
        tap.Append(Enumerable.Range(0, 20).Select(i => (float)i).ToArray(), channels: 1);

        var into = new float[4];
        Assert.IsFalse(tap.CopyEnding(21, into), "frame 20 is not written yet");
        Assert.IsFalse(tap.CopyEnding(14, into), "frames 10 to 13 have been written over");
        Assert.IsTrue(tap.CopyEnding(20, into));
        CollectionAssert.AreEqual(new[] { 16f, 17f, 18f, 19f }, into);
    }
}
