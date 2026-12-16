using Nexaflow.Media.Audio;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Components.Media;

/// <summary>
/// Every clip in the corpus's <c>audio-formats/</c> — written by ffmpeg's own encoders — decodes through <see cref="SoundFiles"/>, the
/// audio page's way in, as the tone it holds: about a quarter second of it, and loud, not silence. A clip the sweep opens without the
/// page crashing proves little if what it would play was nothing.
/// </summary>
[TestClass]
[CoversNode("media-sound-files")]
public class AudioFormatSamplesTests
{
    [TestMethod]
    [DataRow("tone.aac")]
    [DataRow("tone.flac")]
    [DataRow("tone.m4a")]
    [DataRow("tone.mp3")]
    [DataRow("tone.ogg")]
    [DataRow("tone.opus")]
    [DataRow("tone.wma")]
    public void AnAudioSample_DecodesAsTheToneItHolds(string name)
    {
        using var sound = SystemMedia.Songs.Open(TestSampleData.Path("audio-formats", name));
        Assert.IsTrue(sound.SampleRate > 0 && sound.Channels > 0, $"{name}: {sound.SampleRate} Hz, {sound.Channels} channel(s)");

        var buffer = new float[sound.Channels * 4096];
        long frames = 0;
        var peak = 0f;
        for (int read; (read = sound.Read(buffer)) > 0;)
        {
            frames += read / sound.Channels;
            for (var i = 0; i < read; i++) peak = Math.Max(peak, Math.Abs(buffer[i]));
        }

        // A quarter second, give or take what each codec pads its frames with.
        var seconds = (double)frames / sound.SampleRate;
        Assert.IsTrue(seconds is > 0.2 and < 0.4, $"{name}: {seconds:F3} s");
        Assert.IsTrue(peak > 0.05f, $"{name}: the tone decoded to near silence ({peak:F3})");
    }
}
