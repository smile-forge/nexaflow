using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Model;
using Nexaflow.Features.Images.Services;
using Nexaflow.Media.Audio;
using Nexaflow.Localization;
using SkiaSharp;
using Nexaflow.Features.Images.Editing.Kept;
using Nexaflow.IO.Common.Locations;
using Nexaflow.Features.Common.FileSystems;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>The move the featured picture makes while a film plays: which picture, which of the Ken Burns moves, and over how long.</summary>
public sealed record KenBurnsShot(int Index, int Seed, TimeSpan Length);

/// <summary>
/// The set as a film: by the date each picture was taken — the rejected and all but the sharpest of each burst left out — each
/// moving slowly across the screen (<see cref="KenBurns"/>) and dissolving into the next, to a song where one is chosen. Played in
/// the viewer, or saved as a 1080p MP4 with its song (<see cref="SlideshowVideo"/>), the pictures as edited.
/// </summary>
public sealed partial class PictureSlideshow : ObservableObject, IDisposable
{
    /// <summary>How long each picture shows while the film plays in the viewer, as in the saved film.</summary>
    public static readonly TimeSpan Each = TimeSpan.FromSeconds(SlideshowFilm.FullHd.SecondsEach);

    /// <summary>The longest edge a picture is made at for the film: room for the closer framing at 1080p.</summary>
    private const int FilmEdge = 2560;

    private static readonly string[] SongTypes = [".mp3", ".m4a", ".aac", ".wav", ".wma", ".flac", ".ogg", ".opus"];

    private readonly Func<IReadOnlyList<ImageThumbItem>> _set;
    private readonly Action<int> _show;
    private readonly ShotFactsCache _facts;
    private readonly Func<ShotLooks> _looks;
    private readonly ImageEditingServices _editing;
    private readonly Func<string, ImageRecipe, MadeByTools> _kept;
    /// <summary>What music is played and a film made through; none where the system offers no media stack, and then neither is offered.</summary>
    private readonly SlideshowMedia? _media;

    private readonly IShellServices? _shell;
    private readonly CancellationToken _lifetime;
    private IUiTimer? _timer;
    private IReadOnlyList<ImageThumbItem> _order = [];
    private int _shown;
    private SoundPlayback? _playing;
    private CancellationTokenSource? _preparing, _exporting;

    /// <param name="set">The pictures the viewer shows now.</param>
    /// <param name="show">Puts the viewer on the picture at an index of that set.</param>
    /// <param name="kept">What the picture tools made and kept for a photo's recipe, so a film shows its edits whole.</param>
    public PictureSlideshow(Func<IReadOnlyList<ImageThumbItem>> set, Action<int> show, ShotFactsCache facts, Func<ShotLooks> looks,
                            ImageEditingServices editing, Func<string, ImageRecipe, MadeByTools> kept, SlideshowMedia? media, IShellServices? shell,
                            CancellationToken lifetime)
    {
    _media = media;
        _set = set;
        _show = show;
        _facts = facts;
        _looks = looks;
        _editing = editing;
        _kept = kept;
        _shell = shell;
        _lifetime = lifetime;
    }

    /// <summary>The film plays in the viewer: its toggle.</summary>
    [ObservableProperty] private bool _isPlaying;

    /// <summary>The film's order is being worked out: when each picture was taken, and which are bursts.</summary>
    [ObservableProperty] private bool _isPreparing;

    /// <summary>The move the picture on show makes; none while the film is not playing.</summary>
    [ObservableProperty] private KenBurnsShot? _moving;

    /// <summary>The song the film plays to; none where null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(MusicName), nameof(HasMusic))]
    private string? _music;

    /// <summary>The film is being saved as an MP4.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand))]
    private bool _isExporting;

    /// <summary>How far the film being saved has got, out of a hundred.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ExportNote))]
    private int _exportPercent;

    public string MusicName => Music is null ? Str.Get("Images.Slideshow.NoMusic") : Path.GetFileNameWithoutExtension(Music);

    public bool HasMusic => Music is not null;

    public string ExportNote => Str.Format("Images.Slideshow.ExportingFormat", ExportPercent);

