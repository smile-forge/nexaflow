using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Features.Audio.ViewModels;

/// <summary>What the player shows beside the transport — the queue, the lyrics, the tags and the player's own settings — as the assistant reads and sets it.</summary>
public sealed partial class AudioViewModel
{
    private static readonly string[] ArtExtensions = [".jpg", ".jpeg", ".png", ".bmp"];

    private IEnumerable<IClientTool> DetailTools() =>
    [
        new DelegateClientTool(
            "read_playlist",
            "List the audio player's queue: each track's number and name, and which one is current. Read-only.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => OnUiRead(ReadPlaylist),
            parallelizable: true),

        new DelegateClientTool(
            "read_lyrics",
            "Read the current track's lyrics, as the lyrics panel shows them: with the time each line starts at when they are synced, "
          + "and the line being sung now. Read-only.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => OnUiRead(ReadLyrics),
            parallelizable: true),

        new DelegateClientTool(
            "read_tags",
            "Read the current track's tags as the tag editor shows them (title, artist, album, genre, year, track number, comment, whether it has "
          + "cover art, and whether they can be changed here). Read-only.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => OnUiRead(ReadTags),
            parallelizable: true),

        new DelegateClientTool(
            "play_track",
            "Jump to the track at a place in the queue and play it, as double-clicking a row of the playlist does.",
            [new ClientToolParameter("track", "The track's number in the queue, from 1 (see read_playlist).", Type: "integer")],
            ToolSafety.SafeOperation,
            (args, _) => PlayTrackAsync(ToolArgs.IntOrNull(args, "track"))) { OnScreenOnly = true },

        new DelegateClientTool(
            "set_player_options",
            "Set the player's volume (0-100), and/or whether it keeps playing when its tab is left (background_play), as the volume slider and "
          + "the Background button do.",
            [new ClientToolParameter("volume", "Volume from 0 to 100.", Required: false, Type: "integer"),
             new ClientToolParameter("background_play", "True to keep playing in the background when the tab is left.", Required: false, Type: "boolean")],
            ToolSafety.SafeOperation,
            (args, _) => SetPlayerOptionsAsync(ToolArgs.IntOrNull(args, "volume"), args.ContainsKey("background_play") ? ToolArgs.Bool(args, "background_play") : null)),

        new DelegateClientTool(
            "edit_tags",
            "Change the current track's tags and write them into the file, as the tag editor's fields, Change art, Remove art and Save do. "
          + "Give only what should change.",
            [new ClientToolParameter("title", "The title.", Required: false),
             new ClientToolParameter("artist", "The artist.", Required: false),
             new ClientToolParameter("album", "The album.", Required: false),
             new ClientToolParameter("genre", "The genre.", Required: false),
             new ClientToolParameter("comment", "The comment.", Required: false),
             new ClientToolParameter("year", "The year, or empty for none.", Required: false),
             new ClientToolParameter("track_number", "The track's number on its album, or empty for none.", Required: false),
             new ClientToolParameter("art_path", "Full path of a picture (.jpg, .jpeg, .png or .bmp) to make the cover art.", Required: false),
             new ClientToolParameter("remove_art", "True to take the cover art off.", Required: false, Type: "boolean")],
            ToolSafety.RequiresApproval,
            (args, _) => EditTagsAsync(args)),
    ];

    private Task<ToolResult> OnUiRead(Func<ToolResult> read) => _shell.RunOnUiAsync(() => Task.FromResult(read()));

    private ToolResult ReadPlaylist()
    {
        if (Playlist.Count == 0) return ToolResult.Ok("no tracks", "The queue is empty.");
        var text = new StringBuilder($"Queue ({Playlist.Count} track(s)):");
        for (var i = 0; i < Playlist.Count; i++)
            text.Append('\n').Append(i + 1).Append(". ").Append(Playlist[i].Display).Append(Playlist[i].IsCurrent ? " (current)" : "");
        return ToolResult.Ok($"{Playlist.Count} track(s)", text.ToString());
    }

    private ToolResult ReadLyrics()
    {
        if (CurrentPath is null) return ToolResult.Error("no track", "No track is loaded.");
        if (!Lyrics.HasLyrics) return ToolResult.Ok("no lyrics", $"\"{ResolvedName()}\" has no lyrics.");

        var text = new StringBuilder(Lyrics.IsSynced ? "Synced lyrics ([m:ss] where each line starts; > marks the line being sung):" : "Lyrics:");
        foreach (var line in Lyrics.Lines)
        {
            text.Append('\n');
            if (Lyrics.IsSynced) text.Append(line.IsActive ? "> " : "  ").Append('[').Append(FormatTime(line.Time)).Append("] ");
            text.Append(line.Text);
        }
        return ToolResult.Ok($"{Lyrics.Lines.Count} line(s) of lyrics", text.ToString());
    }

