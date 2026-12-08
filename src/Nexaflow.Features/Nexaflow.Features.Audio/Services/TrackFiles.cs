using System.IO;
using Nexaflow.Features.Audio.Models;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Audio.Services;

/// <summary>
/// A player's tracks as files, through the runtime's file system: the current track on this disk — what its decoders and TagLib open by
/// path, a track in an archive extracted to a copy, asked for once however many readers want it — its tags, and the lyrics beside it.
/// </summary>
public sealed class TrackFiles(IVirtualFileSystem vfs)
{
    /// <summary>The track <see cref="_local"/> is the copy on this disk of.</summary>
    private string? _localFor;

    /// <summary>The track as a file on this disk, asked once per track.</summary>
    private Task<string>? _local;

    /// <summary>What the track is called where it is, as the file browser names it.</summary>
    public string DisplayNameOf(string path) => vfs.GetDisplayName(path);

    /// <summary>Whether a track's tags may be written: TagLib rewrites the file with Windows' own calls, which only a file of this
    /// PC may be changed by — a location's file shows its tags, not to change.</summary>
    public bool CanWriteTags(string path) => !vfs.IsOnLocation(path);

    /// <summary><paramref name="path"/> as a file on this disk: as it is, or a copy of one in an archive.</summary>
    public Task<string> LocalCopyOf(string path)
    {
        if (_localFor != path || _local is null)
        {
            _localFor = path;
            _local    = MaterializeAsync(path);
        }
        return _local;
    }

    /// <summary>The tags of <paramref name="local"/>, read off the calling thread; blanks when it has none.</summary>
    public static Task<TrackTags> TagsOfAsync(string local) => Task.Run(() => TagService.Read(local));

    /// <summary>The lyrics of the track at <paramref name="path"/>: the <c>.lrc</c> beside it, else what its tags carry.</summary>
    public async Task<TrackLyrics> LyricsOfAsync(string path, TrackTags tags) =>
        TrackLyrics.Choose(await LyricsBesideAsync(Path.ChangeExtension(path, ".lrc")), tags.Lyrics);

    /// <summary>A track that cannot be had on this disk is handed over as it is, and its decoder says why it cannot play.</summary>
    private async Task<string> MaterializeAsync(string path)
    {
        try { return await vfs.MaterializeFileAsync(path); }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException) { return path; }
    }

    /// <summary>The text of the <c>.lrc</c> beside a track — empty when it is there but cannot be read, null when there is none.</summary>
    private async Task<string?> LyricsBesideAsync(string lrc)
    {
        try
        {
            return await vfs.ExistsAsync(lrc) ? await vfs.ReadAllTextAsync(lrc) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return string.Empty;
        }
    }
}
