using Nexaflow.IO.Common.Sound;
using Nexaflow.Media.Audio;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// The band-limited rate converter: as many frames come out as the rates say, a constant and a tone well inside both rates come
/// through as they went in, what the lower rate cannot hold is filtered away rather than folded back, and a sound fed in pieces comes
/// out as it would whole. Then the converted sound built on it, with the channel mix.
/// </summary>
[TestClass]
[CoversNode("media-sound-conversion")]
public class SampleRateConverterTests
{
    [TestMethod]
    [DataRow(44100, 48000)]
    [DataRow(48000, 16000)]
    [DataRow(22050, 44100)]
    public void AsManyFramesComeOut_AsTheRatesSay(int from, int to)
    {
        var output = Convert(from, to, Enumerable.Repeat(0.25f, from).ToArray(), chunk: 1000);

        Assert.AreEqual((long)Math.Ceiling((double)from * to / from), output.Length);
    }

    [TestMethod]
    [DataRow(44100, 48000)]
    [DataRow(48000, 16000)]
    public void AConstant_ComesThroughUnchanged(int from, int to)
    {
        var output = Convert(from, to, Enumerable.Repeat(0.25f, from).ToArray(), chunk: 777);

        // Away from the two ends, where the filter reaches into the silence either side.
        foreach (var sample in output.AsSpan(200, output.Length - 400)) Assert.AreEqual(0.25f, sample, 1e-4f);
    }

    [TestMethod]
    public void ATone_KeepsItsPitchAndLevel()
    {
        const int from = 44100, to = 48000;
        var input = Tone(from, 1000, from);

        var output = Convert(from, to, input, chunk: 4096);

        var middle = output.AsSpan(1000, to - 2000);
        for (int i = 0; i < middle.Length; i++)
        {
            double expected = 0.5 * Math.Sin(2 * Math.PI * 1000 * (i + 1000) / to);
            Assert.AreEqual(expected, middle[i], 2e-3, $"output frame {i + 1000}");
        }
    }

    [TestMethod]
    public void WhatTheLowerRateCannotHold_IsFilteredAway_NotFoldedBack()
    {
        // 10 kHz is past 16 kHz's Nyquist frequency: kept, it would fold back as a 6 kHz tone.
        var output = Convert(48000, 16000, Tone(48000, 10_000, 48000), chunk: 4096);

        double rms = Math.Sqrt(output.AsSpan(500, output.Length - 1000).ToArray().Average(s => (double)s * s));
        Assert.IsTrue(rms < 0.5 / Math.Sqrt(2) * 0.001, $"{rms} left of a tone whose own was {0.5 / Math.Sqrt(2)}");
    }

    [TestMethod]
    public void ASoundFedInPieces_ComesOutAsItWouldWhole()
    {
        var input = Tone(44100, 440, 20_000);

        var whole = Convert(44100, 48000, input, chunk: 4096);
        var pieces = Convert(44100, 48000, input, chunk: 37);

        CollectionAssert.AreEqual(whole, pieces);
    }

    [TestMethod]
    public void TheConvertedSound_IsAtTheRateAndChannelsAsked_AndSeeksThere()
    {
        var tone = ComputedSound.Tone(44100, 2, 1.0, 440);
        using ISoundSource converted = new ConvertedSound(tone, 16000, 1);

        Assert.AreEqual((16000, 1), (converted.SampleRate, converted.Channels));
        Assert.AreEqual(16000, converted.Frames);

        var all = SoundFilesTests.ReadAll(converted);
        Assert.AreEqual(16000, all.Length);
        Assert.AreEqual(440, SoundFilesTests.Frequency(all, 1, 16000), 3);

        converted.Seek(8000);
        Assert.AreEqual(22050, tone.Position, "the source moved to the same instant");
        var read = new float[2000];
        Assert.AreEqual(2000, converted.Read(read));
        for (int i = 500; i < 2000; i++) Assert.AreEqual(all[8000 + i], read[i], 2e-3, $"frame {8000 + i} after the seek");

        converted.Dispose();
        Assert.IsTrue(tone.Disposed, "the converted sound owns its source");
    }

    [TestMethod]
    public void ChannelsAreFoldedAndSpread()
    {
        var mono = new float[2];
        ChannelMix.Mix([0.2f, 0.6f, -1f, 1f], 2, mono, 1);
        Assert.AreEqual(0.4f, mono[0], 1e-6f, "stereo to mono averages");
        Assert.AreEqual(0f, mono[1], 1e-6f);

        var stereo = new float[4];
        ChannelMix.Mix([0.3f, -0.5f], 1, stereo, 2);
        CollectionAssert.AreEqual(new[] { 0.3f, 0.3f, -0.5f, -0.5f }, stereo, "mono reaches both sides");

        var folded = new float[2];
        ChannelMix.Mix([1f, 0f, 0f, 1f, 0f, 0f], 6, folded, 2);   // front left only, the low-frequency channel ignored
        Assert.AreEqual(1f / (1f + 2 * 0.70710678f), folded[0], 1e-6f, "5.1's front left, scaled so the fold cannot clip");
        Assert.AreEqual(0f, folded[1], "nothing of it on the right");

        var centred = new float[2];
        ChannelMix.Mix([0f, 0f, 1f, 0f, 0f, 0f], 6, centred, 2);
        Assert.AreEqual(centred[0], centred[1], "the centre is shared alike");
    }

    private static float[] Tone(int rate, double frequency, int frames) =>
        Enumerable.Range(0, frames).Select(i => (float)(0.5 * Math.Sin(2 * Math.PI * frequency * i / rate))).ToArray();

    private static float[] Convert(int from, int to, float[] input, int chunk)
    {
        var converter = new SampleRateConverter(from, to, 1, Math.Max(chunk, 1));
        var output = new List<float>();
        var buffer = new float[1024];
        for (int at = 0; at < input.Length; at += chunk)
        {
            converter.Push(input.AsSpan(at, Math.Min(chunk, input.Length - at)));
            int n;
            while ((n = converter.Pull(buffer)) > 0) output.AddRange(buffer.AsSpan(0, n));
        }
        converter.Finish();
        int m;
        while ((m = converter.Pull(buffer)) > 0) output.AddRange(buffer.AsSpan(0, m));
        Assert.IsTrue(converter.Finished);
        return [.. output];
    }
}