    private ToolResult ReadTags()
    {
        if (CurrentPath is null || TagEditor is not { } tags) return ToolResult.Error("no track", "No track is loaded.");
        var text = new StringBuilder();
        text.Append("Title: ").Append(tags.Title).Append('\n');
        text.Append("Artist: ").Append(tags.Artist).Append('\n');
        text.Append("Album: ").Append(tags.Album).Append('\n');
        text.Append("Genre: ").Append(tags.Genre).Append('\n');
        text.Append("Year: ").Append(tags.Year).Append('\n');
        text.Append("Track number: ").Append(tags.Track).Append('\n');
        text.Append("Comment: ").Append(tags.Comment).Append('\n');
        text.Append("Cover art: ").Append(tags.ArtPreview is null ? "none" : "yes").Append('\n');
        text.Append(tags.CanSave ? "These can be changed (edit_tags)." : "These are for reading only: the track's file cannot be written from here.");
        if (tags.IsDirty) text.Append("\nThe tag editor holds changes that are not saved yet.");
        return ToolResult.Ok($"tags of \"{ResolvedName()}\"", text.ToString());
    }

    private async Task<ToolResult> PlayTrackAsync(int? track)
    {
        if (CurrentPath is null) return ToolResult.Error("no track", "No track is loaded.");
        if (track is not { } number || number < 1 || number > _queue.Count)
            return ToolResult.Error("no such track", $"'track' is from 1 to {_queue.Count}.");

        Task? switching = null;
        await _shell.RunOnUiAsync(() => switching = PlayAtAsync(number - 1));
        if (switching is not null) await switching;

        if (!IsPlaying) return ToolResult.Error("couldn't play", $"\"{ResolvedName()}\" could not be started; the page shows why.");
        return ToolResult.Ok($"track {_queue.CurrentIndex + 1} of {_queue.Count}", $"Playing \"{ResolvedName()}\"{ArtistSuffix()} — track {_queue.CurrentIndex + 1} of {_queue.Count}.");
    }

    private async Task<ToolResult> SetPlayerOptionsAsync(int? volume, bool? background)
    {
        if (volume is null && background is null)
            return ToolResult.Error("nothing to set", "Provide 'volume' (0-100) and/or 'background_play'.");
        if (volume is < 0 or > 100)
            return ToolResult.Error("invalid volume", "'volume' is from 0 to 100.");

        await _shell.RunOnUiAsync(() =>
        {
            if (volume is { } v) Volume = v / 100.0;
            if (background is { } b) BackgroundPlay = b;
        });
        return ToolResult.Ok("player options set", $"Volume is {(int)Math.Round(Volume * 100)}%; background play is {(BackgroundPlay ? "on" : "off")}.");
    }

    private async Task<ToolResult> EditTagsAsync(JsonObject args)
    {
        if (CurrentPath is null || TagEditor is not { } editor) return ToolResult.Error("no track", "No track is loaded, so there are no tags to change.");
        if (!editor.CanSave) return ToolResult.Error("read only", "This track's tags are for reading only: its file cannot be written from here.");

        string? title = ToolArgs.Str(args, "title"), artist = ToolArgs.Str(args, "artist"), album = ToolArgs.Str(args, "album"),
                genre = ToolArgs.Str(args, "genre"), comment = ToolArgs.Str(args, "comment"), year = ToolArgs.Str(args, "year"), number = ToolArgs.Str(args, "track_number"),
                artPath = ToolArgs.Str(args, "art_path");
        var removeArt = ToolArgs.Bool(args, "remove_art");
        foreach (var (name, value) in new[] { ("year", year), ("track_number", number) })
            if (!string.IsNullOrWhiteSpace(value) && !uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                return ToolResult.Error("invalid number", $"'{name}' is a whole number, or empty for none.");
        if (artPath is not null && removeArt)
            return ToolResult.Error("conflicting art", "Give 'art_path' or 'remove_art', not both.");
        if (artPath is not null && !ArtExtensions.Contains(Path.GetExtension(artPath), StringComparer.OrdinalIgnoreCase))
            return ToolResult.Error("not a picture", $"'art_path' is a {string.Join(", ", ArtExtensions)} picture.");
        if (title is null && artist is null && album is null && genre is null && comment is null && year is null && number is null && artPath is null && !removeArt)
            return ToolResult.Error("nothing to change", "Give at least one tag to change.");

        var saved = await _shell.RunOnUiAsync(async () =>
        {
            if (artPath is not null && !await editor.UseArtFromAsync(artPath)) return false;
            if (title is not null) editor.Title = title;
            if (artist is not null) editor.Artist = artist;
            if (album is not null) editor.Album = album;
            if (genre is not null) editor.Genre = genre;
            if (comment is not null) editor.Comment = comment;
            if (year is not null) editor.Year = year;
            if (number is not null) editor.Track = number;
            if (removeArt) editor.RemoveArtCommand.Execute(null);
            await editor.SaveCommand.ExecuteAsync(null);
            return !editor.IsDirty;
        });
        return saved
            ? ToolResult.Ok("tags saved", $"Saved the tags of \"{ResolvedName()}\".")
            : ToolResult.Error("couldn't save", "The tags could not be written to the file; the page shows why.");
    }
}
