using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing.Made;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Images.ViewModels;

/// <summary>A model to narrow the history to; <see cref="Model"/> null for every model.</summary>
public sealed record HistoryModelChoice(string Label, string? Model)
{
    public override string ToString() => Label;
}

/// <summary>A kind of making to narrow the history to; <see cref="Kind"/> null for every kind.</summary>
public sealed record HistoryKindChoice(string Label, MakingKind? Kind)
{
    public override string ToString() => Label;
}

/// <summary>How far back to narrow the history to; <see cref="Back"/> null for any time.</summary>
public sealed record HistoryPeriodChoice(string Label, TimeSpan? Back)
{
    public override string ToString() => Label;
}

/// <summary>
/// The Images page over the workspace's generation history: the entries it shows — narrowed by words of their prompts, the
/// model, the kind of making and how long ago — each shown by its picture, or by its thumbnail where the picture is not saved
/// or has moved or gone; and what can be done with the one shown: Recall and More like this, Open, Show in folder, Pin and
/// Forget — Recall needing the picture itself where it was an edit, since an edit is recalled onto it. It follows the history as
/// pictures are made and entries change.
/// </summary>
public sealed partial class GenerationHistoryBrowser : ObservableObject, IDisposable
{
    private readonly IGenerationHistory _history;
    private readonly ImageViewModel _viewer;
    private readonly IShellServices _shell;
    private readonly CancellationTokenSource _cts = new();

    /// <summary>Each picture shown, by the file it is shown from: its own, or its thumbnail.</summary>
    private Dictionary<string, (GenerationEntry Entry, bool Saved)> _shown = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Each refresh asked for, so one overtaken by a later one is not shown.</summary>
    private int _refreshes;

    /// <summary>The page has been put in its album, which it opens in once it has several pictures to show — as a page opened
    /// on several does; after that the view is the person's.</summary>
    private bool _albumShown;

    internal GenerationHistoryBrowser(IGenerationHistory history, ImageViewModel viewer, IShellServices shell)
    {
        _history = history;
        _viewer  = viewer;
        _shell   = shell;
        Models   = [new HistoryModelChoice(Str.Get("Images.History.AnyModel"), null)];
        Kinds    = [new HistoryKindChoice(Str.Get("Images.History.AnyKind"), null),
                    .. Enum.GetValues<MakingKind>().Select(kind => new HistoryKindChoice(Str.Get($"Images.History.Kind.{kind}"), kind))];
        Periods  =
        [
            new HistoryPeriodChoice(Str.Get("Images.History.AnyTime"), null),
            new HistoryPeriodChoice(Str.Get("Images.History.PastDay"), TimeSpan.FromDays(1)),
            new HistoryPeriodChoice(Str.Get("Images.History.PastWeek"), TimeSpan.FromDays(7)),
            new HistoryPeriodChoice(Str.Get("Images.History.PastMonth"), TimeSpan.FromDays(30)),
            new HistoryPeriodChoice(Str.Get("Images.History.PastYear"), TimeSpan.FromDays(365)),
        ];
        _model  = Models[0];
        _kind   = Kinds[0];
        _period = Periods[0];
        _history.Changed += OnHistoryChanged;
        _viewer.PropertyChanged += OnViewerChanged;
    }

    /// <summary>Words the prompts shown hold.</summary>
    [ObservableProperty] private string _text = string.Empty;

    public ObservableCollection<HistoryModelChoice> Models { get; }

    [ObservableProperty] private HistoryModelChoice _model;

    public IReadOnlyList<HistoryKindChoice> Kinds { get; }

    [ObservableProperty] private HistoryKindChoice _kind;

    public IReadOnlyList<HistoryPeriodChoice> Periods { get; }

    [ObservableProperty] private HistoryPeriodChoice _period;

    /// <summary>The entry of the picture shown; null where none is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent), nameof(IsPinned), nameof(CurrentNote), nameof(ShowsNote))]
    [NotifyCanExecuteChangedFor(nameof(RecallCommand), nameof(MoreLikeThisCommand), nameof(OpenCommand), nameof(ShowInFolderCommand),
                                nameof(PinCommand), nameof(ForgetCommand))]
    private GenerationEntry? _current;

