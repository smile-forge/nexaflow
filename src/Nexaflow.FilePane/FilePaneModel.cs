using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Localization;

namespace Nexaflow.FilePane;

/// <summary>How a pane draws its rows.</summary>
public enum FilePaneLayout
{
    /// <summary>A row a line, with its columns.</summary>
    Details,

    /// <summary>Names only, packed into columns.</summary>
    List,

    /// <summary>A row a line, with its columns, each folder opening in place beneath itself as an indented tree: the place the
    /// pane started at is the outline's root, and the pane stays there.</summary>
    Outline,
}

/// <summary>
/// One pane listing a place, named in no UI toolkit: where it is and the way there, what it lists and how, what is selected and
/// what the footer says of it. The shell makes one over the file-system providers the features publish; a host adds what it
/// does with the rows (<see cref="Commands"/>) — a browser's actions, a picker's choosing — and a view of any toolkit draws it.
/// </summary>
public sealed partial class FilePaneModel : ObservableObject
{
    public FilePaneModel(IFilePaneSource source, IFilePaneHost host)
    {
        Source     = source;
        Host       = host;
        Location   = new FilePaneLocation();
        Listing    = new FilePaneListing(Location, source, host);
        Navigation = new FilePaneNavigation(Location, Listing, source, host);

        Location.PropertyChanged += OnLocationChanged;
        Listing.PropertyChanged  += OnListingChanged;
        Listing.Counted          += Summarise;
        Navigation.Arrived       += () => Selection = [];
        Summarise();
    }

    /// <summary>What the pane reads through.</summary>
    public IFilePaneSource Source { get; }

    /// <summary>What the pane asks of its thread and the shell.</summary>
    public IFilePaneHost Host { get; }

    public FilePaneLocation Location { get; }

    public FilePaneListing Listing { get; }

    public FilePaneNavigation Navigation { get; }

    /// <summary>What the host does with the rows; null for a pane that only shows and opens.</summary>
    public IFilePaneCommands? Commands { get; set; }

    /// <summary>How the rows are drawn; the person chooses.</summary>
    [ObservableProperty] private FilePaneLayout _layout = FilePaneLayout.Details;

    partial void OnLayoutChanged(FilePaneLayout value) => Listing.IsOutline = value == FilePaneLayout.Outline;

    /// <summary>The rows a view last said were selected.</summary>
    [ObservableProperty] private IReadOnlyList<FilePaneItem> _selection = [];

    partial void OnSelectionChanged(IReadOnlyList<FilePaneItem> value) => Summarise();

    // ── Where it is, and what is listed ───────────────────────────────────────

    public string CurrentPath => Location.CurrentPath;

    public bool IsHome => Location.IsHome;

    public bool HasListingFailure => Listing.ListingFailure is not null;

    public string ListingFailureText => Listing.ListingFailure is { } failure ? Str.Format("FilePane.List.FailedFormat", failure) : string.Empty;

    /// <summary>The files the host offers — a picker's extensions; null offers every file. Folders are always shown, so the way to a
    /// file is.</summary>
    public Predicate<FilePaneItem>? ItemFilter
    {
        get => _itemFilter;
        set
        {
            _itemFilter = value;
            OnPropertyChanged(nameof(RowFilter));
        }
    }

    private Predicate<FilePaneItem>? _itemFilter;

    /// <summary>Which rows the list shows: the host's narrowing, the footer's filter and the host's files together; null shows them
    /// all.</summary>
    public Predicate<FilePaneItem>? RowFilter
    {
        get
        {
            var footer    = FilePaneListing.FilterFor(Listing.ActiveFilter);
            var host      = _itemFilter;
            var narrowing = _narrowing;
            var shows     = host is null ? footer
                          : item => (footer is null || footer(item)) && (item.IsFolder || item.Place is not null || host(item));
            if (narrowing is null) return shows;
            return item => narrowing(item) && (shows is null || shows(item));
        }
    }

    /// <summary>The rows the host narrows the list to, folders as well as files — a search's hits and the folders on the way to them;
    /// null narrows nothing.</summary>
    public Predicate<FilePaneItem>? Narrowing
    {
        get => _narrowing;
        set
        {
            _narrowing = value;
            OnPropertyChanged(nameof(RowFilter));
        }
    }

    private Predicate<FilePaneItem>? _narrowing;

    /// <summary>True while the footer's folder count filters the list to folders, which it shows in the accent colour.</summary>
    public bool ShowsFoldersOnly => Listing.ActiveFilter == FilePaneFilter.FoldersOnly;

    /// <summary>True while the footer's file count filters the list to files.</summary>
    public bool ShowsFilesOnly => Listing.ActiveFilter == FilePaneFilter.FilesOnly;

    [RelayCommand]
    private void ToggleFolderFilter() => Listing.ToggleFilter(FilePaneFilter.FoldersOnly);

    [RelayCommand]
    private void ToggleFileFilter() => Listing.ToggleFilter(FilePaneFilter.FilesOnly);

    [RelayCommand]
    private void SortBy(string key) => Listing.SortBy(key);

    /// <summary>Reads the place again after its listing failed.</summary>
    [RelayCommand]
    private void RetryListing() => Navigation.Refresh();

    /// <summary>Opens a folder of an outline in place, or shuts it.</summary>
    [RelayCommand]
    private Task ToggleOutline(FilePaneItem? folder) => folder is null ? Task.CompletedTask : Listing.ToggleAsync(folder);

    /// <summary>Opens an arranged list's stack beneath it, or shuts it.</summary>
    [RelayCommand]
    private void ToggleStack(FilePaneItem? row)
    {
        if (row is FilePaneStack stack) Listing.ToggleStack(stack);
    }

    // ── What a host's search found ────────────────────────────────────────────

