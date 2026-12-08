namespace Nexaflow.Media.Audio;

/// <summary>
/// Frames from the channel order Vorbis I defines for three to eight channels — which Opus's surround mapping shares — to WAVE's,
/// which the channel mix and the playback stream read: Vorbis puts the centre between the fronts and the low-frequency channel
/// last, WAVE puts both straight after the fronts. Mono, stereo and quad are the same in both.
/// </summary>
public static class VorbisChannelOrder
{
    // For each channel count, the Vorbis channel each WAVE channel is taken from.
    private static readonly int[][] FromVorbis =
    [
        [], [0], [0, 1],
        [0, 2, 1],                     // L C R                → FL FR FC
        [0, 1, 2, 3],                  // FL FR RL RR          → the same
        [0, 2, 1, 3, 4],               // FL C FR RL RR        → FL FR FC BL BR
        [0, 2, 1, 5, 3, 4],            // FL C FR RL RR LFE    → FL FR FC LFE BL BR
        [0, 2, 1, 6, 3, 4, 5],         // FL C FR SL SR RC LFE → FL FR FC LFE BL BR BC
        [0, 2, 1, 7, 5, 6, 3, 4],      // FL C FR SL SR RL RR LFE → FL FR FC LFE BL BR SL SR
    ];

    /// <summary>Reorders whole frames of <paramref name="channels"/> in place; past eight channels there is no defined order, and
    /// nothing moves.</summary>
    public static void ToWave(Span<float> interleaved, int channels)
    {
        if (channels <= 2 || channels >= FromVorbis.Length) return;
        var map = FromVorbis[channels];
        Span<float> frame = stackalloc float[channels];
        for (int at = 0; at + channels <= interleaved.Length; at += channels)
        {
            var span = interleaved.Slice(at, channels);
            span.CopyTo(frame);
            for (int c = 0; c < channels; c++) span[c] = frame[map[c]];
        }
    }
}
