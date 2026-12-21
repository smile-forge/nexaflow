using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using Nexaflow.Features.Audio.Models;
using Nexaflow.Features.Audio.Services;
using Nexaflow.Features.Common;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.IO.Common.Sound;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using Nexaflow.Media.Audio;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Features.Audio.ViewModels;

/// <summary>
/// The audio player tab. Stands over the play queue (<see cref="PlayQueue"/>), the track's files (<see cref="TrackFiles"/>) and the
/// playback engine (created lazily — no audio device is touched until the user plays), and turns them into what the page shows:
/// the now-playing header, the spectrum + waveform visual feed, the transport, timed lyrics and the tag editor. A render timer
/// (~30 fps) pulls position + FFT bands while playing. Leaving the tab pauses playback (resumed on return) unless it plays in the
/// background; the engine + timer are torn down when the tab closes.
/// </summary>
public sealed partial class AudioViewModel : ObservableObject, IPageViewModel, IContextPreview, IDisposable, ILoadsWhenUsed, IEditedPage
{
    private const int WaveformBuckets = 800;
    private static readonly TimeSpan RestartThreshold = TimeSpan.FromSeconds(3);

    /// <summary>How far one press of an arrow key moves the playhead.</summary>
    public static readonly TimeSpan SkipStep = TimeSpan.FromSeconds(5);

    /// <summary>How far one press of an arrow key, or one notch of the wheel, moves the volume.</summary>
    public const double VolumeStep = 0.05;

    private readonly PlayQueue _queue;
    private readonly TrackFiles _files;

    /// <summary>The runtime's file system: the tracks and their lyrics are reached through it, and a picture picked for a cover.</summary>
    private readonly IVirtualFileSystem _vfs;
    private readonly IShellServices _shell;
    private readonly AudioConfig _config;
    private readonly IUiTimer _renderTimer;

    private AudioPlaybackEngine? _engine;
    private string? _engineLoadedPath;
    private int _loadToken;
    private bool _disposed;
    private bool _resumeOnActivate;
    private bool _autoPlayPending;

    // Background play: while the tab is hidden with Background play on, the engine keeps running and a
    // transport control is hosted in the shell chrome; _mediatedHandle removes it when we retake the tab.
    private bool _backgrounded;
    private IDisposable? _mediatedHandle;

    private readonly ISoundDevices _speakers;
    private readonly SoundFiles _songs;

    /// <param name="speakers">The speakers the track is played to.</param>
    /// <param name="songs">How a track's file is opened as sound, for playing, its waveform and the clip a model listens to.</param>
    public AudioViewModel(IReadOnlyList<string> paths, int startIndex, IShellServices shell, IVirtualFileSystem vfs,
                          AudioConfig config, ISoundDevices speakers, SoundFiles songs, bool autoPlay = false)
    {
        _shell = shell;
        _speakers = speakers;
        _songs = songs;
        _config = config;
        _vfs = vfs;
        _files = new TrackFiles(vfs);
        _queue = new PlayQueue(paths, startIndex);
        _volume = config.Volume;
        _backgroundPlay = config.BackgroundPlay;
        _autoPlayPending = autoPlay && _queue.Count > 0;

        _renderTimer = shell.CreateUiTimer(TimeSpan.FromMilliseconds(33), OnRenderTick, UiTimerPriority.Render);

        BuildPlaylist();
    }

    public LyricsViewModel Lyrics { get; } = new();

    // ── Playlist (left drawer; only shown when more than one track) ────────────

    public ObservableCollection<PlaylistItemViewModel> Playlist { get; } = [];

    public bool HasPlaylist => _queue.HasMany;

    [ObservableProperty] private bool _isPlaylistOpen;

    /// <summary>Opens/closes the left playlist drawer (animated in the view).</summary>
    [RelayCommand]
    private void TogglePlaylist() => IsPlaylistOpen = !IsPlaylistOpen;

    /// <summary>Jumps to and plays the track at <paramref name="index"/>.</summary>
    public Task PlayAtAsync(int index)
    {
        if (index < 0 || index >= _queue.Count) return Task.CompletedTask;
        return SwitchToAsync(index, keepPlaying: true);
    }

    /// <summary>Plays a playlist row — double-clicked, or Enter on the selected one.</summary>
    [RelayCommand]
    private Task PlayTrack(PlaylistItemViewModel? item) => item is null ? Task.CompletedTask : PlayAtAsync(Playlist.IndexOf(item));

