using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Map;
using Nexaflow.Features.Images.Model;
using Nexaflow.Localization;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>A picture where it was taken: its card, and where it lies on the map, each way from 0 to 1 (<see cref="Mercator"/>).</summary>
public sealed record MapPlace(ImageThumbItem Item, double X, double Y);

/// <summary>
/// Where the set's pictures were taken, on an offline map of the world's land and borders: a pin for each picture whose camera wrote
/// its position, gathered as the map is zoomed out; a pin pressed lists its pictures beside the map. The positions are read off the
/// UI thread with the times the timeline reads, and kept.
/// </summary>
public sealed partial class PictureMap(ShotFactsCache facts, IShellServices? shell, CancellationToken lifetime) : ObservableObject
{
    private CancellationTokenSource? _reading;

    /// <summary>Each picture that says where it was taken.</summary>
    [ObservableProperty] private IReadOnlyList<MapPlace> _places = [];

    /// <summary>The pictures still being read for where they were taken: a note says so over the map.</summary>
    [ObservableProperty] private bool _isReading;

    /// <summary>How many of the pictures are on the map: all, some or none of them.</summary>
    [ObservableProperty] private string _note = string.Empty;

    /// <summary>The pictures of the pin pressed, listed beside the map.</summary>
    public ObservableCollection<ImageThumbItem> Chosen { get; } = [];

    public bool HasChosen => Chosen.Count > 0;

    /// <summary>"1 picture here" or "N pictures here", over the pictures of the pin pressed.</summary>
    public string ChosenTitle => Chosen.Count == 1 ? Str.Get("Images.Map.ChosenOne") : Str.Format("Images.Map.ChosenManyFormat", Chosen.Count);

    /// <summary>The map of <paramref name="items"/>, its pins put down once each one's position is read.</summary>
    public void Show(IReadOnlyList<ImageThumbItem> items)
    {
        _reading?.Cancel();
        if (shell is null) return;
        var read = _reading = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        var token = read.Token;
        var shown = items.ToList();
        IsReading = true;

        _ = Task.Run(async () =>
        {
            IReadOnlyList<ShotFacts> found;
            try { found = await facts.ReadAllAsync([.. shown.Select(i => i.FilePath)], token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            var places = Placed(shown, found);
            await shell.RunOnUiAsync(() =>
            {
                if (token.IsCancellationRequested) return;
                Places = places;
                Note = Noted(places.Count, shown.Count);
                Choose([]);
                IsReading = false;
            }).ConfigureAwait(false);
        }, token);
    }

    /// <summary>The pictures of the pin pressed, listed beside the map.</summary>
    public void Choose(IEnumerable<ImageThumbItem> items)
    {
        Chosen.Clear();
        foreach (var item in items) Chosen.Add(item);
        OnPropertyChanged(nameof(HasChosen));
        OnPropertyChanged(nameof(ChosenTitle));
    }

    /// <summary>The list beside the map put away.</summary>
    [RelayCommand]
    private void CloseChosen() => Choose([]);

    /// <summary>Each of <paramref name="items"/> whose camera wrote where it was taken, placed on the map.</summary>
    internal static IReadOnlyList<MapPlace> Placed(IReadOnlyList<ImageThumbItem> items, IReadOnlyList<ShotFacts> facts)
        => [.. items.Select((item, i) => (item, where: facts[i].Where))
                    .Where(x => x.where is not null)
                    .Select(x =>
                    {
                        var (px, py) = Mercator.Project(x.where!.Longitude, x.where.Latitude);
                        return new MapPlace(x.item, px, py);
                    })];

    private static string Noted(int placed, int pictures) =>
        placed == 0 ? Str.Get("Images.Map.NoneSay")
        : placed == pictures ? Str.Get("Images.Map.AllSay")
        : Str.Format("Images.Map.SomeSayFormat", placed, pictures);
}
