using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>One picture of a batch: being drawn, arrived as its file, or withheld.</summary>
public sealed partial class Variation : ObservableObject
{
    internal Variation(int number) => Number = number;

    /// <summary>Its place in the strip, from 1.</summary>
    public int Number { get; }

    /// <summary>The file it was saved as; null while it is drawn, or where it was withheld or stopped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArrived), nameof(IsWithheld))]
    private string? _path;

    /// <summary>Still being drawn.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWithheld))]
    private bool _isDrawing = true;

    [ObservableProperty]
    private Bitmap? _thumbnail;

    /// <summary>The one shown where it would go, and that Keep keeps.</summary>
    [ObservableProperty]
    private bool _isSelected;

    public bool HasArrived => Path is not null;

    /// <summary>Drawn but not given: withheld by the picture check, stopped, or failed.</summary>
    public bool IsWithheld => !IsDrawing && Path is null;
}

/// <summary>
/// Where a strip's pictures go: a canvas lays the chosen one as a layer, a picture's page saves it as a file. Each shows the one
/// selected where it would go before it is kept.
/// </summary>
internal interface IVariationsHome
{
    /// <summary>Shows <paramref name="variation"/> where it would go, not yet kept; null shows none.</summary>
    void Preview(VariationStrip strip, Variation? variation);

    /// <summary>Keeps <paramref name="chosen"/>, and lets the rest go: the strip is done.</summary>
    Task KeepAsync(VariationStrip strip, Variation chosen);

    /// <summary>Keeps every picture that arrived, <paramref name="chosen"/> foremost: the strip is done.</summary>
    Task KeepAllAsync(VariationStrip strip, IReadOnlyList<Variation> arrived, Variation chosen);

    /// <summary>Lets the strip go, keeping none of it.</summary>
    void Discard(VariationStrip strip);

    /// <summary>Another batch drawn as the first was, from new seeds; null where it could not be begun.</summary>
    PictureJob? DrawAgain(VariationStrip strip);

    /// <summary>A small picture of the file at <paramref name="path"/>, for the strip; null where it cannot be read.</summary>
    Task<Bitmap?> ThumbnailOfAsync(string path);

    /// <summary>Opens the workspace's generation history, where every picture drawn stays, kept or not.</summary>
    void OpenHistory();
}

/// <summary>
/// The pictures one ask draws, as they arrive: a placeholder for each until it lands, the one selected shown where it would go,
/// and the choice — Keep one, Keep all, Discard, or draw More. A batch of one is kept as soon as it lands.
/// </summary>
public sealed partial class VariationStrip : ObservableObject
{
    private readonly IVariationsHome _home;
    private readonly List<PictureJob> _jobs = [];

    private readonly TaskCompletionSource<bool> _landing = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Completes once what was asked for is in: true where a picture is laid, or a batch has come in to choose from; false
    /// where nothing came of it, or the person discarded it.</summary>
    internal Task<bool> Landing => _landing.Task;

    internal VariationStrip(IVariationsHome home, string name)
    {
        _home = home;
        Name  = name;
    }

    /// <summary>What was asked for, in its first words: the name its layer, or its file, is known by.</summary>
    public string Name { get; }

    /// <summary>Every picture asked for, in the order asked.</summary>
    public ObservableCollection<Variation> Variations { get; } = [];

    /// <summary>The one shown where it would go; null until the first arrives.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(KeepCommand), nameof(KeepAllCommand), nameof(PreviousCommand), nameof(NextCommand))]
    private Variation? _selected;

    /// <summary>What the drawing running now says of itself; null where it says nothing.</summary>
    [ObservableProperty]
    private string? _progress;

    /// <summary>Some of its pictures are still being drawn.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StopCommand), nameof(MoreCommand))]
    private bool _isDrawing;

    /// <summary>Kept, or let go: nothing more is done with it.</summary>
    internal bool IsDone { get; private set; }

    /// <summary>More than one picture, to choose from; one is kept as soon as it lands.</summary>
    public bool IsBatch => Variations.Count > 1;

    /// <summary>A batch with a picture to choose: a choice not made yet.</summary>
    internal bool AwaitsChoice => !IsDone && IsBatch && Selected is not null;

    private IReadOnlyList<Variation> Arrived => [.. Variations.Where(v => v.HasArrived)];

    /// <summary>Follows <paramref name="job"/>: a placeholder for each of its pictures, filled as each lands.</summary>
    internal void Follow(PictureJob job)
    {
        _jobs.Add(job);
        int first = Variations.Count;
        var added = job.Pictures.Select((_, index) => new Variation(first + index + 1)).ToList();
        foreach (var variation in added) Variations.Add(variation);
        OnPropertyChanged(nameof(IsBatch));
        IsDrawing = true;
        Progress  = job.Progress;
        job.PropertyChanged += OnJobChanged;
        for (int index = 0; index < added.Count; index++) _ = LandAsync(added[index], job.Pictures[index]);
        _ = EndAsync(job);
    }

