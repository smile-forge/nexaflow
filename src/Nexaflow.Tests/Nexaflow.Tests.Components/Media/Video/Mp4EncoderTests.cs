
using Nexaflow.Media.Video;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Media.Audio;
using Nexaflow.IO.Common.Video;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// The MP4 writer, read back box by box (<see cref="Mp4Reader"/>): one H.264 track of the frames written, at
/// their size and rate; and the colours it turns frames into, against BT.709's own figures.
/// </summary>
[TestClass]
[CoversNode("owned-video")]
public class Mp4EncoderTests
{
    [TestMethod]
    public void AClip_IsOneH264TrackOfItsFrames_AtTheirSizeAndRate()
    {
        const int width = 320, height = 192, rate = 24, frames = 30;
        using var file = new MemoryStream();
        using (var encoder = new Mp4Encoder(SystemMedia.Video, file, width, height, rate))
        {
            var rgb = new byte[width * height * 3];
            for (int f = 0; f < frames; f++)
            {
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        int i = (y * width + x) * 3;
                        rgb[i] = (byte)(x + f * 4);   // a gradient that moves, so frames differ
                        rgb[i + 1] = (byte)y;
                        rgb[i + 2] = 128;
                    }
                encoder.AddFrame(rgb);
            }
            encoder.Finish();
            Assert.AreEqual(frames, encoder.Frames);
        }

        var clip = Mp4Reader.Read(file.ToArray());

        Assert.AreEqual(1, clip.Tracks, "one video track, no sound");
        Assert.AreEqual("avc1", clip.Codec, "H.264");
        Assert.AreEqual((width, height), (clip.Width, clip.Height));
        Assert.AreEqual(frames, clip.Frames, "a sample for every frame");
        Assert.AreEqual((double)frames / rate, clip.Seconds, 1.0 / rate, "it runs as long as its frames at their rate");
    }

    [TestMethod]
    public void AClipWithSound_CarriesItAsAac_WhichReadsBackAsTheToneWritten()
    {
        const int width = 64, height = 64, rate = 25, seconds = 2, sampleRate = 48_000, channels = 2;
        var path = Path.Combine(TestTemp.CreateSubdirectory("nexaflow-mp4-").FullName, "tone.mp4");
        using (var file = File.Create(path))
        using (var encoder = new Mp4Encoder(SystemMedia.Video, file, width, height, rate, new Mp4Audio(sampleRate, channels)))
        {
            var rgb = new byte[width * height * 3];
            int perFrame = sampleRate / rate;
            var tone = new short[perFrame * channels];
            for (int f = 0; f < seconds * rate; f++)
            {
                for (int i = 0; i < perFrame; i++)
                {
                    // A 1 kHz tone at half scale, the same in both ears.
                    short value = (short)(16000 * Math.Sin(2 * Math.PI * 1000 * (f * perFrame + i) / sampleRate));
                    tone[2 * i] = tone[2 * i + 1] = value;
                }
                encoder.AddFrame(rgb);
                encoder.AddAudio(tone);
            }
            encoder.Finish();
        }

        var clip = Mp4Reader.Read(File.ReadAllBytes(path));
        Assert.AreEqual(2, clip.Tracks, "its frames and its sound");

        using var song = SystemMedia.Songs.Open(path);
        Assert.AreEqual((sampleRate, channels), (song.SampleRate, song.Channels), "read back at the rate and channels written");
        var read = new float[sampleRate * channels];
        long total = 0;
        double loudest = 0;
        int n;
        while ((n = song.Read(read)) > 0)
        {
            total += n;
            for (int i = 0; i < n; i++) loudest = Math.Max(loudest, Math.Abs(read[i]));
        }
        Assert.AreEqual(seconds * sampleRate * channels, total, 0.05 * total, "as long as it was written, near enough for AAC's priming");
        Assert.AreEqual(16000 / 32768.0, loudest, 2500 / 32768.0, "the tone, at the level it was written");

        song.Seek(0);
        Assert.IsTrue(song.Read(read) > 0, "and from its beginning again");
    }

    [TestMethod]
    public void AFrameThatIsNotWidthTimesHeightTimesThree_IsRefused()
    {
        using var file = new MemoryStream();
        using var encoder = new Mp4Encoder(SystemMedia.Video, file, 64, 64, 24);
        Assert.ThrowsExactly<ArgumentException>(() => encoder.AddFrame(new byte[64 * 64 * 3 - 1]));
    }

    [TestMethod]
    public void OddSides_AreRefused() =>
        Assert.ThrowsExactly<ArgumentException>(() => new Mp4Encoder(SystemMedia.Video, new MemoryStream(), 63, 64, 24));

    [TestMethod]
    [DataRow(255, 255, 255, 235, 128, 128, DisplayName = "white")]
    [DataRow(0, 0, 0, 16, 128, 128, DisplayName = "black")]
    [DataRow(255, 0, 0, 63, 102, 240, DisplayName = "red")]
    [DataRow(0, 255, 0, 173, 42, 26, DisplayName = "green")]
    [DataRow(0, 0, 255, 32, 240, 118, DisplayName = "blue")]
    public void AColour_IsItsBt709LimitedRangeYuv(int r, int g, int b, int y, int u, int v)
    {
        var rgb = new byte[2 * 2 * 3];
        for (int i = 0; i < 4; i++) (rgb[i * 3], rgb[i * 3 + 1], rgb[i * 3 + 2]) = ((byte)r, (byte)g, (byte)b);
        var nv12 = new byte[2 * 2 * 3 / 2];

        Yuv.FromRgb(rgb, 2, 2, nv12);

        CollectionAssert.AreEqual(new byte[] { (byte)y, (byte)y, (byte)y, (byte)y, (byte)u, (byte)v }, nv12);
    }
}
