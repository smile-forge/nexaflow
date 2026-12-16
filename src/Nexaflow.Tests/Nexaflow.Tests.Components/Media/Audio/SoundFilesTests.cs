using System.Runtime.InteropServices;
using Nexaflow.IO.Common.Sound;
using Nexaflow.Media.Audio;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// Sound files opened whatever they are stored as — Ogg Vorbis and Ogg Opus by our own decoders, MP3 and WAV by Windows' — read whole
/// at their own rate and channel count, and seeked to a frame they then read from exactly. The fixtures are two seconds of a 440 Hz
/// tone at an eighth of full scale (<c>Media/Audio/Fixtures/README.md</c>).
/// </summary>
[TestClass]
[CoversNode("media-sound-files")]
public class SoundFilesTests
{
    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Media", "Audio", "Fixtures", name);

    [TestMethod]
    [DataRow("tone-440hz-44100-stereo.ogg", 44100, 2, 0.0884, DisplayName = "Ogg Vorbis")]
    [DataRow("tone-440hz-mono.opus", 48000, 1, 0.125, DisplayName = "Ogg Opus, in the channels its header gives")]
    [DataRow("tone-440hz-44100-stereo.mp3", 44100, 2, 0.0884, DisplayName = "MP3, through Media Foundation")]
    public void AFile_ReadsWhole_AtItsRateAndChannels_AsTheToneItHolds(string name, int rate, int channels, double level)
    {
        using var sound = SystemMedia.Songs.Open(Fixture(name));

        Assert.AreEqual((rate, channels), (sound.SampleRate, sound.Channels));
        Assert.AreEqual(2.0, sound.Length.TotalSeconds, 0.1, "it says how long it lasts");

        var samples = ReadAll(sound);
        Assert.AreEqual(sound.Frames, samples.Length / channels, rate * 0.06, "it reads as long as it says it is");
        Assert.AreEqual(level, samples.Max(), 0.01, "the tone, at the level it was made");
        Assert.AreEqual(440, Frequency(samples, channels, rate), 5, "the tone's own pitch");
        Assert.AreEqual(0, sound.Read(new float[64]), "nothing past its end");
    }

    [TestMethod]
    [DataRow("tone-440hz-mono.opus", 0, DisplayName = "Ogg Opus: exactly, by granule position")]
    [DataRow("tone-440hz-44100-stereo.mp3", 8, DisplayName = "MP3: within a few frames, as Media Foundation's timestamps put it")]
    [DataRow("tone-440hz-44100-stereo.ogg", 256, DisplayName = "Ogg Vorbis: within a short block, as NVorbis seeks")]
    public void ASeek_ReadsOnFromTheFrameAskedFor_AsNearAsItsDecoderSeeks(string name, int within)
    {
        using var sound = SystemMedia.Songs.Open(Fixture(name));
        var whole = ReadAll(sound);
        int channels = sound.Channels;

        foreach (long frame in new long[] { 12_345, sound.Frames / 2, 3 })
        {
            sound.Seek(frame);
            Assert.AreEqual(frame, sound.Position);

            // Where in the file read through the stretch after the seek is, past what a lossy decoder needs to settle: a lag of
            // a frame already differs by nearly 0.006 at this level, so the lag found is the one that matches.
            var read = new float[4096 * channels];
            int got = sound.Read(read);
            const int settled = 2048, compared = 1024;
            Assert.IsTrue(got >= (settled + compared) * channels, "after a seek to " + frame + " it read on");
            int lag = 0;
            double best = double.MaxValue;
            for (int l = -400; l <= 400; l++)
            {
                double error = 0;
                for (int i = settled; i < settled + compared; i++)
                {
                    long at = (frame + i + l) * channels;
                    error += at < 0 || at >= whole.Length ? 1 : Math.Abs(read[i * channels] - whole[at]);
                }
                if (error < best) (best, lag) = (error, l);
            }
            Assert.IsTrue(best / compared < 0.001, "after a seek to " + frame + " it reads as the file does, " + lag + " frames on");
            Assert.IsTrue(Math.Abs(lag) <= within, "a seek to " + frame + " landed " + lag + " frames off, more than " + within);
        }
    }

    [TestMethod]
    public void AWav_IsReadThroughWindows()
    {
        using var sound = SystemMedia.Songs.Open(TestSampleData.Path("audio", "tone_stereo.wav"));

        Assert.AreEqual((44100, 2), (sound.SampleRate, sound.Channels));
        Assert.AreEqual((long)(44100 * 0.3), ReadAll(sound).Length / 2, 1, "a lossless file reads exactly as long as it is");
    }

    [TestMethod]
    public void AFileThatIsNoSound_IsRefused()
    {
        var path = Path.Combine(TestTemp.CreateSubdirectory("nexaflow-sound-").FullName, "not.mp3");
        File.WriteAllText(path, "this is not a song");

        Assert.ThrowsExactly<InvalidDataException>(() => SystemMedia.Songs.Open(path).Dispose());
    }

    [TestMethod]
    public void AnOggFileThatIsDamaged_IsRefusedAsBadData()
    {
        var good = File.ReadAllBytes(Fixture("tone-440hz-44100-stereo.ogg"));
        var path = Path.Combine(TestTemp.CreateSubdirectory("nexaflow-sound-").FullName, "damaged.ogg");
        File.WriteAllBytes(path, good[..120]);   // its first page, and nothing of the headers that follow

        Assert.ThrowsExactly<InvalidDataException>(() => SystemMedia.Songs.Open(path).Dispose());
    }

    internal static float[] ReadAll(ISoundSource sound)
    {
        var all = new List<float>();
        var buffer = new float[8192 * sound.Channels];
        int n;
        while ((n = sound.Read(buffer)) > 0) all.AddRange(buffer.AsSpan(0, n));
        return [.. all];
    }

    /// <summary>
    /// A tone's pitch from its first channel's cycles: each a fall below -0.02 then a rise past 0.02, so the near-silence an
    /// encoder leaves either side of it does not count, timed from the first rise to the last.
    /// </summary>
    internal static double Frequency(float[] samples, int channels, int rate)
    {
        long first = -1, last = -1;
        int cycles = -1;
        bool low = false;
        for (int i = 0; i < samples.Length / channels; i++)
        {
            float value = samples[i * channels];
            if (value < -0.02f) low = true;
            else if (low && value > 0.02f)
            {
                low = false;
                if (first < 0) first = i;
                last = i;
                cycles++;
            }
        }
        return cycles <= 0 ? 0 : cycles / ((double)(last - first) / rate);
    }
}
