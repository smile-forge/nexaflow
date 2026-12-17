using Nexaflow.Media.Audio;
using Nexaflow.IO.Common.Sound;

namespace Nexaflow.Features.Audio.Services;

/// <summary>
/// A stretch of a track as a model hears it: decoded whatever the format, mixed to mono, at the 16 kHz speech models
/// read (<see cref="ConvertedSound"/>). Thirty seconds at most — a speech model's window; past it, what was heard would be silently cut.
/// </summary>
internal static class TrackClip
{
    public static readonly TimeSpan Longest = TimeSpan.FromSeconds(30);

    /// <summary>Up to <paramref name="length"/> of the track at <paramref name="path"/> from <paramref name="start"/>,
    /// as a 16-bit mono WAV, and how much it holds — less than asked near the end, nothing past it.</summary>
    public static (byte[] Wav, TimeSpan Length) Read(SoundFiles songs, string path, TimeSpan start, TimeSpan length)
    {
        using ISoundSource sound = new ConvertedSound(songs.Open(path), WavAudio.SpeechRate, 1);
        var remaining = sound.Length - start;
        if (remaining <= TimeSpan.Zero) return (WavAudio.Write([], WavAudio.SpeechRate), TimeSpan.Zero);
        sound.Seek((long)(start.TotalSeconds * WavAudio.SpeechRate));

        var wanted = new[] { length, Longest, remaining }.Min();
        var buffer = new float[(int)(wanted.TotalSeconds * WavAudio.SpeechRate)];
        int read = 0, n;
        while (read < buffer.Length && (n = sound.Read(buffer.AsSpan(read))) > 0) read += n;

        return (WavAudio.Write(Pcm16.FromSamples(buffer.AsSpan(0, read)), WavAudio.SpeechRate), TimeSpan.FromSeconds((double)read / WavAudio.SpeechRate));
    }
}
