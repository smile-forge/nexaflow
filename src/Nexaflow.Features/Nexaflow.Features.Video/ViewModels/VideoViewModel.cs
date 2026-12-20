using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Video.ClientTools;
using Nexaflow.Features.Video.Models;
using Nexaflow.Features.Video.Rendering;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;

namespace Nexaflow.Features.Video.ViewModels;

/// <summary>
/// The video page: what the player shows and the commands its controls run, over the clip's <see cref="VideoPlayer"/>. The
/// picture is the player's decoded frames (<see cref="Frames"/>), which the page's surface paints itself — so the transport bar,
/// click-to-pause, the scene strip and fullscreen are ordinary controls with nothing native in between.
/// <para>
/// Holds the engine, so it is <see cref="IDisposable"/> (the shell disposes it when the tab closes); it pauses when its tab is
/// left (<see cref="OnDeactivated"/>) and there is no autoplay. A fatal engine error raises <see cref="FatalError"/> so the shell
/// can close the tab with a notice.
/// </para>
/// </summary>
public sealed partial class VideoViewModel : ObservableObject, IPageViewModel, IContextPreview, IDisposable, ILoadsWhenUsed
{
    private const int KeyframeCount = 32;
    private const uint ThumbWidth = 160, ThumbHeight = 90;

    /// <summary>How far the step buttons and the arrow keys move the playhead.</summary>
    public static readonly TimeSpan SkipStep = TimeSpan.FromSeconds(5);

    /// <summary>How far a notch of the wheel or an arrow key moves the volume.</summary>
    public const int VolumeStep = 5;

    private readonly string _path;
    private readonly IShellServices? _shell;

    /// <summary>The runtime's file system the video is reached through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;

    private readonly VideoPlayer _player;
    private bool _loaded;
    private bool _disposed;
    private bool _syncingPosition;   // guards the timeline slider against a seek/echo loop
    private bool _hasSubtitleTracks;
    private VideoCaptureFrameTool? _captureTool;

    /// <summary>Raised (on the UI thread) when the engine hits an unrecoverable error or fails to open. The registration handles it
    /// by notifying the user and closing the tab.</summary>
    public event Action<string>? FatalError;

