using Nexaflow.Features.Audio.Services;

namespace Nexaflow.Features.Audio.Models;

/// <summary>
/// The words of a track and whether they keep time: synced lines from an <c>.lrc</c> beside it, else the unsynced lyrics its tags
/// carry, one line each, else none.
/// </summary>
public sealed record TrackLyrics(IReadOnlyList<LyricLine> Lines, bool Synced)
{
    public static TrackLyrics None { get; } = new([], false);

    /// <summary>
    /// The lyrics a track has: <paramref name="lrc"/>, the text of the <c>.lrc</c> beside it (null when there is none), wins over
    /// <paramref name="embedded"/>, the unsynced lyrics in its tags. An <c>.lrc</c> that is there but unreadable is read as empty:
    /// it was meant to be the lyrics, so the tags' are not offered in its place.
    /// </summary>
    public static TrackLyrics Choose(string? lrc, string? embedded)
    {
        if (lrc is not null) return new TrackLyrics(LrcParser.Parse(lrc), Synced: true);
        if (string.IsNullOrWhiteSpace(embedded)) return None;
        return new TrackLyrics([.. embedded.Split('\n').Select(line => new LyricLine(TimeSpan.Zero, line.TrimEnd('\r')))], Synced: false);
    }
}