    private void OnJobChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PictureJob.Progress) && sender is PictureJob job) Progress = job.Progress;
    }

    private async Task LandAsync(Variation variation, Task<string?> landing)
    {
        var path = await landing;
        variation.Path      = path;
        variation.IsDrawing = false;
        if (path is null || IsDone) return;
        if (!IsBatch)
        {
            IsDone = true;
            await _home.KeepAsync(this, variation);
            _landing.TrySetResult(true);
            return;
        }
        variation.Thumbnail = await _home.ThumbnailOfAsync(path);
        Selected ??= variation;
        KeepAllCommand.NotifyCanExecuteChanged();
    }

    private async Task EndAsync(PictureJob job)
    {
        await job.Made;
        job.PropertyChanged -= OnJobChanged;
        IsDrawing = _jobs.Any(j => j.IsRunning);
        if (!IsDrawing) Progress = null;
        // Nothing came of it — every picture stopped, withheld or failed — so there is nothing to choose.
        if (!IsDrawing && !IsDone && Arrived.Count == 0 && Variations.All(v => !v.IsDrawing))
        {
            IsDone = true;
            _home.Discard(this);
            _landing.TrySetResult(false);
        }
        // A batch drawn whole waits on the person's choice.
        else if (!IsDrawing && !IsDone && IsBatch && Arrived.Count > 0) _landing.TrySetResult(true);
    }

    partial void OnSelectedChanged(Variation? oldValue, Variation? newValue)
    {
        if (oldValue is not null) oldValue.IsSelected = false;
        if (newValue is not null) newValue.IsSelected = true;
        if (!IsDone) _home.Preview(this, newValue);
    }

    /// <summary>Shows <paramref name="variation"/> where it would go.</summary>
    [RelayCommand]
    private void Choose(Variation? variation)
    {
        if (variation is { HasArrived: true }) Selected = variation;
    }

    [RelayCommand(CanExecute = nameof(CanMove))]
    private void Previous() => Move(-1);

    [RelayCommand(CanExecute = nameof(CanMove))]
    private void Next() => Move(+1);

    private bool CanMove() => Arrived.Count > 1;

    private void Move(int by)
    {
        var arrived = Arrived;
        if (arrived.Count == 0) return;
        int at = Selected is null ? -1 : IndexOf(arrived, Selected);
        Selected = arrived[((at + by) % arrived.Count + arrived.Count) % arrived.Count];
    }

    private static int IndexOf(IReadOnlyList<Variation> arrived, Variation variation)
    {
        for (int index = 0; index < arrived.Count; index++) if (ReferenceEquals(arrived[index], variation)) return index;
        return -1;
    }

    /// <summary>Keeps the one selected; the rest go.</summary>
    [RelayCommand(CanExecute = nameof(CanKeep))]
    private Task Keep() => KeepChosenAsync();

    private bool CanKeep() => !IsDone && Selected is not null;

    /// <summary>Keeps the one selected, where a choice waits: what a page's save, or its closing, does with a batch.</summary>
    internal async Task KeepChosenAsync()
    {
        if (IsDone || Selected is not { } chosen) return;
        IsDone = true;
        StopDrawing();
    await _home.KeepAsync(this, chosen);
        _landing.TrySetResult(true);
    }

    /// <summary>Keeps every picture that arrived, the one selected foremost.</summary>
    [RelayCommand(CanExecute = nameof(CanKeepAll))]
    private async Task KeepAll()
    {
        if (IsDone || Selected is not { } chosen) return;
        IsDone = true;
        StopDrawing();
    await _home.KeepAllAsync(this, Arrived, chosen);
        _landing.TrySetResult(true);
    }

    private bool CanKeepAll() => !IsDone && Selected is not null && Arrived.Count > 1;

    /// <summary>Lets the batch go, keeping none of it.</summary>
    [RelayCommand]
    private void Discard()
    {
        if (IsDone) return;
        IsDone = true;
        StopDrawing();
    _home.Discard(this);
        _landing.TrySetResult(false);
    }

    /// <summary>Draws another batch as this one was, from new seeds, added to the strip.</summary>
    [RelayCommand(CanExecute = nameof(CanDrawMore))]
    private void More()
    {
        if (_home.DrawAgain(this) is { } job) Follow(job);
    }

    /// <summary>Opens the workspace's generation history, where every picture drawn stays, kept or not.</summary>
    [RelayCommand]
    private void OpenHistory() => _home.OpenHistory();

    private bool CanDrawMore() => !IsDone && IsBatch && !IsDrawing;

    /// <summary>Stops what is still being drawn; what arrived stays to choose from.</summary>
    [RelayCommand(CanExecute = nameof(IsDrawing))]
    private void Stop() => StopDrawing();

    private void StopDrawing()
    {
        foreach (var job in _jobs.Where(j => j.IsRunning)) job.Stop();
    }
}