    /// <summary>Reorders the queue (playlist drag), keeping the currently-loaded track current.</summary>
    public void MovePlaylistItem(int from, int to)
    {
        if (!_queue.Move(from, to)) return;
        Playlist.Move(from, to);
        NotifyQueue();
    }

    /// <summary>A playlist row dropped into a gap of the list, counted as the list stood before the move.</summary>
    [RelayCommand]
    private void Reorder(ReorderRequest request)
    {
        if (request.Item is not PlaylistItemViewModel row) return;
        var from = Playlist.IndexOf(row);
        if (from < 0) return;
        MovePlaylistItem(from, request.ToIndex > from ? request.ToIndex - 1 : request.ToIndex);
    }

    private void BuildPlaylist()
    {
        Playlist.Clear();
        foreach (var p in _queue.Tracks) Playlist.Add(new PlaylistItemViewModel(p));
        UpdatePlaylistCurrent();
    }

    private void UpdatePlaylistCurrent()
    {
        for (int i = 0; i < Playlist.Count; i++) Playlist[i].IsCurrent = i == _queue.CurrentIndex;
    }

    // ── Side drawer (Tags / Lyrics) ──────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTagsPanel))]
    [NotifyPropertyChangedFor(nameof(ShowLyricsPanel))]
    [NotifyPropertyChangedFor(nameof(IsTagsButtonActive))]
    [NotifyPropertyChangedFor(nameof(IsLyricsButtonActive))]
    private AudioPanel _activePanel = AudioPanel.Tags;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTagsButtonActive))]
    [NotifyPropertyChangedFor(nameof(IsLyricsButtonActive))]
    private bool _isPanelOpen = true;

    public bool ShowTagsPanel => ActivePanel == AudioPanel.Tags;
    public bool ShowLyricsPanel => ActivePanel == AudioPanel.Lyrics;
    public bool IsTagsButtonActive => IsPanelOpen && ActivePanel == AudioPanel.Tags;
    public bool IsLyricsButtonActive => IsPanelOpen && ActivePanel == AudioPanel.Lyrics;

    /// <summary>
    /// Toggles the side drawer: clicking the active panel's button closes it; clicking the other
    /// button (or any button while closed) opens that panel. Closing/opening animates in the view;
    /// switching between panels while open is instant.
    /// </summary>
    [RelayCommand]
    private void TogglePanel(string panel)
    {
        var requested = string.Equals(panel, "Lyrics", StringComparison.OrdinalIgnoreCase)
            ? AudioPanel.Lyrics : AudioPanel.Tags;

        if (IsPanelOpen && ActivePanel == requested)
            IsPanelOpen = false;
        else
        {
            ActivePanel = requested;
            IsPanelOpen = true;
        }
    }

    // ── Now-playing display ──────────────────────────────────────────────────

    [ObservableProperty][NotifyPropertyChangedFor(nameof(NowPlayingText), nameof(TagTitle))] private string _fileName = string.Empty;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(NowPlayingText), nameof(TagTitle))] private string _title = string.Empty;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(NowPlayingText))] private string _artist = string.Empty;
    [ObservableProperty] private string _album = string.Empty;

    /// <summary>The current track's embedded cover, as the file holds it (null when it has none) — the view decodes it at the size
    /// it shows it.</summary>
    [ObservableProperty] private byte[]? _albumArt;

    [ObservableProperty] private TagEditorViewModel? _tagEditor;

    /// <summary>Artist + title (or filename) for the now-playing line; used as the chrome remote's tooltip and
    /// stays fresh across background auto-advance since it recomputes from <see cref="Title"/>/<see cref="Artist"/>.</summary>
    public string NowPlayingText
    {
        get
        {
            var name = string.IsNullOrWhiteSpace(Title) ? FileName : Title;
            if (string.IsNullOrWhiteSpace(name)) return Str.Get("Audio.NowPlaying.Empty");
            return string.IsNullOrWhiteSpace(Artist) ? name : $"{Artist} — {name}";
        }
    }

    /// <summary>The track's own title from its tags, or empty when it has none — <see cref="Title"/> then falls back
    /// to the file name, which the context panel's header already shows.</summary>
    public string TagTitle => Title == FileName ? string.Empty : Title;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QueueText))]
    [NotifyPropertyChangedFor(nameof(HasQueue))]
    private int _queueCount;

    public string QueueText => _queue.PositionText;
    public bool HasQueue => _queue.HasMany;

    // ── Transport state ──────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PositionText))]
    [NotifyPropertyChangedFor(nameof(ProgressFraction))]
    private TimeSpan _position;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DurationText))]
    [NotifyPropertyChangedFor(nameof(ProgressFraction))]
    private TimeSpan _duration;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PlayPauseGlyph))]
    private bool _isPlaying;

    /// <summary>When on, leaving the tab hands playback to a chrome transport control instead of pausing.
    /// Persisted; has no effect while the page is active (the page owns playback).</summary>
    [ObservableProperty] private bool _backgroundPlay;

    [ObservableProperty] private double _volume;
    [ObservableProperty] private float[]? _spectrumBands;
    [ObservableProperty] private float[]? _waveformPeaks;

    public double ProgressFraction => Duration.TotalSeconds > 0
        ? Math.Clamp(Position.TotalSeconds / Duration.TotalSeconds, 0, 1)
        : 0;

    public string PositionText => FormatTime(Position);
    public string DurationText => FormatTime(Duration);
    public string PlayPauseGlyph => IsPlaying ? "⏸" : "▶";

    public bool HasNext => _queue.HasNext;
    public bool HasPrevious => _queue.HasPrevious;

    private string? CurrentPath => _queue.Current;

    // ── Lifecycle (driven by the view) ───────────────────────────────────────

    /// <summary>The page shown for the first time: reads the track, and starts it playing when the page was opened to play.</summary>
    public async Task LoadAsync()
    {
        var playing = Task.CompletedTask;
        if (_autoPlayPending)
        {
            _autoPlayPending = false;
            playing = StartPlaybackAsync();
        }
        await EnsureLoadedAsync();
        await playing;
    }

    private Task? _firstRead;

    /// <summary>Reads the current track — its tags, picture and lyrics — once, playing nothing: what the assistant needs of a page it
    /// works on without showing it.</summary>
    public Task EnsureLoadedAsync() => _firstRead ??= LoadCurrentAsync();

    /// <inheritdoc/>
    public bool HoldsUnsavedEdits => TagEditor?.IsDirty == true;

    /// <inheritdoc/>
    public async Task<bool> SaveEditsAsync(CancellationToken ct)
    {
        if (TagEditor is { IsDirty: true } tags && tags.SaveCommand.CanExecute(null))
            await _shell.RunOnUiAsync(async () => { await tags.SaveCommand.ExecuteAsync(null); return true; });
        return TagEditor?.IsDirty != true;
    }

    /// <summary>The tab became visible: reclaim playback from the chrome remote (or resume if it was paused by
    /// leaving), and restart the render loop.</summary>
    public void OnActivated()
    {
        // Background play: the engine never stopped while backgrounded, so play/pause state and position carry
        // over untouched — just drop the chrome remote and resume the render loop. Do NOT call Play().
        if (_mediatedHandle is not null)
        {
            _backgrounded = false;
            _mediatedHandle.Dispose();
            _mediatedHandle = null;
            StartRenderTimerIfVisible();
            return;
        }

        if (_resumeOnActivate && _engine is not null)
        {
            _resumeOnActivate = false;
            _engine.Play();
            IsPlaying = true;
        }
        StartRenderTimerIfVisible();
    }

    /// <summary>Window minimized/restored: suspend only the spectrum/waveform repaint — playback
    /// keeps running (minimizing while listening is normal); the render loop resumes with the window.</summary>
    public void SetRenderSuspended(bool suspended)
    {
        if (suspended) _renderTimer.Stop();
        else StartRenderTimerIfVisible();
    }

    /// <summary>The tab was hidden (tab switch). With Background play on and a track loaded, hand the engine to a
    /// transport control in the shell chrome — playback keeps running in whatever play/pause state it's in, so the
    /// remote can pause/resume/skip — instead of pausing. Otherwise pause playback to resume on return.</summary>
    public void OnDeactivated()
    {
        _renderTimer.Stop();

        if (BackgroundPlay && CurrentPath is not null)
        {
            if (_mediatedHandle is not null) return;   // already handed over: one remote per player
            _backgrounded = true;
            _mediatedHandle = _shell.RegisterMediatedTask(
                new MediatedTaskRegistration(NowPlayingText, new AudioRemote(this)));
            return;   // don't pause — the chrome remote drives play/pause/skip; the engine keeps its position
        }

        if (_engine is { IsPlaying: true })
        {
            _engine.Pause();
            IsPlaying = false;
            _resumeOnActivate = true;
        }
    }

    /// <summary>Starts the ~30 fps render loop only when the page is visible and playing — never while
    /// backgrounded (playback continues via the chrome remote, but the spectrum/lyrics repaint would be wasted).</summary>
    private void StartRenderTimerIfVisible()
    {
        if (!_backgrounded && IsPlaying) _renderTimer.Start();
    }

    /// <summary>A re-open with a play queue loads it here, starting on its <c>index</c>.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        var paths = pageParams.GetValueOrDefault("paths")?
            .Split('|', StringSplitOptions.RemoveEmptyEntries)
            .ToList();
        if (paths is not { Count: > 0 }) return;

        int index = 0;
        if (pageParams.GetValueOrDefault("index") is { } raw && int.TryParse(raw, out var i))
            index = i;

        _ = ReinitializeAsync(paths, index);
    }

    /// <summary>Re-points the tab at a new queue/track (shell tab reuse). A no-op if the queue is unchanged,
    /// so re-selecting the tab never interrupts playback.</summary>
    public async Task ReinitializeAsync(IReadOnlyList<string> paths, int startIndex)
    {
        if (!paths.Any(AudioFileTypes.IsAudio)) return;

        // The queue identifies the tab, so an unchanged queue is a no-op — re-selecting the tab re-pushes its
        // ORIGINAL params, and we must never rewind to the start track or interrupt playback. The user may have
        // skipped ahead since (including from the chrome remote while backgrounded), so ignore the frozen
        // startIndex here; a real jump arrives as a different queue. (Tab adoption requires an exact param match,
        // so a same-queue-different-index request never reaches here — it opens a fresh tab instead.)
        if (_queue.Holds(paths)) return;

        _engine?.Release();
        _engineLoadedPath = null;
        _queue.Replace(paths, startIndex);
        IsPlaying = false;
        BuildPlaylist();
        if (!HasPlaylist) IsPlaylistOpen = false;
        await LoadCurrentAsync();
    }

    // ── Loading the current track's metadata / waveform / lyrics ─────────────

    /// <summary>The track whose tags have been read, which is what the assistant is told of it.</summary>
    private string? _tagsReadFor;

    public bool IsContextReady => CurrentPath is null || _tagsReadFor == CurrentPath;

    private async Task LoadCurrentAsync()
    {
        if (CurrentPath is not { } path) return;

        int token = ++_loadToken;
        try
        {
            await ShowTrackAsync(path, token);
        }
        finally
        {
            // A load another has taken over from leaves the answer to that one.
            if (token == _loadToken)
            {
                _tagsReadFor = path;
                OnPropertyChanged(nameof(IsContextReady));
            }
        }
    }

    /// <summary>What <paramref name="path"/> holds put on the page, for as long as <paramref name="token"/> is the newest load.</summary>
    private async Task ShowTrackAsync(string path, int token)
    {
        FileName = _files.DisplayNameOf(path);
        Title = FileName;
        Artist = string.Empty;
        Album = string.Empty;
        AlbumArt = null;
        Position = TimeSpan.Zero;
        SpectrumBands = [];
        WaveformPeaks = [];
        NotifyQueue();

        var local = await _files.LocalCopyOf(path);
        if (token != _loadToken || _disposed) return;

        var tags = await TrackFiles.TagsOfAsync(local);
        if (token != _loadToken || _disposed) return;

        Title = string.IsNullOrWhiteSpace(tags.Title) ? FileName : tags.Title;
        Artist = tags.Artist;
        Album = tags.Album;
        Duration = tags.Duration;
        AlbumArt = tags.AlbumArt is { Length: > 0 } art ? art : null;
        TagEditor = new TagEditorViewModel(tags, _shell, _vfs, SaveTagsAsync, canSave: _files.CanWriteTags(path));

        var lyrics = await _files.LyricsOfAsync(path, tags);
        if (token != _loadToken || _disposed) return;
        Lyrics.Load(lyrics.Lines, lyrics.Synced);

        _ = LoadWaveformAsync(local, token);
    }

    private async Task LoadWaveformAsync(string path, int token)
    {
        var peaks = await Task.Run(() => WaveformAnalyzer.Analyze(_songs, path, WaveformBuckets));
        if (token == _loadToken && !_disposed) WaveformPeaks = peaks;
    }

    // ── Transport commands ───────────────────────────────────────────────────

    [RelayCommand]
    private async Task PlayPause()
    {
        if (CurrentPath is null) return;

        if (_engine is { IsPlaying: true })
        {
            _engine.Pause();
            IsPlaying = false;
            _renderTimer.Stop();
            SpectrumBands = [];
        }
        else
        {
            await StartPlaybackAsync();
        }
    }

    [RelayCommand]
    private void Stop()
    {
        _engine?.Stop();
        IsPlaying = false;
        _renderTimer.Stop();
        Position = TimeSpan.Zero;
        SpectrumBands = [];
        Lyrics.UpdatePosition(TimeSpan.Zero);
    }

    [RelayCommand(CanExecute = nameof(HasNext))]
    private Task Next() => SwitchToAsync(_queue.CurrentIndex + 1, IsPlaying);

    [RelayCommand(CanExecute = nameof(HasPrevious))]
    private Task Previous()
    {
        // Within the first few seconds, "previous" restarts the current track (familiar player behaviour).
        if (_engine is { } e && e.Position > RestartThreshold)
        {
            return SeekToFractionAsync(0);
        }
        return SwitchToAsync(_queue.CurrentIndex - 1, IsPlaying);
    }

    /// <summary>Seeks to a 0..1 position in the current track (a press or a drag on the waveform, a restart).</summary>
    public Task SeekToFractionAsync(double fraction) =>
        SeekToAsync(TimeSpan.FromSeconds(Duration.TotalSeconds * Math.Clamp(fraction, 0, 1)));

    /// <summary>Moves the playhead by <paramref name="by"/> — forward or, negative, back — within the track (the arrow keys).</summary>
    public Task SkipByAsync(TimeSpan by) => SeekToAsync(Position + by);

    /// <summary>Plays from a synced lyric line — clicking a line of a track whose lyrics keep time.</summary>
    [RelayCommand]
    private Task SeekToLine(LyricLineViewModel? line) =>
        line is null || !Lyrics.IsSynced ? Task.CompletedTask : SeekToAsync(line.Time);

    /// <summary>Moves the volume by <paramref name="by"/>, kept within 0..1 (the arrow keys, the wheel over the slider).</summary>
    public void StepVolume(double by) => Volume = Math.Clamp(Math.Round(Volume + by, 2), 0, 1);

    private async Task SeekToAsync(TimeSpan target)
    {
        if (CurrentPath is null || !await EnsureEngineLoadedAsync()) return;
        _engine!.Seek(target);
        Position = _engine.Position;
        Lyrics.UpdatePosition(Position);
    }

    private async Task StartPlaybackAsync()
    {
        if (!await EnsureEngineLoadedAsync()) return;
        _engine!.Play();
        IsPlaying = true;
        StartRenderTimerIfVisible();
    }

    private async Task SwitchToAsync(int newIndex, bool keepPlaying)
    {
        if (newIndex < 0 || newIndex >= _queue.Count) return;

        _engine?.Release();
        _engineLoadedPath = null;
        SpectrumBands = [];
        WaveformPeaks = [];
        Position = TimeSpan.Zero;
        _queue.MoveTo(newIndex);
        NotifyQueue();

        var playing = keepPlaying ? StartPlaybackAsync() : Task.CompletedTask;
        await LoadCurrentAsync();
        await playing;
    }

    private async Task<bool> EnsureEngineLoadedAsync()
    {
        if (CurrentPath is not { } path) return false;
        _engine ??= CreateEngine();

        if (_engineLoadedPath != path)
        {
            var local = await _files.LocalCopyOf(path);
            // The queue may have moved on, the tab closed or another caller loaded it while the track was fetched.
            if (_disposed || CurrentPath != path) return false;
            if (_engineLoadedPath == path) return true;
            try
            {
                _engine.Load(local, _config.SpectrumBarCount);
                _engineLoadedPath = path;
            }
            catch (Exception ex)
            {
                _shell.ShowError(Str.Format("Audio.Error.CantPlayFormat", Path.GetFileName(path), ex.Message));
                return false;
            }
        }
        return true;
    }

    private AudioPlaybackEngine CreateEngine()
    {
        var engine = new AudioPlaybackEngine(_speakers, _songs) { Volume = (float)Volume };
        engine.PlaybackEnded += OnEnginePlaybackEnded;
        engine.PlaybackFailed += OnEnginePlaybackFailed;
        return engine;
    }

    private void OnEnginePlaybackEnded()
    {
        // Fires on the output thread — marshal back before touching observable state.
        _ = _shell.RunOnUiAsync(() =>
        {
            if (_disposed) return;
            if (_config.AutoAdvance && HasNext)
            {
                _ = SwitchToAsync(_queue.CurrentIndex + 1, keepPlaying: true);
            }
            else
            {
                IsPlaying = false;
                _renderTimer.Stop();
                Position = Duration;
                SpectrumBands = [];
            }
        });
    }

    private void OnEnginePlaybackFailed(Exception failure)
    {
        // Fires on the playback thread, as the end does: the track stopped part-way — it could not be decoded further, or the
        // speakers went with no others to play to.
        _ = _shell.RunOnUiAsync(() =>
        {
            if (_disposed) return;
            IsPlaying = false;
            _renderTimer.Stop();
            SpectrumBands = [];
            _shell.ShowError(Str.Format("Audio.Error.PlaybackStopped", FileName, failure.Message));
        });
    }

    // ── Tag save (orchestrates the engine release TagLib needs) ──────────────

    private async Task<bool> SaveTagsAsync(TrackTags tags, byte[]? art, bool replaceArt)
    {
        if (CurrentPath is not { } path) return false;

        bool wasPlaying = IsPlaying;
        var resumeAt = _engine?.Position ?? TimeSpan.Zero;

        // Release the file handle so TagLib can open it for writing.
        _engine?.Release();
        _engineLoadedPath = null;
        IsPlaying = false;
        _renderTimer.Stop();

        bool ok = await Task.Run(() => TagService.Save(path, tags, art, replaceArt));
        if (_disposed) return ok;

        if (ok)
        {
            _shell.ShowNotification(Str.Get("Audio.Status.TagsSaved"));
            await LoadCurrentAsync();
        }
        else
        {
            _shell.ShowError(Str.Get("Audio.Error.SaveTagsFailed"));
        }

        if (wasPlaying && await EnsureEngineLoadedAsync())
        {
            _engine!.Seek(resumeAt);
            _engine.Play();
            IsPlaying = true;
            StartRenderTimerIfVisible();
        }
        return ok;
    }

    // ── Render loop ──────────────────────────────────────────────────────────

    private void OnRenderTick()
    {
        if (_engine is null) return;

        Position = _engine.Position;
        if (_engine.Duration > TimeSpan.Zero && _engine.Duration != Duration)
            Duration = _engine.Duration;
        SpectrumBands = _engine.MeasureBands();
        Lyrics.UpdatePosition(Position);
    }

    /// <summary>Whether the volume was moved in this player, so the settings it went into are saved as it closes.</summary>
    private bool _volumeMoved;

    partial void OnVolumeChanged(double value)
    {
        if (_engine is not null) _engine.Volume = (float)value;

        // Where the next player starts, as soon as it is moved: so a player closing later has no volume of its own to put back over one
        // Options set since.
        _config.Volume = value;
        _volumeMoved   = true;
    }

    partial void OnBackgroundPlayChanged(bool value)
    {
        _config.BackgroundPlay = value;
        try { _shell.SaveFeatureConfig(_config); } catch { /* best-effort persistence */ }
    }

    private void NotifyQueue()
    {
        QueueCount = _queue.Count;
        OnPropertyChanged(nameof(QueueText));
        OnPropertyChanged(nameof(HasQueue));
        OnPropertyChanged(nameof(HasPlaylist));
        OnPropertyChanged(nameof(HasNext));
        OnPropertyChanged(nameof(HasPrevious));
        NextCommand.NotifyCanExecuteChanged();
        PreviousCommand.NotifyCanExecuteChanged();
        UpdatePlaylistCurrent();
    }

    private static string FormatTime(TimeSpan t) => DurationFormatter.FormatMediaTime(t);

    /// <summary>
    /// A reminder of the track for the conversation context panel: its cover, its own title and artist where the
    /// tags give them, then the queue with the current track picked out — what the conversation is about, not the
    /// player. The panel's header names the file. A fresh control each time the chip is selected, per the contract;
    /// it binds to the now-playing state and queue but owns none of it.
    /// </summary>
    public object CreateContextPreview() => new PagePreview<AudioViewModel>(this);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _mediatedHandle?.Dispose();   // remove the chrome remote if the tab is closed while backgrounded
        _mediatedHandle = null;
        _renderTimer.Dispose();
        _engine?.Dispose();
        _engine = null;

        if (_volumeMoved)
            try { _shell.SaveFeatureConfig(_config); } catch { /* best-effort persistence */ }
    }

    /// <summary>The Save as of a recording made for the user and not saved yet — the tab's draft — or null for tracks opened where they live.</summary>
    public DraftSaving? Draft { get; init; }
}
