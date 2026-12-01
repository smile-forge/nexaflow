using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Common;

namespace Nexaflow.Session.Services;

/// <summary>
/// The models some work runs on, offered as one (<see cref="IModelsOffer"/>): fetched together, and what they cost, how far they
/// have come and why they stopped told of them all. What each set says is heard on the UI thread, and once every one is here the
/// offer says so, once.
/// </summary>
internal sealed class ModelsOffer : ObservableObject, IModelsOffer
{
    private readonly IToolModels[] _sets;
    private readonly IUiThread _ui;
    private bool _wasReady;

    /// <param name="sets">The models the work runs on.</param>
    /// <param name="ui">The thread the offer tells of itself on.</param>
    public ModelsOffer(IReadOnlyList<IToolModels> sets, IUiThread ui)
    {
        _sets = [.. sets];
        _ui = ui;
        _wasReady = IsReady;
        foreach (var set in _sets) set.Changed += OnSetChanged;
    }

    public event EventHandler? Ready;

    public bool CanRun => _sets.All(set => set.State != ToolModelsState.Unavailable);

    public bool IsReady => _sets.All(set => set.State == ToolModelsState.Ready);

    public bool CanDownload => CanRun && _sets.Any(set => set.State == ToolModelsState.NotDownloaded);

    public bool IsDownloading => _sets.Any(set => set.State == ToolModelsState.Downloading);

    private IEnumerable<IToolModels> Missing => _sets.Where(set => set.State != ToolModelsState.Ready);

    public long MissingBytes => Missing.Sum(set => set.DownloadBytes);

    /// <summary>How far the rest has come: each set by its share of what was left to fetch.</summary>
    public int DownloadPercent
    {
        get
        {
            var left = Missing.ToList();
            long bytes = left.Sum(set => set.DownloadBytes);
            if (bytes <= 0) return left.Count == 0 ? 100 : (int)left.Average(set => set.State == ToolModelsState.Downloading ? set.DownloadPercent : 0);
            return (int)Math.Round(left.Sum(set => (double)set.DownloadBytes * (set.State == ToolModelsState.Downloading ? set.DownloadPercent : 0)) / bytes);
        }
    }

    public string? DownloadFailure =>
        _sets.Where(set => set.State == ToolModelsState.NotDownloaded).Select(set => set.DownloadFailure).FirstOrDefault(failure => !string.IsNullOrEmpty(failure));

    /// <summary>Fetches every set not here yet, each shown with the app's other work in the background.</summary>
    public void Download()
    {
        foreach (var set in _sets.Where(set => set.State == ToolModelsState.NotDownloaded).ToList()) set.Download();
    }

    public void Dispose()
    {
        foreach (var set in _sets) set.Changed -= OnSetChanged;
    }

    private void OnSetChanged(object? sender, EventArgs e) => _ui.Post(Refresh);

    private void Refresh()
    {
        OnPropertyChanged(string.Empty);
        bool ready = IsReady;
        if (ready && !_wasReady) Ready?.Invoke(this, EventArgs.Empty);
        _wasReady = ready;
    }
}
