using System.Globalization;

using Nexaflow.Features.Audio.Models;
using Nexaflow.Features.Audio.Services;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;

namespace Nexaflow.Features.Audio.ViewModels;

/// <summary>The player as the assistant sees and drives it: its context, its grant and its client tools.</summary>
public sealed partial class AudioViewModel
{
    public string GetContext()
    {
        if (CurrentPath is null) return "Audio player — no track loaded.";
        var state = IsPlaying ? "playing" : "paused";
        var name = string.IsNullOrWhiteSpace(Title) ? FileName : Title;
        var who = string.IsNullOrWhiteSpace(Artist) ? "" : $" by {Artist}";
        var queue = _queue.HasMany ? $" (track {_queue.CurrentIndex + 1} of {_queue.Count})" : "";
        return $"Audio player — {state} \"{name}\"{who}{queue}.";
    }

    /// <summary>Scope boundary = the loaded track's path, so two pinned players on different files stay
    /// distinguishable; null when the queue is empty (nothing to act on).</summary>
    public string? GetSecurityContext() => CurrentPath;

    /// <summary>The tracks this tab plays — what the user has it hold.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFiles(_queue.Tracks);

    public string? GetAiSystemPromptGuidance() =>
        "An audio player tab is open. Call read_now_playing to read the current track, play state, position and "
      + "queue, and control_playback / seek / next_track / previous_track to drive playback. listen_to_track hands "
      + "you up to 30 seconds of the track: the recording itself when you can hear audio, otherwise a transcript of "
      + "the words in it. Describe only what that gave you; never claim to have heard more of the track than it did. "
      + "read_playlist, read_lyrics and read_tags give the queue, the lyrics and the tags; play_track jumps to a queue "
      + "entry; set_player_options sets the volume and background play; edit_tags writes tags and cover art into the file.";

    /// <summary>
    /// Client tools for the player. All are reversible view-state changes (play/pause/seek/skip) or pure
    /// reads, so every one is <see cref="ToolSafety.SafeOperation"/>. Every tool that mutates UI-bound playback
    /// state marshals the change through <see cref="IShellServices.RunOnUiAsync(System.Action)"/> because
    /// client tools run off the UI thread and features must never touch the dispatcher.
    /// </summary>
    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // ── Pure read: report transport state (no UI mutation, so no marshalling) ──
        new DelegateClientTool(
            "read_now_playing",
            "Report the audio player's state: playing/paused, the resolved track title and artist, "
          + "position and duration, and the track's place in the queue. Read-only.",
            [],
            ToolSafety.SafeOperation,
                (_, _) => Task.FromResult(ReadNowPlaying()),
                parallelizable: true),

            // ── Pure read: a stretch of the track to hear (decoded off the UI thread; nothing changes) ──
            new DelegateClientTool(
                "listen_to_track",
                "Hear part of the current track: up to 30 seconds from a position. A model that can hear audio receives "
              + "the recording; otherwise the workspace's speech model transcribes the words in it.",
                [new ClientToolParameter("start", "Where to start: whole seconds or mm:ss. Omit for the current position.", Required: false),
                 new ClientToolParameter("seconds", "How much to hear, up to 30. Omit for 30.", Required: false)],
                ToolSafety.SafeOperation,
                (args, ct) => ListenAsync(ToolArgs.Str(args, "start"), ToolArgs.Str(args, "seconds"), ct),
                parallelizable: true) { Needs = [AiAbility.SpeechIn] },

        // ── Transport control (reversible; marshalled to the UI thread) ──
        new DelegateClientTool(
            "control_playback",
            "Start, pause, toggle or stop playback of the current track.",
            [new ClientToolParameter("action", "One of: play, pause, toggle, stop.")],
            ToolSafety.SafeOperation,
            (args, _) => ControlPlaybackAsync(ToolArgs.Str(args, "action"))) { OnScreenOnly = true },

        new DelegateClientTool(
            "seek",
            "Seek the current track to a position given as whole seconds (e.g. 90) or mm:ss / h:mm:ss (e.g. 1:30).",
            [new ClientToolParameter("position", "Target position: seconds, or mm:ss.")],
            ToolSafety.SafeOperation,
            (args, _) => SeekAsync(ToolArgs.Str(args, "position"))),

