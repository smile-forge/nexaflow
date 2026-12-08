namespace Nexaflow.Features.Audio.Models;

/// <summary>
/// The tracks a player plays, in order, and which of them is current. Only audio files enter it, whatever it is handed, and the
/// current track stays the current one when the order changes around it — a reorder moves the list, never what is playing.
/// </summary>
public sealed class PlayQueue
{
    private readonly List<string> _tracks = [];

    /// <summary>A queue of the audio among <paramref name="paths"/>, on the one at <paramref name="start"/> (clamped into it).</summary>
    public PlayQueue(IEnumerable<string> paths, int start) => Replace(paths, start);

    public IReadOnlyList<string> Tracks => _tracks;

    public int Count => _tracks.Count;

    /// <summary>Where the current track stands, or -1 for an empty queue.</summary>
    public int CurrentIndex { get; private set; } = -1;

    /// <summary>The current track's path, or null when there is none.</summary>
    public string? Current => CurrentIndex >= 0 && CurrentIndex < _tracks.Count ? _tracks[CurrentIndex] : null;

    /// <summary>More than one track: what makes a playlist, a counter and skipping worth showing.</summary>
    public bool HasMany => _tracks.Count > 1;

    public bool HasNext => CurrentIndex >= 0 && CurrentIndex < _tracks.Count - 1;

    public bool HasPrevious => CurrentIndex > 0;

    /// <summary>"3 / 12" — the current track counted from one — or empty for a single track.</summary>
    public string PositionText => HasMany ? $"{CurrentIndex + 1} / {_tracks.Count}" : string.Empty;

    /// <summary>Whether the audio among <paramref name="paths"/> is exactly this queue, in this order.</summary>
    public bool Holds(IEnumerable<string> paths) => _tracks.SequenceEqual(paths.Where(AudioFileTypes.IsAudio));

    /// <summary>Makes the queue the audio among <paramref name="paths"/>, on <paramref name="start"/>; refused (false) when there is
    /// none, so an empty request never blanks a player.</summary>
    public bool Replace(IEnumerable<string> paths, int start)
    {
        var tracks = paths.Where(AudioFileTypes.IsAudio).ToList();
        if (tracks.Count == 0 && _tracks.Count > 0) return false;

        _tracks.Clear();
        _tracks.AddRange(tracks);
        CurrentIndex = _tracks.Count == 0 ? -1 : Math.Clamp(start, 0, _tracks.Count - 1);
        return _tracks.Count > 0;
    }

    /// <summary>Makes the track at <paramref name="index"/> current; false when there is none there.</summary>
    public bool MoveTo(int index)
    {
        if (index < 0 || index >= _tracks.Count) return false;
        CurrentIndex = index;
        return true;
    }

    /// <summary>Moves the track at <paramref name="from"/> to <paramref name="to"/> (where it ends up), keeping the current track
    /// current wherever it now stands; false when either is outside the queue or they are the same.</summary>
    public bool Move(int from, int to)
    {
        if (from < 0 || to < 0 || from >= _tracks.Count || to >= _tracks.Count || from == to) return false;

        var current = Current;
        var track = _tracks[from];
        _tracks.RemoveAt(from);
        _tracks.Insert(to, track);
        if (current is not null) CurrentIndex = _tracks.IndexOf(current);
        return true;
    }
}