    /// <summary>The picture shown is saved where its entry says.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CurrentNote), nameof(ShowsNote))]
    [NotifyCanExecuteChangedFor(nameof(RecallCommand), nameof(MoreLikeThisCommand), nameof(OpenCommand), nameof(ShowInFolderCommand))]
    private bool _currentSaved;

    public bool HasCurrent => Current is not null;

    public bool IsPinned => Current?.Pinned == true;

    /// <summary>Why the picture shown is its thumbnail: never saved, or saved and since moved or deleted.</summary>
    public string CurrentNote => Current is not { } entry || CurrentSaved ? string.Empty
        : Str.Get(entry.Kept ? "Images.History.Gone" : "Images.History.NotSaved");

    public bool ShowsNote => CurrentNote.Length > 0;

    partial void OnTextChanged(string value) => Refresh();
    partial void OnModelChanged(HistoryModelChoice value) => Refresh();
    partial void OnKindChanged(HistoryKindChoice value) => Refresh();
    partial void OnPeriodChanged(HistoryPeriodChoice value) => Refresh();

    private void OnHistoryChanged() => _ = _shell.RunOnUiAsync(Refresh);

    private void OnViewerChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ImageViewModel.CurrentIndex) or nameof(ImageViewModel.CurrentFileName)) FollowShown();
    }

    /// <summary>
    /// Shows the entries the filters admit, newest first, each by its picture where it is still saved, else by its thumbnail.
    /// Which files are there is read off the UI thread; the page changes on it.
    /// </summary>
    internal void Refresh()
    {
        var query = new GenerationQuery(Text, Model.Model, Kind.Kind, Period.Back is { } back ? DateTimeOffset.Now - back : null);
        var token = _cts.Token;
        int asked = ++_refreshes;
        _ = Task.Run(() =>
        {
            var entries = _history.Query(query);
            var models  = _history.Query(new GenerationQuery()).Select(e => e.Made.Model.Name).Where(n => n.Length > 0)
                                  .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
            var shown = Shown(entries);
            if (!token.IsCancellationRequested) _ = _shell.RunOnUiAsync(() => Show(asked, shown, models));
        }, token);
    }

    /// <summary>Each entry by the file it is shown from: its picture where that is there, else its thumbnail; one with neither is left out.</summary>
    [LocalDiskOnly("a history's pictures are saved, and its thumbnails kept, on this disk")]
    private static List<(string Path, GenerationEntry Entry, bool Saved)> Shown(IReadOnlyList<GenerationEntry> entries)
    {
        var shown = new List<(string, GenerationEntry, bool)>(entries.Count);
        foreach (var entry in entries)
        {
            if (File.Exists(entry.Path)) shown.Add((entry.Path, entry, true));
            else if (entry.Thumbnail is { } thumbnail && File.Exists(thumbnail)) shown.Add((thumbnail, entry, false));
        }
        return shown;
    }

    private void Show(int asked, List<(string Path, GenerationEntry Entry, bool Saved)> shown, List<string> models)
    {
        if (_cts.IsCancellationRequested || asked != _refreshes) return;
        _shown = shown.GroupBy(s => s.Path, StringComparer.OrdinalIgnoreCase)
                      .ToDictionary(g => g.Key, g => (g.First().Entry, g.First().Saved), StringComparer.OrdinalIgnoreCase);
        foreach (var model in models.Where(m => !Models.Any(c => string.Equals(c.Model, m, StringComparison.OrdinalIgnoreCase))))
            Models.Add(new HistoryModelChoice(model, model));
        _viewer.ShowSet([.. shown.Select(s => (s.Path, NameOf(s.Entry)))]);
        if (!_albumShown && shown.Count > 1)
        {
            _albumShown = true;
            _viewer.ViewMode = ImageViewMode.Album;
        }
        FollowShown();
    }

    /// <summary>An entry's card is named by its prompt, cut short; one with none, by its file.</summary>
    private static string NameOf(GenerationEntry entry) => entry.Made.Prompt.Trim() switch
    {
        { Length: 0 }       => Path.GetFileName(entry.Path),
        { Length: > 60 } p  => p[..59].TrimEnd() + "…",
        var p               => p,
    };

    /// <summary>The entry of the picture the page shows now.</summary>
    private void FollowShown()
    {
        if (_viewer.CurrentPath is { } path && _shown.TryGetValue(path, out var shown))
        {
            Current      = shown.Entry;
            CurrentSaved = shown.Saved;
        }
        else
        {
            Current      = null;
            CurrentSaved = false;
        }
    }

    /// <summary>The History page, for the assistant: how many pictures it shows, the one shown and how it was made.</summary>
    internal string HistoryContext(int shown, int at)
    {
        if (shown == 0) return "Generation history: no picture made in this workspace matches the filters. Call picture_history to read the history.";
        var current = Current is { } entry
            ? $" Showing {at + 1} of {shown}: '{Path.GetFileName(entry.Path)}', {PictureMadeWith.BriefOf(entry.Made)}{(CurrentSaved ? "" : " — " + CurrentNote)}."
            : string.Empty;
        return $"Generation history: {shown} picture(s) made in this workspace.{current} Call picture_history for the history as text.";
    }

    /// <summary>The form that makes this kind of picture, set up as it was made, in an Artist tab.</summary>
    [RelayCommand(CanExecute = nameof(CanRecall))]
    private void Recall() => Ask(batch: false);

    /// <summary>The same, drawing a batch of variations from new seeds.</summary>
    [RelayCommand(CanExecute = nameof(CanRecall))]
    private void MoreLikeThis() => Ask(batch: true);

    /// <summary>A drawn picture or a layer is set up again from nothing; an edit, on its own picture, which must still be there.</summary>
    private bool CanRecall() => Current is { } entry && (entry.Made.Kind is MakingKind.Drawn or MakingKind.Layer || CurrentSaved);

    private void Ask(bool batch)
    {
        if (Current is not { } entry) return;
        var made = batch ? entry.Made with { Seed = null } : entry.Made;
        var asked = new Dictionary<string, string> { ["recall"] = PictureMadeRecord.Encode(made) };
        if (batch) asked[ArtistTabRegistration.MoreParameter] = "1";
        if (made.Kind is not (MakingKind.Drawn or MakingKind.Layer)) asked["path"] = entry.Path;
        _shell.OpenTab(ArtistTabRegistration.StaticPageKind, asked);
    }

    /// <summary>The picture, in an Images tab of its own.</summary>
    [RelayCommand(CanExecute = nameof(CurrentSaved))]
    private void Open()
    {
        if (Current is { } entry) _shell.OpenTab(ImageTabRegistration.StaticPageKind, new Dictionary<string, string> { ["paths"] = entry.Path });
    }

    /// <summary>The folder the picture is saved in, in a file tab.</summary>
    [RelayCommand(CanExecute = nameof(CurrentSaved))]
    private void ShowInFolder()
    {
        if (Current is { } entry && Path.GetDirectoryName(entry.Path) is { Length: > 0 } folder)
            _shell.OpenTab("FileSystem", new Dictionary<string, string> { ["mode"] = "path", ["path"] = folder });
    }

    /// <summary>Pins the entry, so it is never dropped to make room — or lets it go with the oldest again.</summary>
    [RelayCommand(CanExecute = nameof(HasCurrent))]
    private void Pin()
    {
        if (Current is { } entry) _ = Task.Run(() => _history.Pin(entry.Id, !entry.Pinned));
    }

    /// <summary>Takes the entry out of the history; the picture itself stays.</summary>
    [RelayCommand(CanExecute = nameof(HasCurrent))]
    private void Forget()
    {
        if (Current is { } entry) _ = Task.Run(() => _history.Forget(entry.Id));
    }

    /// <summary>Opens the workspace's generation history, as an Images page.</summary>
    internal static void OpenPage(IShellServices shell)
        => shell.OpenTab(ImageTabRegistration.StaticPageKind, new Dictionary<string, string> { [ImageTabRegistration.HistoryParameter] = "1" });

    public void Dispose()
    {
        _cts.Cancel();
        _history.Changed -= OnHistoryChanged;
        _viewer.PropertyChanged -= OnViewerChanged;
        _cts.Dispose();
    }
}
