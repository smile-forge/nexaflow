using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Video.Models;

namespace Nexaflow.Features.Video.ViewModels;

/// <summary>The player's transport as the assistant drives it: the controls the person has under the picture, so that nothing in the bar needs a hand.</summary>
public sealed partial class VideoViewModel
{
    private const double SlowestRate = 0.25, FastestRate = 4;

    private IEnumerable<IClientTool> TransportTools() =>
    [
        new DelegateClientTool(
            "video_playback",
            "Play, pause or toggle the open video, or step its playhead back or forward by "
          + "5 seconds, as the play / pause and step buttons under the picture do.",
            [new ClientToolParameter("action", "One of: play, pause, toggle, step_back, step_forward.",
                                     Choices: ["play", "pause", "toggle", "step_back", "step_forward"])],
            ToolSafety.SafeOperation,
            (args, _) => PlaybackAsync(ToolArgs.Str(args, "action"))) { OnScreenOnly = true },

        new DelegateClientTool(
            "video_set_sound",
            "Set the open video's volume (0-100) and/or mute or unmute it, as the volume slider and mute button do.",
            [new ClientToolParameter("volume", "Volume from 0 to 100.", Required: false, Type: "integer"),
             new ClientToolParameter("muted", "True to mute, false to unmute.", Required: false, Type: "boolean")],
            ToolSafety.SafeOperation,
            (args, _) => SetSoundAsync(ToolArgs.IntOrNull(args, "volume"), args.ContainsKey("muted") ? ToolArgs.Bool(args, "muted") : null)),

        new DelegateClientTool(
            "video_set_speed",
            $"Set the open video's playback speed as a multiple of normal ({SlowestRate.ToString(CultureInfo.InvariantCulture)} to {FastestRate.ToString(CultureInfo.InvariantCulture)}; 1 is normal), as the speed menu does.",
            [new ClientToolParameter("speed", "The speed, e.g. 1, 1.25, 1.5 or 2.", Type: "number")],
            ToolSafety.SafeOperation,
            (args, _) => SetSpeedAsync(ToolArgs.DoubleOrNull(args, "speed"))),

        new DelegateClientTool(
            "video_set_subtitles",
            "Show one of the open video's subtitle tracks, or turn them off, as the closed-caption menu does. Without 'track' it lists "
          + "the tracks the video has.",
            [new ClientToolParameter("track", "The track's name or number as listed, or 'off'.", Required: false)],
            ToolSafety.SafeOperation,
            (args, _) => SetSubtitlesAsync(ToolArgs.Str(args, "track"))),

        new DelegateClientTool(
            "video_go_to_scene",
            "Jump to a scene of the open video, as the scene strip's thumbnails do, and play from there. Without 'scene' it lists the "
          + "scenes (their numbers and times) the strip has sampled. Approval-gated, like seek.",
            [new ClientToolParameter("scene", "The scene's number as listed, from 1.", Required: false, Type: "integer")],
            ToolSafety.RequiresApproval,
            (args, _) => GoToSceneAsync(ToolArgs.IntOrNull(args, "scene"))) { OnScreenOnly = true },

        new DelegateClientTool(
            "video_cut_out_frame",
            "Cut the frame at the playhead out of the open video, at the video's own size, into a picture saved as a draft and open it in "
          + "the picture editor, as the cut-out button does. Pauses the video.",
            [],
            ToolSafety.RequiresApproval,
            (_, _) => CutOutFrameAsync()) { OnScreenOnly = true },
    ];

    private Task<T> OnUiResult<T>(Func<T> read) => _shell is null ? Task.FromResult(read()) : _shell.RunOnUiAsync(() => Task.FromResult(read()));

    private async Task<ToolResult> PlaybackAsync(string? action)
    {
        var verb = action?.ToLowerInvariant();
        if (verb is not ("play" or "pause" or "toggle" or "step_back" or "step_forward"))
            return ToolResult.Error("invalid action", $"Unknown action '{action}'. Use one of: play, pause, toggle, step_back, step_forward.");
        if (HasError)
            return ToolResult.Error("video failed", "The video failed to open, so it cannot be played.");

        await OnUi(() =>
        {
            switch (verb)
            {
                case "play":         if (!_player.IsPlaying) TogglePlayPauseCommand.Execute(null); break;
                case "pause":        if (_player.IsPlaying)  TogglePlayPauseCommand.Execute(null); break;
                case "toggle":       TogglePlayPauseCommand.Execute(null);                         break;
                case "step_back":    StepBackCommand.Execute(null);                                break;
                case "step_forward": StepForwardCommand.Execute(null);                             break;
            }
        }).ConfigureAwait(true);

        return verb switch
        {
            "play"         => ToolResult.Ok("playing", "Playing."),
            "pause"        => ToolResult.Ok("paused", "Paused."),
            "toggle"       => ToolResult.Ok("toggled playback", "Toggled playback."),
            "step_back"    => ToolResult.Ok("stepped back", $"Stepped back {SkipStep.TotalSeconds:0} seconds."),
            _              => ToolResult.Ok("stepped forward", $"Stepped forward {SkipStep.TotalSeconds:0} seconds."),
        };
    }