    partial void OnIsPlayingChanged(bool value)
    {
        if (value) _ = StartAsync();
        else Stop();
    }

    /// <summary>Whether the system plays music and makes films here.</summary>
    private bool HasMediaStack() => _media is not null;

    /// <summary>A song chosen for the film; playing, it plays from now.</summary>
    [RelayCommand(CanExecute = nameof(HasMediaStack))]
    private async Task ChooseMusicAsync()
    {
        if (_shell is null || await _shell.PickOpenFileAsync(SongTypes, Music is null ? null : Path.GetDirectoryName(Music), reach: FileReach.ThisComputer) is not { } song) return;
        Music = song;
        if (IsPlaying) Play();
    }

    [RelayCommand]
    private void ClearMusic()
    {
        Music = null;
        StopMusic();
    }

    /// <summary>The film saved as a 1080p MP4 where the reader chooses, its progress said over the picture; it can be called off.</summary>
    [RelayCommand(CanExecute = nameof(CanExport))]
    private async Task ExportAsync()
    {
        var set = _set();
        if (_shell is not { } shell || set.Count == 0) return;
        if (await shell.PickSaveFileAsync(SuggestedName(), [".mp4"], Path.GetDirectoryName(set[0].FilePath)) is not { } target) return;
        await ExportToAsync(target);
    }

    /// <summary>The name the slideshow's video is offered under: the set's folder's.</summary>
    internal string SuggestedName()
    {
        var set = _set();
        var folder = set.Count == 0 ? null : Path.GetDirectoryName(set[0].FilePath);
        return Str.Format("Images.Slideshow.FileFormat", Path.GetFileName(folder) is { Length: > 0 } f ? f : Str.Get("Images.Slideshow.Label"));
    }

    /// <summary>
    /// The set made a video at <paramref name="target"/>, as the slideshow shows it — each picture in turn with its pans, and the music
    /// chosen — written beside it and made the file only once whole. Answers why it could not be, the person told too; null once it is.
    /// </summary>
    internal async Task<string?> ExportToAsync(string target, CancellationToken stop = default)
    {
        if (_shell is not { } shell || _media is not { } media) return Str.Get("Images.Slideshow.Nothing");
        var exporting = _exporting = CancellationTokenSource.CreateLinkedTokenSource(_lifetime, stop);
        var token = exporting.Token;
        IsExporting = true;
        ExportPercent = 0;
        try
        {
            var order = await OrderAsync(token);
            if (order.Count == 0)
            {
                var nothing = Str.Get("Images.Slideshow.Nothing");
                shell.ShowNotification(nothing);
                return nothing;
            }
            var pictures = order.Select(item => (Func<CancellationToken, Task<SKImage>>)(ct => MakeAsync(item.FilePath, ct))).ToList();
            var progress = new Reported(percent => _ = shell.RunOnUiAsync(() => { if (!token.IsCancellationRequested) ExportPercent = percent; }));
            var music = Music;
            await Task.Run(async () =>
            {
                // Written beside the target and made it only once whole: a film called off, or one that fails, leaves nothing behind.
                await using var write = await _editing.FileSystem.BeginWriteAsync(target, WriteMode.Replace, ct: token);
                await SlideshowVideo.WriteAsync(media, pictures, SlideshowFilm.FullHd, music, write.Content, progress, token);
                await write.CommitAsync(token);
            }, token);
            shell.ShowNotification(Str.Format("Images.Slideshow.SavedFormat", Path.GetFileName(target)));
            return null;
        }
        catch (OperationCanceledException)
        {
            return Str.Get("Images.Slideshow.Stopped");
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            var why = Str.Format("Images.Slideshow.FailedFormat", failure.Message);
            shell.ShowError(why);
            return why;
        }
        finally
        {
            IsExporting = false;
            if (ReferenceEquals(_exporting, exporting)) _exporting = null;
            exporting.Dispose();
        }
    }

    private bool CanExport() => _media is not null && !IsExporting;

    [RelayCommand]
    private void CancelExport() => _exporting?.Cancel();

    public void Dispose()
    {
        Stop();
        _exporting?.Cancel();
    }

