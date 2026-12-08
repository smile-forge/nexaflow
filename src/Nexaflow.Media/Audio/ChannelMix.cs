namespace Nexaflow.Media.Audio;

/// <summary>
/// Interleaved frames from one channel count to another, in WAVE's channel order: folded to mono by averaging, spread from mono to
/// every channel, 5.1 and 7.1 folded to stereo with their centre and surrounds 3 dB down and the low-frequency channel left out,
/// the whole scaled so the fold cannot clip; any other pair of layouts keeps the channels both have and leaves the rest silent.
/// </summary>
public static class ChannelMix
{
    /// <summary>Gain of a centre or surround channel folded into a front one: -3 dB.</summary>
    private const float Side = 0.70710678f;

    /// <param name="from">Whole frames of <paramref name="fromChannels"/>.</param>
    /// <param name="to">Room for as many frames of <paramref name="toChannels"/>.</param>
    public static void Mix(ReadOnlySpan<float> from, int fromChannels, Span<float> to, int toChannels)
    {
        int frames = from.Length / fromChannels;
        if (to.Length < frames * toChannels) throw new ArgumentException("There is not room for every frame.", nameof(to));

        if (fromChannels == toChannels)
        {
            from[..(frames * fromChannels)].CopyTo(to);
            return;
        }

        for (int f = 0; f < frames; f++)
        {
            var frame = from.Slice(f * fromChannels, fromChannels);
            var into = to.Slice(f * toChannels, toChannels);
            if (toChannels == 1) into[0] = Average(frame);
            else if (fromChannels == 1) into.Fill(frame[0]);
            else if (toChannels == 2 && fromChannels == 6) FoldToStereo(frame, surrounds: 1, into);
            else if (toChannels == 2 && fromChannels == 8) FoldToStereo(frame, surrounds: 2, into);
            else
            {
                int shared = Math.Min(fromChannels, toChannels);
                frame[..shared].CopyTo(into);
                into[shared..].Clear();
            }
        }
    }

    private static float Average(ReadOnlySpan<float> frame)
    {
        float sum = 0;
        foreach (var sample in frame) sum += sample;
        return sum / frame.Length;
    }

    /// <summary>
    /// 5.1 (front left, front right, centre, low frequency, back left, back right) or 7.1 (5.1, then side left and side right)
    /// to stereo: each side its front, the centre and its surrounds.
    /// </summary>
    private static void FoldToStereo(ReadOnlySpan<float> frame, int surrounds, Span<float> into)
    {
        float scale = 1f / (1f + Side * (1 + surrounds));
        float centre = Side * frame[2];
        float left = frame[0] + centre + Side * frame[4], right = frame[1] + centre + Side * frame[5];
        if (surrounds == 2)
        {
            left += Side * frame[6];
            right += Side * frame[7];
        }
        into[0] = left * scale;
        into[1] = right * scale;
    }
}