    private async Task<ToolResult> SetSoundAsync(int? volume, bool? muted)
    {
        if (volume is null && muted is null)
            return ToolResult.Error("nothing to set", "Provide 'volume' (0-100) and/or 'muted'.");
        if (volume is < 0 or > 100)
            return ToolResult.Error("invalid volume", "'volume' is from 0 to 100.");

        await OnUi(() =>
        {
            if (volume is { } v) Volume = v;
            if (muted is { } m && m != IsMuted) ToggleMuteCommand.Execute(null);
        }).ConfigureAwait(true);

        var now = IsMuted ? $"muted, volume {Volume}%" : $"volume {Volume}%";
        return ToolResult.Ok(now, $"Sound is now {now}.");
    }

    private async Task<ToolResult> SetSpeedAsync(double? speed)
    {
        if (speed is not { } rate || rate < SlowestRate || rate > FastestRate)
            return ToolResult.Error("invalid speed", $"Provide 'speed' from {SlowestRate.ToString(CultureInfo.InvariantCulture)} to {FastestRate.ToString(CultureInfo.InvariantCulture)}.");

        await OnUi(() => PlaybackRate = rate).ConfigureAwait(true);
        return ToolResult.Ok($"speed {RateLabel}", $"Playing at {RateLabel}.");
    }

    private async Task<ToolResult> SetSubtitlesAsync(string? track)
    {
        var tracks = await OnUiResult(() => { RefreshSubtitleTracks(); return SubtitleTracks.ToList(); }).ConfigureAwait(true);
        if (tracks.Count <= 1)
            return ToolResult.Ok("no subtitles", HasSubtitles
                ? "The video has subtitle tracks, but they are known only once it has played; play it and ask again."
                : "The video has no subtitle tracks.");

        if (string.IsNullOrWhiteSpace(track))
            return ToolResult.Ok($"{tracks.Count - 1} subtitle track(s)", DescribeTracks(tracks));

        SubtitleTrackOption? chosen = track.Trim().Equals("off", StringComparison.OrdinalIgnoreCase) ? tracks[0]
            : int.TryParse(track, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= 1 && number < tracks.Count ? tracks[number]
            : tracks.Skip(1).FirstOrDefault(t => t.Label.Contains(track.Trim(), StringComparison.OrdinalIgnoreCase));
        if (chosen is null)
            return ToolResult.Error("no such track", $"No subtitle track '{track}'.\n{DescribeTracks(tracks)}");

        await OnUi(() => SetSubtitleCommand.Execute(chosen)).ConfigureAwait(true);
        return ToolResult.Ok(chosen.Id is null ? "subtitles off" : $"subtitles: {chosen.Label}",
                             chosen.Id is null ? "Subtitles are off." : $"Showing the subtitles \"{chosen.Label}\".");
    }

    private static string DescribeTracks(IReadOnlyList<SubtitleTrackOption> tracks)
    {
        var text = new StringBuilder("Subtitle tracks (use the number, the name, or 'off'):");
        for (var i = 1; i < tracks.Count; i++)
            text.Append('\n').Append(i).Append(". ").Append(tracks[i].Label).Append(tracks[i].IsShown ? " (shown)" : "");
        return text.ToString();
    }

    private async Task<ToolResult> GoToSceneAsync(int? scene)
    {
        var scenes = await OnUiResult(() => Keyframes.ToList()).ConfigureAwait(true);
        if (scenes.Count == 0)
            return ToolResult.Ok("no scenes yet", "The scene strip has not sampled any scenes yet (it fills in as the video is read); try again shortly.");

        if (scene is null)
        {
            var text = new StringBuilder("Scenes (their number, then where they start):");
            for (var i = 0; i < scenes.Count; i++)
                text.Append('\n').Append(i + 1).Append(". ").Append(scenes[i].TimeLabel);
            return ToolResult.Ok($"{scenes.Count} scene(s)", text.ToString());
        }

        if (scene < 1 || scene > scenes.Count)
            return ToolResult.Error("no such scene", $"'scene' is from 1 to {scenes.Count}.");

        var chosen = scenes[scene.Value - 1];
        await OnUi(() => SeekToKeyframeCommand.Execute(chosen)).ConfigureAwait(true);
        return ToolResult.Ok($"scene {scene} at {chosen.TimeLabel}", $"Jumped to scene {scene}, at {chosen.TimeLabel}.");
    }

    private async Task<ToolResult> CutOutFrameAsync()
    {
        if (_shell is null || HasError || !IsLoaded)
            return ToolResult.Error("not ready", "The video is not open, so no frame can be cut out of it.");

        var at = PositionDisplay;
        await CutOutFrameCommand.ExecuteAsync(null).ConfigureAwait(true);
        return ToolResult.Ok($"cut out the frame at {at}", $"Cut the frame at {at} out into the picture editor.");
    }
}