        new DelegateClientTool(
            "next_track",
            "Advance to the next track in the queue (stops at the last one).",
            [],
            ToolSafety.SafeOperation,
            (_, _) => NavigateAsync(forward: true)),

        new DelegateClientTool(
            "previous_track",
            "Go back to the previous track in the queue (stops at the first one).",
            [],
            ToolSafety.SafeOperation,
            (_, _) => NavigateAsync(forward: false)),

        .. DetailTools(),
    ];

    /// <summary>Resolved display name for the current track — the tag title, else the loaded file name,
    /// else the current path's basename (so a not-yet-loaded track still reads honestly, not blank).</summary>
    private string ResolvedName()
    {
        if (!string.IsNullOrWhiteSpace(Title)) return Title;
        if (!string.IsNullOrWhiteSpace(FileName)) return FileName;
        return CurrentPath is null ? "(no track)" : _files.DisplayNameOf(CurrentPath);
    }

    /// <summary>read_now_playing body — a pure read of transport state (never mutates, so never marshals).</summary>
    private ToolResult ReadNowPlaying()
    {
        if (CurrentPath is null)
            return ToolResult.Ok("no track", "No track is loaded in the audio player.");

        var name = ResolvedName();
        var lines = new List<string>
        {
            $"State: {(IsPlaying ? "playing" : "paused")}",
            $"Track: {name}",
            $"Artist: {(string.IsNullOrWhiteSpace(Artist) ? "unknown" : Artist)}",
        };
        if (!string.IsNullOrWhiteSpace(Album)) lines.Add($"Album: {Album}");
        lines.Add($"Position: {PositionText} / {DurationText}");
        lines.Add(_queue.HasMany ? $"Queue: track {_queue.CurrentIndex + 1} of {_queue.Count}" : "Queue: single track");

        return ToolResult.Ok($"{(IsPlaying ? "playing" : "paused")} \"{name}\"{ArtistSuffix()}", string.Join("\n", lines));
    }

    /// <summary>listen_to_track body — decodes a stretch of the current track into a recording for the model. A pure
    /// read of the file, so it runs off the UI thread and marshals nothing.</summary>
    private async Task<ToolResult> ListenAsync(string? startText, string? secondsText, CancellationToken ct)
    {
        if (CurrentPath is not { } path)
            return ToolResult.Error("no track", "No track is loaded, so there is nothing to listen to.");

        TimeSpan start = Position;
        if (!string.IsNullOrWhiteSpace(startText))
        {
            if (PlayheadPosition.Parse(startText) is not { } parsed)
                return ToolResult.Error("invalid position", $"Couldn't read a position from '{startText}'. Give whole seconds (e.g. 90) or mm:ss (e.g. 1:30).");
            start = parsed;
        }

        var length = TrackClip.Longest;
        if (!string.IsNullOrWhiteSpace(secondsText))
        {
            if (!double.TryParse(secondsText, NumberStyles.Any, CultureInfo.InvariantCulture, out var seconds) || seconds <= 0)
                return ToolResult.Error("invalid length", $"Couldn't read a length from '{secondsText}'. Give a number of seconds up to 30.");
            length = TimeSpan.FromSeconds(Math.Min(seconds, TrackClip.Longest.TotalSeconds));
        }

        (byte[] Wav, TimeSpan Length) clip;
        var local = await _files.LocalCopyOf(path);
        try { clip = await Task.Run(() => TrackClip.Read(_songs, local, start, length), ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return ToolResult.Error("couldn't read the track", $"The track couldn't be decoded: {ex.Message}");
        }

        var name = ResolvedName();
        if (clip.Length == TimeSpan.Zero)
            return ToolResult.Ok("nothing to hear", $"\"{name}\" ends before {FormatTime(start)}, so there is nothing to hear there.");

        return ToolResult.Ok($"listened to {clip.Length.TotalSeconds:0} s of \"{name}\"",
                             $"Attached {clip.Length.TotalSeconds:0} s of \"{name}\"{ArtistSuffix()} from {FormatTime(start)}.")
            with { Audio = [new ContextAudio(clip.Wav, $"\"{name}\" from {FormatTime(start)}")] };
    }

    /// <summary>control_playback body — sets/toggles playback through the existing transport methods. The state
    /// change touches UI-bound properties, so it is marshalled to the UI thread; errors when nothing is loaded.</summary>
    private async Task<ToolResult> ControlPlaybackAsync(string? action)
    {
        var verb = action?.ToLowerInvariant();
        if (verb is not ("play" or "pause" or "toggle" or "stop"))
            return ToolResult.Error("invalid action",
                $"Unknown action '{action}'. Use one of: play, pause, toggle, stop.");

        if (CurrentPath is null)
            return ToolResult.Error("no track", "No track is loaded, so there is nothing to control.");

        var starts = verb == "play" || (verb == "toggle" && !IsPlaying);
        await _shell.RunOnUiAsync(async () =>
        {
            switch (verb)
            {
                case "play":   if (!IsPlaying) await StartPlaybackAsync(); break;
                case "pause":  if (IsPlaying)  await PlayPause();          break;   // PlayPause pauses when currently playing
                case "toggle": await PlayPause();                          break;
                case "stop":   Stop();                                     break;
            }
            return true;
        });

        // A start that did not take — the track would not load, or there is nothing to play it through — is not a pause.
        if (starts && !IsPlaying)
            return ToolResult.Error("couldn't play", $"\"{ResolvedName()}\" could not be started; the page shows why.");

        var state = IsPlaying ? "playing" : verb == "stop" ? "stopped" : "paused";
        return ToolResult.Ok(state, $"Playback {state} — \"{ResolvedName()}\" at {PositionText} / {DurationText}.");
    }

    /// <summary>seek body — parses a seconds/mm:ss position and seeks the engine. UI-bound (Position/lyrics), so
    /// the seek is marshalled; errors when nothing is loaded or the position can't be parsed.</summary>
    private async Task<ToolResult> SeekAsync(string? positionText)
    {
        if (CurrentPath is null)
            return ToolResult.Error("no track", "No track is loaded to seek.");

        if (PlayheadPosition.Parse(positionText) is not { } target)
            return ToolResult.Error("invalid position",
                $"Couldn't read a position from '{positionText}'. Give whole seconds (e.g. 90) or mm:ss (e.g. 1:30).");

        bool ok = await _shell.RunOnUiAsync(async () =>
        {
            if (!await EnsureEngineLoadedAsync()) return false;
            _engine!.Seek(target);
            Position = _engine.Position;
            Lyrics.UpdatePosition(Position);
            return true;
        });

        return ok
            ? ToolResult.Ok($"seeked to {PositionText}", $"Seeked to {PositionText} of {DurationText}.")
            : ToolResult.Error("couldn't seek", "The track couldn't be loaded to seek to that position.");
    }

    /// <summary>next_track / previous_track body — steps the queue through the existing Next/Previous logic
    /// (which changes the current track and reloads UI-bound metadata), marshalled to the UI thread; no-ops at the ends.</summary>
    private async Task<ToolResult> NavigateAsync(bool forward)
    {
        if (CurrentPath is null)
            return ToolResult.Error("no track", "No track is loaded to navigate.");

        if (forward ? !HasNext : !HasPrevious)
            return ToolResult.Ok(
                forward ? "already at the last track" : "already at the first track",
                $"Already at the {(forward ? "last" : "first")} track ({_queue.CurrentIndex + 1} of {_queue.Count}).");

        Task? nav = null;
        await _shell.RunOnUiAsync(() => nav = forward ? Next() : Previous());
        if (nav is not null) await nav;

        return ToolResult.Ok(
            $"track {_queue.CurrentIndex + 1} of {_queue.Count}",
            $"Now on \"{ResolvedName()}\"{ArtistSuffix()} — track {_queue.CurrentIndex + 1} of {_queue.Count}.");
    }

    /// <summary>" by {Artist}" when an artist is known, else empty — for one-line now-playing summaries.</summary>
    private string ArtistSuffix() => string.IsNullOrWhiteSpace(Artist) ? "" : $" by {Artist}";
}
