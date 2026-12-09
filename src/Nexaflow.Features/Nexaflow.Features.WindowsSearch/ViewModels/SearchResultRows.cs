using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using Nexaflow.Features.Common.FileSystems;
using Nexaflow.Features.Common.Search;
using Nexaflow.FilePane;
using Nexaflow.Localization;

namespace Nexaflow.Features.WindowsSearch.ViewModels;

/// <summary>
/// The search's results on the shared file pane: each result a row, in the order the search keeps them — what is proven above what is
/// probable, above what is not yet checked — with where it is beside its name, and how sure the search is of it on the row: not yet
/// checked faded and marked quietly, a hit in a file type that can't be read properly marked in the warning colour, one that couldn't be
/// checked marked quietly, and one checked and found not to match struck through on its way out. Opening a row opens the result as the
/// page does, and the row selected is the page's selection.
/// </summary>
internal sealed class SearchResultRows : IFilePaneCommands, IDisposable
{
    /// <summary>The facet and column of where a result is, relative to the root searched.</summary>
    public const string LocationField = "WindowsSearch.Location";

    private readonly ObservableCollection<SearchResultEntry> _results;
    private readonly FilePaneRowSet _rows;
    private readonly Action<SearchResultEntry> _open;
    private readonly Action<SearchResultEntry?> _selected;
    private readonly Dictionary<SearchResultEntry, FilePaneItem> _rowOf = [];
    private readonly Dictionary<FilePaneItem, SearchResultEntry> _entryOf = [];

    /// <param name="fileSystems">The runtime's file systems, which open a result's place.</param>
    /// <param name="results">The search's results, kept by the page in its order.</param>
    /// <param name="label">What the results answer — the search.</param>
    /// <param name="open">What opening a result does: a folder in a Files tab, a file in its program.</param>
    /// <param name="selected">Told the result selected, or none.</param>
    public SearchResultRows(IFileSystems fileSystems, ObservableCollection<SearchResultEntry> results, string label,
                            Action<SearchResultEntry> open, Action<SearchResultEntry?> selected)
    {
        _results  = results;
        _open     = open;
        _selected = selected;
        _rows     = fileSystems.CreateRowSet(label,
                    [new FilePaneField(LocationField, Str.Get("WindowsSearch.Column.Location"), 240, Sortable: true, FilePaneFieldPlace.AfterName)]);

        Pane          = fileSystems.CreatePane(_rows);
        Pane.Commands = this;
        Pane.PropertyChanged += OnPaneChanged;
        _results.CollectionChanged += OnResultsChanged;
        Show();
        Started = Pane.Navigation.StartAt(_rows.Root.Path);
    }

    public FilePaneModel Pane { get; }

    /// <summary>The pane's first reading of the results.</summary>
    public Task Started { get; }

    /// <summary>What the results answer, as the place's crumb says.</summary>
    public string Label
    {
        get => _rows.Label;
        set => _rows.Label = value;
    }

    private void OnResultsChanged(object? sender, NotifyCollectionChangedEventArgs e) => Show();

    /// <summary>The rows become the results as the page holds them, in its order: each result keeps its row, a new one is given one,
    /// and a gone one's row goes with it.</summary>
    private void Show()
    {
        var kept = _results.ToHashSet();
        foreach (var gone in _rowOf.Keys.Where(entry => !kept.Contains(entry)).ToList()) Forget(gone);
        _rows.Replace([.. _results.Select(RowOf)]);
    }

    private FilePaneItem RowOf(SearchResultEntry entry)
    {
        if (_rowOf.TryGetValue(entry, out var known)) return known;

        var row = new FilePaneItem
        {
            Name     = entry.FileName,
            Path     = entry.FilePath,
            IsFolder = entry.IsFolder,
            Size     = entry.SizeBytes ?? 0,
            Modified = entry.Modified ?? DateTime.MinValue,
            TypeName = entry.Kind,
            Facets   = new Dictionary<string, object?> { [LocationField] = entry.Directory },
        };
        _rowOf[entry]   = row;
        _entryOf[row]   = entry;
        entry.PropertyChanged += OnEntryChanged;
        ShowStanding(entry, row);
        return row;
    }

    private void Forget(SearchResultEntry entry)
    {
        entry.PropertyChanged -= OnEntryChanged;
        if (_rowOf.Remove(entry, out var row)) _entryOf.Remove(row);
    }

    private void OnEntryChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SearchResultEntry.State) && sender is SearchResultEntry entry && _rowOf.TryGetValue(entry, out var row))
            ShowStanding(entry, row);
    }

    /// <summary>How sure the search is of a result, on its row.</summary>
    private static void ShowStanding(SearchResultEntry entry, FilePaneItem row)
    {
        (row.Mark, row.Standing) = entry.State switch
        {
            SearchHitState.Candidate  => (new FilePaneMark("?", Str.Get("WindowsSearch.Badge.Queued"), FilePaneTone.Muted), FilePaneStanding.Tentative),
            SearchHitState.Uncertain  => (new FilePaneMark("?", Str.Get("WindowsSearch.Badge.Uncertain"), FilePaneTone.Warning), FilePaneStanding.Settled),
            SearchHitState.Unreadable => (new FilePaneMark("?", Str.Get("WindowsSearch.Badge.Unreadable"), FilePaneTone.Muted), FilePaneStanding.Settled),
            SearchHitState.Rejected   => (new FilePaneMark("✕", Str.Get("WindowsSearch.Badge.Rejected"), FilePaneTone.Danger), FilePaneStanding.Withdrawn),
            _                         => ((FilePaneMark?)null, FilePaneStanding.Settled),
        };
    }

    private void OnPaneChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FilePaneModel.Selection)) return;
        _selected(Pane.Selection is [var row] && _entryOf.TryGetValue(row, out var entry) ? entry : null);
    }

    /// <summary>A result opened as the page opens one.</summary>
    public bool Open(FilePaneItem item)
    {
        if (_entryOf.TryGetValue(item, out var entry)) _open(entry);
        return true;
    }

    /// <summary>Results are files and folders on this computer, dragged out as themselves.</summary>
    public ValueTask<IReadOnlyList<string>> PathsToDragAsync(IReadOnlyList<FilePaneItem> items) => new([.. items.Select(item => item.Path)]);

    public IReadOnlyList<FilePaneMenuEntry> MenuFor(IReadOnlyList<FilePaneItem> items) => [];

    public IReadOnlyList<FilePaneMenuEntry> MenuForFolder(FilePaneTreeNode node) => [];

    public bool CanRename(FilePaneItem item) => false;

    public bool Rename(FilePaneItem item, string name) => false;

    public void Dispose()
    {
        _results.CollectionChanged -= OnResultsChanged;
        Pane.PropertyChanged -= OnPaneChanged;
        foreach (var entry in _rowOf.Keys.ToList()) Forget(entry);
    }
}
