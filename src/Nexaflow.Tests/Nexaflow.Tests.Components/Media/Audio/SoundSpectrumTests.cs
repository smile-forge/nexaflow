using Nexaflow.Media.Audio;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// The spectrum the player's bars draw: a pure tone lights the band its frequency falls in and the bands far from it stay dark,
/// silence lights nothing, every band is on the 0..1 scale bars are drawn on, and a window not yet full is measured as if silence
/// stood ahead of it.
/// </summary>
[TestClass]
[CoversNode("audio-fft")]
public class SoundSpectrumTests
{
    private const int Rate = 44100;

    [TestMethod]
    public void APureTone_LightsTheBandItsFrequencyFallsIn()
    {
        var spectrum = new SoundSpectrum(1024);
        var bands = new float[32];

        spectrum.Measure(Tone(1024, 2000), bands);

        // 2 kHz is bin 2000 / (44100 / 1024) ≈ 46 of 512, and band b of 32 starts at bin 512^(b/32): 46 is in band 19.
        int loudest = Array.IndexOf(bands, bands.Max());
        Assert.AreEqual(19, loudest, 1, "the tone's own band is the brightest");
        Assert.IsTrue(bands[loudest] > 0.6f, $"a tone at half scale stands high ({bands[loudest]})");
        Assert.IsTrue(bands[2] < 0.2f && bands[31] < 0.2f, "bands far from it stay dark");
        Assert.IsTrue(bands.All(b => b is >= 0 and <= 1), "bars are drawn from a 0..1 scale");
    }

    [TestMethod]
    public void Silence_LightsNothing()
    {
        var bands = new float[16];
        Array.Fill(bands, 1f);

        new SoundSpectrum(512).Measure(new float[512], bands);

        Assert.IsTrue(bands.All(b => b == 0), "nothing to draw");
    }

    [TestMethod]
    public void AWindowNotYetFull_IsMeasuredWithSilenceAheadOfIt()
    {
        var spectrum = new SoundSpectrum(1024);
        var padded = new float[1024];
        Tone(300, 2000).CopyTo(padded, 1024 - 300);
        var expected = new float[24];
        var measured = new float[24];

        spectrum.Measure(padded, expected);
        spectrum.Measure(Tone(300, 2000), measured);

        CollectionAssert.AreEqual(expected, measured);
    }

    [TestMethod]
    public void AWindowOtherThanAPowerOfTwo_IsRefused() =>
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => new SoundSpectrum(1000));

    private static float[] Tone(int length, double frequency) =>
        Enumerable.Range(0, length).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * frequency * i / Rate))).ToArray();
}
