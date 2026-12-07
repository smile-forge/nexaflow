namespace Nexaflow.Features.Scratchpad.Models;

/// <summary>An at-a-glance view of one board note for the AI tools — id, appearance, placement, content.</summary>
public sealed record NoteSnapshot(
    string Id, string Color, string Shape, bool Pinned, string TimeLeft,
    int X, int Y, int Width, int Height, string Content)
{
    /// <summary>What <paramref name="note"/> is at <paramref name="now"/>: its short id (the first eight of its guid), and how long it has left.</summary>
    public static NoteSnapshot Of(PostItNote note, DateTimeOffset now) => new(
        note.Id.ToString("N")[..8],
        note.Color, note.Shape, note.ExpiresAt is null, TimeLeftAt(note.ExpiresAt, now),
        (int)note.X, (int)note.Y, (int)note.Width, (int)note.Height,
        note.Content ?? string.Empty);

    private static string TimeLeftAt(DateTimeOffset? expires, DateTimeOffset now)
    {
        if (expires is not { } at) return "pinned";
        var left = at - now;
        if (left <= TimeSpan.Zero) return "expiring";
        return left.TotalHours >= 1 ? $"{(int)left.TotalHours}h {left.Minutes}m left" : $"{left.Minutes}m left";
    }
}
