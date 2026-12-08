using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Model;
using Nexaflow.Localization;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>A day of the timeline: the date it heads with, how many pictures it holds, and those pictures in the order they were taken.</summary>
public sealed class TimelineDay(DateOnly? day, IReadOnlyList<ImageThumbItem> items)
{
    /// <summary>The day; null for the pictures nothing dates.</summary>
    public DateOnly? Day { get; } = day;

    public IReadOnlyList<ImageThumbItem> Items { get; } = items;

    public string Title { get; } = day is { } d ? d.ToDateTime(TimeOnly.MinValue).ToString("D", CultureInfo.CurrentCulture) : Str.Get("Images.Timeline.Undated");

    public string Count { get; } = PictureTimeline.Counted(items.Count);
}

/// <summary>A month on the timeline's rail: its name, how many pictures it holds, and its first day — where a press on it jumps to.</summary>
public sealed class TimelineMonth(int year, int month, int pictures, TimelineDay first)
{
    public string Title { get; } = new DateTime(year, month, 1).ToString("Y", CultureInfo.CurrentCulture);

    public string Count { get; } = PictureTimeline.Counted(pictures);

    public TimelineDay First { get; } = first;
}

/// <summary>
/// The set by when each picture was taken: a day at a time, the newest first, each day's pictures in the order they were taken, and
/// a rail of months to jump by. A picture whose camera wrote no time goes by its file's date; one with neither is undated, at the end.
/// The times are read off the UI thread, a few kilobytes of each file, and kept, so the timeline built again — the set filtered, a
/// picture deleted — is at once.
/// </summary>
public sealed partial class PictureTimeline(ShotFactsCache facts, IShellServices? shell, CancellationToken lifetime) : ObservableObject
{
    private CancellationTokenSource? _reading;

    public ObservableCollection<TimelineDay> Days { get; } = [];

    public ObservableCollection<TimelineMonth> Months { get; } = [];

    /// <summary>The pictures' times are still being read: a note says so over the timeline.</summary>
    [ObservableProperty] private bool _isReading;

    /// <summary>The timeline of <paramref name="items"/>, built once each one's time is read.</summary>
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
            var days = Group(shown, found);
            await shell.RunOnUiAsync(() =>
            {
                if (token.IsCancellationRequested) return;
                Fill(days);
                IsReading = false;
            }).ConfigureAwait(false);
        }, token);
    }

    /// <summary>
    /// <paramref name="items"/> by the day <paramref name="facts"/> date each to: the newest day first, each day's pictures in the
    /// order they were taken, those nothing dates last.
    /// </summary>
    internal static IReadOnlyList<(DateOnly? Day, IReadOnlyList<ImageThumbItem> Items)> Group(IReadOnlyList<ImageThumbItem> items, IReadOnlyList<ShotFacts> facts)
    {
        var dated = items.Select((item, i) => (Item: item, When: facts[i].When)).ToList();
        var days = dated.Where(d => d.When is not null)
                        .GroupBy(d => DateOnly.FromDateTime(d.When!.Value))
                        .OrderByDescending(g => g.Key)
                        .Select(g => ((DateOnly?)g.Key, (IReadOnlyList<ImageThumbItem>)[.. g.OrderBy(d => d.When).Select(d => d.Item)]))
                        .ToList();
        var undated = dated.Where(d => d.When is null).Select(d => d.Item).ToList();
        if (undated.Count > 0) days.Add((null, undated));
        return days;
    }

    /// <summary>"1 picture" or "N pictures".</summary>
    internal static string Counted(int pictures) => pictures == 1 ? Str.Get("Images.Timeline.One") : Str.Format("Images.Timeline.ManyFormat", pictures);

    private void Fill(IReadOnlyList<(DateOnly? Day, IReadOnlyList<ImageThumbItem> Items)> days)
    {
        Days.Clear();
        Months.Clear();
        foreach (var (day, items) in days) Days.Add(new TimelineDay(day, items));
        foreach (var month in Days.Where(d => d.Day is not null).GroupBy(d => (d.Day!.Value.Year, d.Day.Value.Month)))
            Months.Add(new TimelineMonth(month.Key.Year, month.Key.Month, month.Sum(d => d.Items.Count), month.First()));
    }
}