    private async Task StartAsync()
    {
        _preparing?.Cancel();
        var preparing = _preparing = CancellationTokenSource.CreateLinkedTokenSource(_lifetime);
        IsPreparing = true;
        IReadOnlyList<ImageThumbItem> order;
        try { order = await OrderAsync(preparing.Token); }
        catch (OperationCanceledException) { return; }
        finally { if (ReferenceEquals(_preparing, preparing)) IsPreparing = false; }
        if (!IsPlaying || preparing.IsCancellationRequested) return;
        if (order.Count == 0)
        {
            _shell?.ShowNotification(Str.Get("Images.Slideshow.Nothing"));
            IsPlaying = false;
            return;
        }

        _order = order;
        _shown = 0;
        Play();
        _timer ??= _shell?.CreateUiTimer(Each, Step);
        Step();
        _timer?.Start();
    }

    /// <summary>The next picture of the film on show, and the move it makes; from the first again after the last.</summary>
    private void Step()
    {
        if (!IsPlaying || _order.Count == 0) return;
        var item = _order[_shown % _order.Count];
        int seed = _shown++;
        _show(item.Index);
        Moving = new KenBurnsShot(item.Index, seed, Each);
    }

    private void Stop()
    {
        _preparing?.Cancel();
        _timer?.Stop();
        StopMusic();
        Moving = null;
        IsPreparing = false;
    }

    private void Play()
    {
        StopMusic();
        if (Music is not { } song || _media is not { } media) return;
        try
        {
            var playing = new SoundPlayback(media.Speakers, media.Songs.Open(song), loop: true);
            if (_shell is { } shell)
                playing.Failed += _ => shell.RunOnUiAsync(() => shell.ShowError(Str.Format("Images.Slideshow.MusicFailedFormat", Path.GetFileName(song))));
            playing.Play();
            _playing = playing;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _shell?.ShowError(Str.Format("Images.Slideshow.MusicFailedFormat", Path.GetFileName(song)));
        }
    }

    private void StopMusic()
    {
        _playing?.Dispose();
        _playing = null;
    }

    /// <summary>The set in the film's order, read off the UI thread: when each was taken, and which are bursts.</summary>
    private async Task<IReadOnlyList<ImageThumbItem>> OrderAsync(CancellationToken ct)
    {
        var items = _set().ToList();
        var paths = items.Select(i => i.FilePath).ToList();
        var ratings = items.Select(i => i.Rating).ToList();
        var looks = _looks();
        var order = await Task.Run(async () =>
        {
            var facts = await _facts.ReadAllAsync(paths, ct);
            var bursts = await looks.FindBurstsAsync(paths, ct);
            return SlideshowOrder.Of(facts, ratings, bursts);
        }, ct);
        return [.. order.Select(i => items[i])];
    }

    /// <summary>A photo as edited, brought within <see cref="FilmEdge"/> for the film.</summary>
    private async Task<SKImage> MakeAsync(string path, CancellationToken ct)
    {
        var loaded = _editing.Recipes.Load(path);
        var recipe = loaded.Status == RecipeLoadStatus.Loaded && loaded.Recipe is { } edits ? edits : ImageRecipe.Identity;
        var full = await _editing.Exporter.RenderAsync(path, recipe, _kept(path, recipe), ct);
        double scale = Math.Min(1, (double)FilmEdge / Math.Max(full.Width, full.Height));
        if (scale >= 1) return full;
        using (full)
        {
            var info = new SKImageInfo(Math.Max(1, (int)(full.Width * scale)), Math.Max(1, (int)(full.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            surface.Canvas.DrawImage(full, SKRect.Create(info.Width, info.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return surface.Snapshot();
        }
    }

    /// <summary>Progress said only as it moves on a whole percent, so the UI is not asked a thousand times a film.</summary>
    private sealed class Reported(Action<int> report) : IProgress<double>
    {
        private int _last = -1;

        public void Report(double value)
        {
            int percent = (int)(value * 100);
            if (Interlocked.Exchange(ref _last, percent) != percent) report(percent);
        }
    }
}