    public VideoViewModel(string path, IShellServices? shell, IVirtualFileSystem vfs, bool hardwareDecoding = false)
    {
        _path   = path;
        _shell  = shell;
        _vfs    = vfs;
        _player = new VideoPlayer(hardwareDecoding);

        _player.TimeChanged   += OnTimeChanged;
        _player.LengthChanged += OnLengthChanged;
        _player.Playing       += OnPlaying;
        _player.Paused        += OnPaused;
        _player.Stopped       += OnStopped;
        _player.Failed        += OnFailed;

        Keyframes.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasKeyframes));
            OnPropertyChanged(nameof(ShowSceneStrip));
        };
    }

    public string FilePath => _path;
    public string FileName => _vfs.GetDisplayName(_path);

    /// <summary>The container, as the file's extension names it ("MP4").</summary>
    private string Container => Path.GetExtension(_path).TrimStart('.').ToUpperInvariant();

    // ── Observable playback state ───────────────────────────────────────────

    /// <summary>The decoded picture the page's surface paints — in the tab and in the fullscreen window alike; null until the
    /// engine is open.</summary>
    [ObservableProperty] private IVideoFrames? _frames;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBigPlayButton), nameof(ShowPoster), nameof(IsContextReady))]
    private bool _isLoaded;

    [ObservableProperty] private bool _isLoading = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBigPlayButton))]
    private bool _isPlaying;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPoster))]
    private bool _hasPlayed;

    [ObservableProperty] private double _durationSeconds;
    [ObservableProperty] private double _positionSeconds;
    [ObservableProperty] private string _positionDisplay = "0:00";
    [ObservableProperty] private string _durationDisplay = "0:00";
    [ObservableProperty] private int _volume = 100;
    [ObservableProperty] private bool _isMuted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RateLabel))]
    private double _playbackRate = 1.0;

    [ObservableProperty] private bool _isInfoPanelVisible;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSceneStrip))]
    private bool _isSceneStripVisible = true;

    [ObservableProperty] private bool _isFullScreen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InfoSections))]
    private MediaInfo? _mediaInfo;

    /// <summary>What the info panel lists: the parsed media's sections, none before it is parsed.</summary>
    public IReadOnlyList<MediaInfoSection> InfoSections => MediaInfo?.Sections ?? [];

    /// <summary>The first keyframe, as the PNG it was taken as: the still over the surface until the user first presses play, and
    /// the context preview's picture.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPoster))]
    private byte[]? _posterPicture;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBigPlayButton), nameof(ShowPoster), nameof(IsContextReady))]
    private bool _hasError;

    [ObservableProperty] private string _errorMessage = string.Empty;

    /// <summary>The scene the playhead is in, lit in the strip; null before the strip has one.</summary>
    [ObservableProperty] private KeyframeViewModel? _currentKeyframe;

    /// <summary>The centre play affordance shows when loaded, not playing, and with no error.</summary>
    public bool ShowBigPlayButton => IsLoaded && !IsPlaying && !HasError;

    /// <summary>A first-frame still shown over the surface until the user first presses play.</summary>
    public bool ShowPoster => IsLoaded && !HasPlayed && !HasError && PosterPicture is not null;

    public string RateLabel => PlaybackRate == 1.0 ? "1×" : $"{PlaybackRate.ToString("0.##", CultureInfo.InvariantCulture)}×";

    /// <summary>Whether the file carries any subtitle/text tracks (controls the CC button's relevance).</summary>
    public bool HasSubtitles => _hasSubtitleTracks;

    public ObservableCollection<SubtitleTrackOption> SubtitleTracks { get; } = [];

    public ObservableCollection<KeyframeViewModel> Keyframes { get; } = [];

    public bool HasKeyframes => Keyframes.Count > 0;

    public bool ShowSceneStrip => IsSceneStripVisible && HasKeyframes;

    // ── Lifecycle ───────────────────────────────────────────────────────────

    /// <summary>The file has been opened and its facts read, or it could not be: until then the assistant has nothing to be told.</summary>
    public bool IsContextReady => IsLoaded || HasError;

    private Task? _firstRead;

    /// <inheritdoc/>
    public Task EnsureLoadedAsync() => _firstRead ??= LoadAsync();

    /// <summary>Opens the engine and parses the media off the UI thread (so opening a tab never blocks — a "Loading…" placeholder
    /// shows until ready), then starts sampling the scene strip. Idempotent.</summary>
    public async Task LoadAsync()
    {
        if (_loaded || _disposed) return;
        _loaded = true;

        try
        {
            // libVLC opens a file by its path on this disk: one in an archive or on a location is extracted to a copy first.
            var media = await MaterializeAsync().ConfigureAwait(false);
            long? size = null;
            try { size = (await _vfs.GetEntryAsync(_path).ConfigureAwait(false))?.Size; } catch (IOException) { /* size is cosmetic */ }

            var described = await _player.OpenAsync(media, FileName, Container, size, CancellationToken.None).ConfigureAwait(false);
            var durationMs = _player.DurationMs;
            await OnUi(() =>
            {
                if (_disposed) return;
                _hasSubtitleTracks = described.HasSubtitles;
                Frames          = _player.Frames;
                DurationSeconds = Math.Max(0, durationMs / 1000.0);
                DurationDisplay = Format(durationMs);
                MediaInfo       = described.Info;
                OnPropertyChanged(nameof(HasSubtitles));
                RefreshSubtitleTracks();
                IsLoaded        = true;
                IsLoading       = false;
            }).ConfigureAwait(false);

            _ = _player.SampleKeyframesAsync(KeyframeCount, ThumbWidth, ThumbHeight, still => OnUi(() => AddKeyframe(still)));
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        catch (Exception ex)
        {
            await OnUi(() => { IsLoading = false; Fatal(Str.Format("Video.Error.OpenFailedFormat", ex.Message)); }).ConfigureAwait(false);
        }
    }

    private async Task<string> MaterializeAsync()
    {
        try { return await _vfs.MaterializeFileAsync(_path).ConfigureAwait(false); }
        catch (Exception e) when (e is not OperationCanceledException) { return _path; }   // libVLC then says what it makes of the path
    }

    private void AddKeyframe(VideoStill still)
    {
        if (_disposed) return;
        var frame = new KeyframeViewModel { Position = still.At, Thumbnail = still.Png };
        Keyframes.Add(frame);
        PosterPicture ??= still.Png;
        MarkCurrentScene();
    }

    public void OnActivated() { }

    /// <summary>Tab switched away (or closing): stop the picture and sound by pausing.</summary>
    public void OnDeactivated() => _player.Pause();

    // ── Commands ────────────────────────────────────────────────────────────

    [RelayCommand]
    private void TogglePlayPause()
    {
        if (HasError) return;
        _player.TogglePlayback();
    }

    [RelayCommand]
    private void StepBack() => _player.JumpBy(-(long)SkipStep.TotalMilliseconds);

    [RelayCommand]
    private void StepForward() => _player.JumpBy((long)SkipStep.TotalMilliseconds);

    [RelayCommand]
    private void ToggleMute() => IsMuted = _player.ToggleMute();

    /// <summary>Moves the volume by <paramref name="delta"/>, kept within 0–100.</summary>
    public void StepVolume(int delta) => Volume = Math.Clamp(Volume + delta, 0, 100);

    [RelayCommand]
    private void ToggleInfoPanel() => IsInfoPanelVisible = !IsInfoPanelVisible;

    [RelayCommand]
    private void ToggleSceneStrip() => IsSceneStripVisible = !IsSceneStripVisible;

    [RelayCommand]
    private void ToggleFullScreen() => IsFullScreen = !IsFullScreen;

    public void ExitFullScreen() => IsFullScreen = false;

    /// <summary>Plays at the rate <paramref name="factor"/> names ("1.5"); one that is not a number changes nothing.</summary>
    [RelayCommand]
    private void SetSpeed(string? factor)
    {
        if (double.TryParse(factor, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) && rate > 0)
            PlaybackRate = rate;
    }

    /// <summary>Reads again the text tracks the player has — they are known only once playback has built them — for the CC menu,
    /// "Off" first and the one shown ticked: once the media is parsed, and again once playback starts.</summary>
    public void RefreshSubtitleTracks()
    {
        SubtitleTracks.Clear();
        foreach (var track in _player.SubtitleTracks(Str.Get("Video.Subtitles.Off"), n => Str.Format("Video.Subtitles.TrackFormat", n)))
            SubtitleTracks.Add(track);
    }

    /// <summary>Shows <paramref name="option"/>'s track, or none for "Off", and ticks it in the list.</summary>
    [RelayCommand]
    private void SetSubtitle(SubtitleTrackOption? option)
    {
        if (option is null) return;
        _player.SelectSubtitle(option.Id);
        for (var i = 0; i < SubtitleTracks.Count; i++)
            if (SubtitleTracks[i].IsShown != (SubtitleTracks[i].Id == option.Id))
                SubtitleTracks[i] = SubtitleTracks[i] with { IsShown = SubtitleTracks[i].Id == option.Id };
    }

    /// <summary>Jump to a scene from the strip. If playback hasn't started, it starts and the seek lands once the first frame is up.</summary>
    [RelayCommand]
    private void SeekToKeyframe(KeyframeViewModel? frame)
    {
        if (frame is null) return;
        _player.PlayFrom((long)frame.Position.TotalMilliseconds);
    }

    // ── Slider / volume / rate two-way plumbing ─────────────────────────────

    partial void OnPositionSecondsChanged(double value)
    {
        MarkCurrentScene();
        if (_syncingPosition) return;
        _player.SeekTo((long)(value * 1000.0), fast: true);
    }

    partial void OnVolumeChanged(int value) => _player.SetVolume(value);

    partial void OnPlaybackRateChanged(double value) => _player.SetRate(value);

    // ── Engine events (raised on libVLC threads → marshal to UI) ────────────

    private void OnTimeChanged(long time) => _ = OnUi(() =>
    {
        _syncingPosition = true;
        PositionSeconds  = time / 1000.0;
        _syncingPosition = false;
        PositionDisplay  = Format(time);
    });

    private void OnLengthChanged(long length) => _ = OnUi(() =>
    {
        DurationSeconds = Math.Max(0, length / 1000.0);
        DurationDisplay = Format(length);
    });

    private void OnPlaying() => _ = OnUi(() =>
    {
        IsPlaying = true;
        HasPlayed = true;
        if (HasSubtitles) RefreshSubtitleTracks();   // playback has built the text tracks the CC menu lists
    });

    private void OnPaused()  => _ = OnUi(() => IsPlaying = false);
    private void OnStopped() => _ = OnUi(() => IsPlaying = false);
    private void OnFailed()  => _ = OnUi(() => Fatal(Str.Get("Video.Error.Playback")));

    private void Fatal(string message)
    {
        if (_disposed) return;
        HasError     = true;
        ErrorMessage = message;
        FatalError?.Invoke(message);
    }

    /// <summary>Lights the scene the playhead is in — the last still taken at or before it, or the first before playback has
    /// reached any — as the playhead moves, whether playback or the scrubber moved it.</summary>
    private void MarkCurrentScene()
    {
        KeyframeViewModel? current = null;
        var at = TimeSpan.FromSeconds(PositionSeconds);
        foreach (var frame in Keyframes)
        {
            if (frame.Position > at) break;
            current = frame;
        }
        current ??= Keyframes.Count > 0 && PositionSeconds <= 0 ? Keyframes[0] : null;
        if (ReferenceEquals(current, CurrentKeyframe)) return;
        if (CurrentKeyframe is not null) CurrentKeyframe.IsCurrent = false;
        if (current is not null) current.IsCurrent = true;
        CurrentKeyframe = current;
    }

    // ── AI: capture the current frame for vision ────────────────────────────

    /// <summary>Decodes the frame at the current playback position and returns it as PNG bytes, at most
    /// <paramref name="widest"/> pixels wide — 1280 for the <c>video_capture_frame</c> tool to look at. Taken on media of its own,
    /// so it never disturbs live playback.</summary>
    public async Task<(byte[] Png, string TimeLabel)?> CaptureCurrentFrameAsync(CancellationToken ct, uint widest = 1280)
    {
        var still = await _player.CaptureAsync(widest, ct).ConfigureAwait(false);
        return still is null ? null : (still.Png, Format((long)still.At.TotalMilliseconds));
    }

    /// <summary>The frame on screen, at the video's own size, opened in the image editor's Cut out — playback paused on it.</summary>
    [RelayCommand]
    [LocalDiskOnly("a frame cut out of the video, kept as a draft for the picture editor")]
    private async Task CutOutFrame()
    {
        if (_shell is null) return;
        _player.Pause();
        var frame = await CaptureCurrentFrameAsync(CancellationToken.None, widest: uint.MaxValue);
        if (frame is not { } captured)
        {
            await OnUi(() => _shell.ShowError(Str.Get("Video.CutOut.Failed")));
            return;
        }
        var path = DraftLocation.NewFile($"{Path.GetFileNameWithoutExtension(_path)} {captured.TimeLabel.Replace(':', '.')}.png");
        await File.WriteAllBytesAsync(path, captured.Png);
        await OnUi(() => _shell.OpenTab("Artist", new Dictionary<string, string> { ["path"] = path, ["tool"] = "select", [DraftFile.PageParameterName] = Path.GetDirectoryName(_path) ?? "" }));
    }

    // ── AI: read the parsed media facts / steer the playhead ────────────────

    /// <summary>A text digest of the open media — container, duration, current position/state, playback speed, and (once parsed) the
    /// codec/resolution/audio/subtitle facts — for the <c>get_media_info</c> tool. Reports what the page already holds and notes
    /// when tracks aren't parsed yet, so it never needs a live decode.</summary>
    public string BuildMediaInfoReport()
    {
        var state = HasError ? "failed to open" : IsPlaying ? "playing" : "paused";
        var sb = new StringBuilder();
        sb.Append("File: ").Append(FileName).Append('\n');
        sb.Append("Container: ").Append(Container).Append('\n');
        sb.Append("Duration: ").Append(DurationDisplay).Append('\n');
        sb.Append("Position: ").Append(PositionDisplay).Append(" (").Append(state).Append(")\n");
        sb.Append("Speed: ").Append(RateLabel).Append('\n');
        sb.Append("Volume: ").Append(IsMuted ? "muted" : $"{Volume}%").Append('\n');

        if (MediaInfo is { } info)
        {
            if (!string.IsNullOrEmpty(info.Summary))
                sb.Append("Summary: ").Append(info.Summary).Append('\n');
            foreach (var section in info.Sections)
            {
                sb.Append('\n').Append(section.ReportHeader).Append(":\n");
                foreach (var row in section.Rows)
                    sb.Append("  ").Append(row.ReportLabel).Append(": ").Append(row.ReportValue).Append('\n');
            }
        }
        else
        {
            sb.Append("Track details aren't parsed yet.\n");
        }

        sb.Append("Subtitles: ").Append(HasSubtitles ? "available" : "none");
        return sb.ToString();
    }

    /// <summary>Move playback to <paramref name="seconds"/> from the start (clamped to the known duration), marshalled to the UI
    /// thread — backs the approval-gated <c>seek</c> tool. A no-op on the engine until a seekable player exists, but always updates
    /// the position state that the timeline slider binds to.</summary>
    public Task SeekToSecondsAsync(double seconds) => OnUi(() =>
        PositionSeconds = DurationSeconds > 0 ? Math.Clamp(seconds, 0, DurationSeconds) : Math.Max(0, seconds));

    // ── IPageViewModel ──────────────────────────────────────────────────────

    public string GetContext()
    {
        var state = HasError ? "failed to open"
                  : IsPlaying ? $"playing at {PositionDisplay}"
                  : $"paused at {PositionDisplay}";
        var facts = MediaInfo?.Summary;
        return string.IsNullOrEmpty(facts)
            ? $"Video \"{FileName}\" is open ({state})."
            : $"Video \"{FileName}\" is open: {facts}. Currently {state}.";
    }

    /// <summary>File-scoped boundary so two video tabs pinned into one conversation don't collapse first-wins in the hub's tool
    /// grouping (AI-readiness aspect 4).</summary>
    public string? GetSecurityContext() => _path;

    /// <summary>The clip this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(_path);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // ── Vision (auto-run) — see, not steer: the current frame as an image ──
        _captureTool ??= new VideoCaptureFrameTool(this),

        // ── Read (auto-run) — the container/codec/track/position facts the model can't otherwise reach ──
        new DelegateClientTool(
            "get_media_info",
            "Return the open video's details — container, duration, current playback position and state, "
          + "playback speed, and (once parsed) codec / resolution / frame rate / audio and subtitle tracks — as text.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => Task.FromResult(ToolResult.Ok("read media info", BuildMediaInfoReport()))),

        // ── Steer (approval) — move the playhead to a timestamp ──
        .. TransportTools(),

        new DelegateClientTool(
            "seek",
            "Move the playback position to a timestamp in the open video, given in seconds from the start.",
            [new ClientToolParameter("seconds", "Target position in seconds from the start of the video.", Type: "number")],
            ToolSafety.RequiresApproval,
            async (args, _) =>
            {
                var raw = ToolArgs.Str(args, "seconds", "time", "position");
                if (raw is null || !double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var secs))
                    return ToolResult.Error("Provide 'seconds' as a number.");
                await SeekToSecondsAsync(secs).ConfigureAwait(true);
                var label = Format((long)(PositionSeconds * 1000)); // where the video now stands, which is its end where more was asked for
                return ToolResult.Ok($"sought to {label}", $"Moved playback to {label}.");
            }),
    ];

    public string? GetAiSystemPromptGuidance() =>
        "A video is open. Call get_media_info for its container / codec / duration and the current playback " +
        "position; call video_capture_frame to see the frame at that position as an image; call seek to move " +
        "the playback position to a timestamp. video_playback plays, pauses and steps; video_set_sound, video_set_speed " +
        "and video_set_subtitles set the sound, the speed and the captions; video_go_to_scene jumps to a scene of the " +
        "strip; video_cut_out_frame cuts the frame at the playhead out into the picture editor.";

    /// <summary>
    /// A reminder of the video for the conversation context panel: its first frame and how long it runs — what the conversation is
    /// about, not the player. The panel's header names the file. A fresh view each time the chip is selected, per the contract; it
    /// binds to the poster the scene strip already made and owns none of it.
    /// </summary>
    public object CreateContextPreview() => new PagePreview<VideoViewModel>(this);

    // ── Helpers ─────────────────────────────────────────────────────────────

    private static string Format(long ms) => DurationFormatter.FormatMediaTime(TimeSpan.FromMilliseconds(Math.Max(0, ms)));

    private Task OnUi(Action action) => _shell?.RunOnUiAsync(action) ?? Run(action);
    private static Task Run(Action a) { a(); return Task.CompletedTask; }

    // ── Disposal ────────────────────────────────────────────────────────────

    /// <summary>Lets the engine go: nothing more is heard from it here, and it tears itself down in order off the UI thread.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _player.TimeChanged   -= OnTimeChanged;
        _player.LengthChanged -= OnLengthChanged;
        _player.Playing       -= OnPlaying;
        _player.Paused        -= OnPaused;
        _player.Stopped       -= OnStopped;
        _player.Failed        -= OnFailed;
        Frames = null;
        _player.Dispose();
    }

    /// <summary>The Save as of a clip made for the user and not saved yet — the tab's draft — or null for a video opened where it lives.</summary>
    public DraftSaving? Draft { get; init; }
}