    // The folders the person had open before a search opened the way to what it found, so clearing it hands the outline back as it
    // was rather than splayed open; null while nothing found is shown.
    private HashSet<string>? _openBeforeFound;

    /// <summary>
    /// Answers a host's search in place: only <paramref name="found"/> and the folders on the way to each are shown, every one of those
    /// folders opened — a find five folders down is no use if reaching it still takes five clicks — and each found row washed, apart from
    /// the folders that are only on the way to one. Shown again, the outline the person had open before the first stays remembered.
    /// </summary>
    public async Task ShowFoundAsync(IReadOnlyCollection<string> found)
    {
        var names = StringComparer.FromComparison(Location.Folder?.NameComparison ?? StringComparison.OrdinalIgnoreCase);
        _openBeforeFound ??= new HashSet<string>(Listing.Entries.Where(row => row.IsExpanded).Select(row => row.Path), names);

        var root  = CurrentPath;
        var hits  = new HashSet<string>(found, names);
        var shown = new HashSet<string>(hits, names);
        foreach (var path in hits)
            for (var above = Source.ParentOf(path); above is not null && !names.Equals(above, root) && Source.IsWithin(above, root);
                 above = Source.ParentOf(above))
                shown.Add(above);

        Narrowing = row => shown.Contains(row.Path);
        foreach (var path in hits) await Listing.RevealAsync(path);
        foreach (var row in Listing.Entries) row.IsHighlighted = hits.Contains(row.Path);
    }

    /// <summary>Shows every row again, washes none, and shuts the folders the search opened — the deepest first, so each shuts round
    /// what it holds — handing the outline back as the person had it.</summary>
    public void ClearFound()
    {
        Narrowing = null;
        foreach (var row in Listing.Entries) row.IsHighlighted = false;

        if (_openBeforeFound is { } open)
            foreach (var row in Listing.Entries.Where(row => row.IsExpanded && !open.Contains(row.Path)).OrderByDescending(row => row.Depth).ToList())
                Listing.Collapse(row);
        _openBeforeFound = null;
    }

    /// <summary>Whether the rows a place hides — Windows' hidden and system files — are listed, in the list and in the tree. Every
    /// row is until the pane's host says otherwise; those left out are counted in the footer. A change reads the place again.</summary>
    public bool ShowsHidden
    {
        get => Listing.Showing.ShowsHidden;
        set
        {
            if (Listing.Showing.ShowsHidden == value) return;
            Listing.Showing.ShowsHidden = value;
            OnPropertyChanged();
            Navigation.Refresh();
        }
    }

    private void OnLocationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FilePaneLocation.Folder)) return;
        OnPropertyChanged(nameof(CurrentPath));
        OnPropertyChanged(nameof(IsHome));
    }

    private void OnListingChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(FilePaneListing.ListingFailure):
                OnPropertyChanged(nameof(HasListingFailure));
                OnPropertyChanged(nameof(ListingFailureText));
                break;
            case nameof(FilePaneListing.ActiveFilter):
                OnPropertyChanged(nameof(RowFilter));
                OnPropertyChanged(nameof(ShowsFoldersOnly));
                OnPropertyChanged(nameof(ShowsFilesOnly));
                break;
        }
    }

    // ── The footer: the counts, which double as a filter ──────────────────────

    [ObservableProperty] private string _selectionSummary = string.Empty;
    [ObservableProperty] private string _folderCountText  = string.Empty;
    [ObservableProperty] private string _fileCountText    = string.Empty;
    [ObservableProperty] private bool   _hasFolders;
    [ObservableProperty] private bool   _hasFiles;
    [ObservableProperty] private bool   _showCountSeparator;
    [ObservableProperty] private bool   _isEmpty = true;

    /// <summary>The footer from the counts the listing last published — never counted off the live collection, which the
    /// loader may still be appending to — and the selection. What the place hides and the pane leaves out is counted beside
    /// what it lists: "8 folders (2 hidden)".</summary>
    private void Summarise()
    {
        int folders = Listing.FolderCount, files = Listing.FileCount, selected = Selection.Count;
        int hiddenFolders = Listing.HiddenFolderCount, hiddenFiles = Listing.HiddenFileCount;
        HasFolders         = folders + hiddenFolders > 0;
        HasFiles           = files + hiddenFiles > 0;
        ShowCountSeparator = HasFolders && HasFiles;
        IsEmpty            = !HasFolders && !HasFiles;
        FolderCountText    = WithHidden(folders == 1 ? Str.Format("FilePane.Footer.FolderCountOne", folders) : Str.Format("FilePane.Footer.FolderCountMany", folders), hiddenFolders);
        FileCountText      = WithHidden(files == 1 ? Str.Format("FilePane.Footer.FileCountOne", files) : Str.Format("FilePane.Footer.FileCountMany", files), hiddenFiles);
        SelectionSummary   = selected > 0 ? Str.Format("FilePane.Footer.SelectedFormat", selected) : string.Empty;
    }

    /// <summary><paramref name="count"/>, and how many more the place hides where it hides any.</summary>
    private static string WithHidden(string count, int hidden)
        => hidden > 0 ? Str.Format("FilePane.Footer.HiddenFormat", count, hidden) : count;

    // ── While a view shows it ─────────────────────────────────────────────────

    /// <summary>Starts following what changes the place open — under it, and elsewhere in the app — while a view shows the pane.</summary>
    public void Attach()
    {
        Listing.AttachBusyTracking();
        Listing.AttachFolderWatching();
    }

    /// <summary>Stops following, so nothing longer-lived holds the pane once no view shows it.</summary>
    public void Detach()
    {
        Listing.DetachBusyTracking();
        Listing.DetachFolderWatching();
    }
}
