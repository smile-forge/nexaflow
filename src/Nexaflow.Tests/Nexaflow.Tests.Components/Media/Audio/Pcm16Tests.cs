using Nexaflow.Media.Audio;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>16-bit PCM — the form speech travels in — to and from samples.</summary>
[TestClass]
[CoversNode("voice-session")]
public class Pcm16Tests
{
    [TestMethod]
    public void Pcm16_RoundTrips_AndClipsAtFullScale()
    {
        var pcm = Pcm16.FromSamples([0f, 0.5f, -1f, 2f]);
        var back = Pcm16.ToSamples(pcm);

        Assert.AreEqual(0.5f, back[1], 1e-4);
        Assert.AreEqual(-1f, back[2], 1e-4);
        Assert.AreEqual(32767 / 32768f, back[3], 1e-6, "beyond full scale is clipped, not wrapped");
        Assert.AreEqual(2, Pcm16.ToSamples(pcm.AsSpan(0, 5)).Length, "a trailing odd byte is not a sample");
    }
}
