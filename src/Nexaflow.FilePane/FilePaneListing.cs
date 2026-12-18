using System.ComponentModel;
using System.Threading.Channels;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Interaction;

namespace Nexaflow.FilePane;

/// <summary>
/// What the place open holds, as the pane lists it: read off the pane's thread and committed a batch at a time, sorted and
/// filtered as the person asks, kept up with while the pane is shown, and held back while another part of the app is changing
/// the place.
/// </summary>
public sealed partial class FilePaneListing : ObservableObject
{
    private const int StreamThreshold = 1000;
    private const int ChunkSize       = 512;

    private readonly FilePaneLocation _location;
    private readonly IFilePaneSource _source;
    private readonly IFilePaneHost _host;

    public FilePaneListing(FilePaneLocation location, IFilePaneSource source, IFilePaneHost host)
    {
        _location = location;
        _source   = source;
        _host     = host;
        _previousFolderTimeout = host.CreateDelay(PreviousFolderGrace, TakeDownPreviousFolder);
        _location.PropertyChanged += OnLocationChanged;
        Entries.CollectionChanged += (_, _) =>
        {
            if (_arrangementHeld > 0) _arrangementOwed = true;
            else Rearrange();
        };
    }

    /// <summary>The rows the pane lists: the place's files and folders, or home's places.</summary>
    public RangeObservableCollection<FilePaneItem> Entries { get; } = [];

    // ── Counts ────────────────────────────────────────────────────────────────

    /// <summary>Folders in <see cref="Entries"/>, kept in step by whatever fills it — never counted off the live collection,
    /// which the loader is still appending to.</summary>
    public int FolderCount { get; private set; }

    /// <summary>Files in <see cref="Entries"/>, kept as <see cref="FolderCount"/> is.</summary>
    public int FileCount { get; private set; }

    /// <summary>Folders the place holds that are left out of <see cref="Entries"/> because it hides them (<see cref="Showing"/>).</summary>
    public int HiddenFolderCount { get; private set; }

    /// <summary>Files left out as <see cref="HiddenFolderCount"/>'s folders are.</summary>
    public int HiddenFileCount { get; private set; }

    /// <summary>Whether the rows a place hides are listed; read as each place is read.</summary>
    public FilePaneShowing Showing { get; } = new();

    /// <summary>Raised when <see cref="FolderCount"/> and <see cref="FileCount"/> were set, on the pane's thread.</summary>
    public event Action? Counted;

    private void SetCounts(int folders, int files, int hiddenFolders = 0, int hiddenFiles = 0)
    {
        FolderCount       = folders;
        FileCount         = files;
        HiddenFolderCount = hiddenFolders;
        HiddenFileCount   = hiddenFiles;
        Counted?.Invoke();
    }

    /// <summary>Lists nothing.</summary>
    public void Clear()
    {
        StopHoldingPreviousFolder();
        _listsAFolder = false;
        Entries.Clear();
        SetCounts(0, 0);
    }

    // ── Sort and filter ───────────────────────────────────────────────────────

    /// <summary>The key the rows are sorted by — one of <see cref="FilePaneSortKeys"/>, or an owner column's key.</summary>
    [ObservableProperty] private string _sortColumn = FilePaneSortKeys.Name;
    [ObservableProperty] private bool   _sortAscending = true;

    /// <summary>What each place is sorted by until the person asks otherwise: by name, or — a row set — as the place lists its rows.</summary>
    public string DefaultSort { get; set; } = FilePaneSortKeys.Name;

    /// <summary>Which rows the person asked to see; a view shows those <see cref="FilterFor"/> passes.</summary>
    [ObservableProperty] private FilePaneFilter _activeFilter = FilePaneFilter.None;

    /// <summary>Which rows come first, before the sort key orders each group. Its host sets it before the pane is first read.</summary>
    public FilePaneGrouping Grouping { get; set; } = FilePaneGrouping.FoldersFirst;

    /// <summary>The rows <paramref name="filter"/> lets through, or null when it lets every row through.</summary>
    public static Predicate<FilePaneItem>? FilterFor(FilePaneFilter filter) => filter switch
    {
        FilePaneFilter.FoldersOnly => static e => e.IsFolder,
        FilePaneFilter.FilesOnly   => static e => !e.IsFolder,
        _                      => null,
    };

    /// <summary>Shows only <paramref name="filter"/>'s rows, or every row again when they are what is shown.</summary>
    public void ToggleFilter(FilePaneFilter filter) => ActiveFilter = ActiveFilter == filter ? FilePaneFilter.None : filter;

    /// <summary>Sorts by <paramref name="column"/>, or the other way when it is the column already sorted by. A place still
    /// being read is sorted once it is read through.</summary>
    public void SortBy(string column)
    {
        // A column's order chosen is the reader's own for this place: an arrangement steps aside until they go somewhere else.
        if (!_sortChosenHere)
        {
            _sortChosenHere = true;
            Rearrange();
        }

        if (SortColumn == column)
            SortAscending = !SortAscending;
        else
        {
            SortColumn    = column;
            SortAscending = true;
        }

        if (IsLoadingEntries) { _resortPending = true; return; }
        ResortEntries();
    }

    /// <summary>Sorts as each place starts, ascending, and shows every row: home in the order its places are listed — the drives, then each
    /// provider's rows, which a name would scramble — and anywhere else by <see cref="DefaultSort"/>.</summary>
    public void ResetSortAndFilter()
    {
        SortColumn    = _location.Folder?.IsHome == true ? FilePaneSortKeys.AsListed : DefaultSort;
        SortAscending = true;
        ActiveFilter  = FilePaneFilter.None;
    }

    /// <summary>The rows sorted: as one level, or — an outline — each folder's rows among themselves, kept beneath it.</summary>
    private List<FilePaneItem> Sorted(IEnumerable<FilePaneItem> source, StringComparer names)
    {
        var rows = source as IReadOnlyList<FilePaneItem> ?? [.. source];
        if (!IsOutline || rows.Count == 0) return SortedLevel(rows, names);

        // Each row beneath the nearest row before it that sits a level higher; the rows with none are the root's.
        var beneath = new Dictionary<FilePaneItem, List<FilePaneItem>>();
        var top     = new List<FilePaneItem>();
        var trail   = new Stack<FilePaneItem>();
        foreach (var row in rows)
        {
            while (trail.Count > 0 && trail.Peek().Depth >= row.Depth) trail.Pop();
            if (trail.Count == 0) top.Add(row);
            else if (beneath.TryGetValue(trail.Peek(), out var level)) level.Add(row);
            else beneath[trail.Peek()] = [row];
            trail.Push(row);
        }

        var sorted = new List<FilePaneItem>(rows.Count);
        Emit(top);
        return sorted;

        void Emit(List<FilePaneItem> level)
        {
            foreach (var row in SortedLevel(level, names))
            {
                sorted.Add(row);
                if (beneath.TryGetValue(row, out var below)) Emit(below);
            }
        }
    }

    /// <summary>Grouped as <see cref="Grouping"/> says, then by the sort key; values that cannot compare (a column a row has no
    /// facet for) go last.</summary>
    private List<FilePaneItem> SortedLevel(IEnumerable<FilePaneItem> source, StringComparer names)
    {
        var key        = SortColumn;
        var ascending  = SortAscending;
        var comparison = Comparer<object?>.Create((a, b) => (a, b) switch
        {
            (null, null)               => 0,
            (null, _)                  => 1,
            (_, null)                  => -1,
            (string x, string y)       => names.Compare(x, y),
            (IComparable x, var y)     => x.CompareTo(y),
            _                          => 0,
        });

        // Ordered stably, so rows the key cannot tell apart — every row, sorted as the place lists them — keep the place's order.
        var filesFirst = Grouping == FilePaneGrouping.FilesFirst;
        var grouped    = Grouping == FilePaneGrouping.AsListed
            ? source.OrderBy(_ => 0)
            : source.OrderBy(e => filesFirst ? e.IsFolder : !e.IsFolder);
        if (key.Length == 0) return grouped.ToList();
        var ordered = ascending
            ? grouped.ThenBy(e => e.SortValueOf(key), comparison)
            : grouped.ThenByDescending(e => e.SortValueOf(key), comparison);
        return ordered.ToList();
    }

    private StringComparer NamesHere => StringComparer.FromComparison(_location.Folder?.NameComparison ?? StringComparison.OrdinalIgnoreCase);

    /// <summary>Reorders <see cref="Entries"/> by the active sort without reading the place again: the rows move, or — a large set,
    /// sorted off the pane's thread — the list is replaced with one Reset.</summary>
    private async void ResortEntries()
    {
        var path     = _location.CurrentPath;
        var snapshot = Entries.ToList();
        var names    = NamesHere;

        var sorted = snapshot.Count > StreamThreshold
            ? await Task.Run(() => Sorted(snapshot, names))
            : Sorted(snapshot, names);

        // A navigation may have replaced the contents while we were sorting.
        if (_location.CurrentPath != path) return;

        // The rows move rather than being replaced, so a view keeps its selection and the place it is scrolled to; past the streaming
        // threshold moving every row costs more than drawing the list again, and it is replaced.
        using (HoldArrangement())
        {
            if (sorted.Count > StreamThreshold) Entries.ReplaceAll(sorted);
            else Entries.MatchTo(sorted, row => (object)row, ReferenceEqualityComparer.Instance, (_, _) => true);
        }
    }

    // ── Reading the place ─────────────────────────────────────────────────────
    // The place open is read off the pane's thread. Each read runs under its own token; starting a new one cancels the previous,
    // so rapid clicks settle on the last place clicked and stale listings are abandoned. Places at or below StreamThreshold
    // are sorted and shown in one shot; larger ones stream in batches of at least ChunkSize (unsorted, listing order) so the
    // first page appears at once and the read never waits on the list. Every batch reaches the list as one notification,
    // never one per row.

    [ObservableProperty] private bool _isLoadingEntries;

    /// <summary>
    /// The rows listed are still the place just left. A navigation leaves them standing until the new place's first rows
    /// replace them, so the list re-binds the rows it has rather than making new ones — a grid builds a row from nothing many
    /// times slower than it re-binds one, and the list never goes blank between two places. Nothing may be done to them
    /// meanwhile, and a place slow to answer has them taken down once <see cref="PreviousFolderGrace"/> is up, so they never
    /// stand in for the new place's rows while it is read.
    /// </summary>
    [ObservableProperty] private bool _holdsPreviousFolder;

    /// <summary>How long the place left behind may stand while the new one is read: a few frames, longer than a folder on this
    /// machine takes to answer and shorter than a reader notices.</summary>
    private static readonly TimeSpan PreviousFolderGrace = TimeSpan.FromMilliseconds(50);

    private readonly IFilePaneDelay _previousFolderTimeout;

    /// <summary><see cref="Entries"/> holds a folder's rows — not home's places, not nothing — so a navigation away can leave
    /// them standing in the list that shows them.</summary>
    private bool _listsAFolder;

    /// <summary>The new place has not answered within the grace: the place left behind comes down, and the list shows it is
    /// reading.</summary>
    private void TakeDownPreviousFolder()
    {
        if (!HoldsPreviousFolder) return;
        StopHoldingPreviousFolder();
        _listsAFolder = false;
        Entries.Clear();
        SetCounts(0, 0);
    }

    private void StopHoldingPreviousFolder()
    {
        _previousFolderTimeout.Stop();
        HoldsPreviousFolder = false;
    }

    /// <summary>Why the place could not be read through — gone, access denied, a dropped connection — or null when it was.</summary>
    [ObservableProperty] private string? _listingFailure;

    /// <summary>The newest read of the place open, done once its every row is in <see cref="Entries"/>.</summary>
    public Task EntriesLoaded { get; private set; } = Task.CompletedTask;

    private CancellationTokenSource? _loadCts;
    private bool _resortPending;

    /// <summary>The place changed while it was being read: read it again, in place, once this reading is done.</summary>
    private bool _reloadWhenLoaded;

    /// <summary>Reads the place open for <paramref name="read"/>. A reload of the place already listed — after a delete, a
    /// paste, a refresh, a change under it — keeps its rows until the new ones replace them; otherwise the list empties at
    /// once.</summary>
    public void ReadFolder(FilePaneRead read) => EntriesLoaded = RefreshEntriesAsync(read);

    /// <summary>Cancels any read in flight, so no handle on the place is held open — asked before something changes or deletes
    /// it.</summary>
    public void CancelRead() => _loadCts?.Cancel();

    /// <summary>One unit of work handed from the background reader to the pane's thread. <paramref name="Replace"/> = the
    /// batch replaces whatever the list holds — the whole sorted set of a small place, or the first chunk of a streamed one;
    /// otherwise its items are appended after the chunks already shown. Either way the list hears of it as one Reset.</summary>
    /// <param name="Failure">Why the listing stopped before the place was read through, on the batch that ends it.</param>
    private readonly record struct LoadBatch(IReadOnlyList<FilePaneItem> Items, bool Replace, int Folders, int Files, int HiddenFolders, int HiddenFiles,
                                             string? Failure = null);

    /// <summary>
    /// Lists the place open, cancelling any listing already in flight. The reader (<see cref="ProduceEntriesAsync"/>) runs off
    /// the pane's thread and hands batches through a bounded channel; this is the only place that touches
    /// <see cref="Entries"/>, and every <c>await</c> here resumes on the pane's thread it was called on. The channel holds one
    /// batch, and the reader does not wait on it mid-place: what it reads while a batch is still waiting joins the next, so each
    /// turn here takes everything found since the last.
    /// <para>
    /// Every batch is committed with one notification. One <c>Add</c> per row, arriving straight after the list was cleared and
    /// before it had been laid out again, left a scrolled list's virtualizing panel working from the offset it had before the
    /// clear.
    /// </para>
    /// <para>
    /// A reload of the place already listed keeps its rows until the first batch replaces them, matching each to its fresh
    /// reading, so the list keeps the reader's place. A navigation leaves the old place's rows standing, inert, until the new
    /// one's first batch replaces them or <see cref="PreviousFolderGrace"/> is up (<see cref="HoldsPreviousFolder"/>).
    /// </para>
    /// </summary>
    private async Task RefreshEntriesAsync(FilePaneRead read)
    {
        var folder = _location.Folder;
        if (folder is null) return;
        using var _t = _host.Measure($"Folder.RefreshEntriesAsync {folder.Path} (total, UI thread)");
        var path = folder.Path;
        var inPlace = read != FilePaneRead.Browse;

        // Another part of the app is changing this place (deleting it, say): it is not read — the view shows the wait panel —
        // and it is read again once the change is done.
        if (IsFolderBusy) { StopHoldingPreviousFolder(); _listsAFolder = false; Entries.Clear(); SetCounts(0, 0); IsLoadingEntries = false; return; }

        // Cancel (don't dispose) the previous load: a background thread may still hold its token, so disposing here could
        // throw instead of cancelling cleanly.
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        // A reload asked for while the place left behind still stands has nothing of this place's to keep.
        if (HoldsPreviousFolder) inPlace = false;
        if (!inPlace)
        {
            ListingFailure = null;
            _opened.Clear();
            ForgetArrangement();
            // The rows shown stand, as the place left behind, until this place's first rows replace them; their grace is
            // counted from the first navigation away, so a run of quick ones does not keep them up. Only a folder's rows
            // stand: home's places are drawn by another list, which must not show a folder's rows, nor the folder's list them.
            if (!_listsAFolder || folder.IsHome)
            {
                Entries.Clear();
                SetCounts(0, 0);
            }
            else if (!HoldsPreviousFolder)
            {
                _previousFolderTimeout.Restart();
                HoldsPreviousFolder = true;
            }
        }
        _resortPending   = false;
        _shut.Clear();   // what a shut folder held is read again, with the place
        IsLoadingEntries = true;
        var names = StringComparer.FromComparison(folder.NameComparison);

        var channel = Channel.CreateBounded<LoadBatch>(new BoundedChannelOptions(1)
        {
            FullMode     = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = true,
        });

        // Linked scope so we can always unblock the reader when the consumer stops.
        using var scope = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Reloading in place, the rows are already on screen, so there is nothing to show sooner by streaming: the place is read
        // and sorted whole, and only what differs from the rows shown is applied, so the list keeps what the reader is looking at.
        var producer = Task.Run(() => ProduceEntriesAsync(folder, read, channel.Writer, names, scope.Token, stream: !inPlace), scope.Token);

        var batches = 0;
        try
        {
            await foreach (var batch in channel.Reader.ReadAllAsync(ct))
            {
                if (_location.CurrentPath != path) break; // superseded mid-stream
                batches++;
                using (_host.Measure($"Folder.applyBatch#{batches} n={batch.Items.Count} replace={batch.Replace}"))
                {
                    StopHoldingPreviousFolder();   // the first batch replaces the place left behind
                    _listsAFolder = !folder.IsHome;
                    using (HoldArrangement())
                    {
                        if (batch.Replace && inPlace)
                            Entries.MatchTo(batch.Items, entry => entry.Path, names, (kept, fresh) => kept.TakeOn(fresh));
                        else if (batch.Replace)
                            Entries.ReplaceAll(batch.Items);
                        else
                            Entries.AddRange(batch.Items);
                    }
                    SetCounts(batch.Folders, batch.Files, batch.HiddenFolders, batch.HiddenFiles);
                    ListingFailure = batch.Failure;
                }
            }
            _host.Note("Folder.batches", batches.ToString());
        }
        catch (OperationCanceledException) { /* superseded by a newer navigation */ }
        catch (Exception ex) { ListingFailure = ex.Message; }
        finally
        {
            scope.Cancel();                       // unblock the reader if still writing
            try { await producer; } catch { /* observe */ }

            // Only finish if we're still the current load; a newer load owns the list now.
            if (!ct.IsCancellationRequested && _location.CurrentPath == path)
            {
                // Nothing arrived: the place could not be read (gone, access denied). The rows an in-place reload kept were
                // waiting to be replaced, and there is nothing to replace them with.
                if (batches == 0)
                {
                    StopHoldingPreviousFolder();
                    _listsAFolder = false;
                    Entries.Clear();
                    SetCounts(0, 0);
                }
                if (IsOutline && batches > 0) await ReopenAsync();
                IsLoadingEntries = false;
                if (_resortPending)
                {
                    _resortPending = false;
                    ResortEntries();
                }
                if (_reloadWhenLoaded)
                {
                    _reloadWhenLoaded = false;
                    EntriesLoaded = RefreshEntriesAsync(FilePaneRead.Changed);
                }
            }
        }
    }

    /// <summary>
    /// The background read. Buffers rows; past <see cref="StreamThreshold"/> it streams chunks (listing order, unsorted) so the
    /// first page shows while the rest loads; the first chunk replaces what the list holds and the rest append. After the
    /// first, a chunk is at least <see cref="ChunkSize"/> and holds everything read while the list was taking the one before,
    /// so the read goes at the place's pace and the list at its own. A smaller place is sorted and sent as one batch.
    /// </summary>
    private async Task ProduceEntriesAsync(FilePaneFolder folder, FilePaneRead read, ChannelWriter<LoadBatch> writer, StringComparer names,
                                           CancellationToken ct, bool stream)
    {
        using var _t = _host.Measure($"Folder.ProduceEntriesAsync {folder.Path} (background, incl. writer waits)");
        Exception? error = null;
        try
        {
            var buffer    = new List<FilePaneItem>(StreamThreshold + 1);
            bool streaming = false;
            string? failure = null;
            int folders = 0, files = 0, hiddenFolders = 0, hiddenFiles = 0;
            var showing = Showing.ShowsHidden;

            try
            {
                await foreach (var item in _source.ListAsync(folder, read, ct))
                {
                    // What the place hides is counted, not listed, unless the pane is asked to show it.
                    if (item.IsHidden && !showing)
                    {
                        if (item.IsFolder) hiddenFolders++; else hiddenFiles++;
                        continue;
                    }
                    if (item.IsFolder) folders++; else files++;
                    buffer.Add(item);

                    if (!streaming)
                    {
                        if (stream && buffer.Count > StreamThreshold)
                        {
                            // The first page goes over at once, so the list shows rows while the rest is read.
                            streaming = true;
                            await writer.WriteAsync(new(buffer, Replace: true, folders, files, hiddenFolders, hiddenFiles), ct);
                            buffer = new List<FilePaneItem>(ChunkSize);
                        }
                    }
                    // Never waits on the list: while it is still taking the last batch, what is read here joins the next one.
                    // Each turn of the pane's thread ends in a rendered frame, so a read that waited would go at one chunk per
                    // frame however fast the place answers.
                    else if (buffer.Count >= ChunkSize && writer.TryWrite(new(buffer, false, folders, files, hiddenFolders, hiddenFiles)))
                    {
                        buffer = new List<FilePaneItem>(ChunkSize);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Gone, access denied, a dropped connection — part way through, or before the first row. What was read is
                // listed, and the view says why the rest is not.
                failure = ex.Message;
            }

            _host.Note($"Folder.entries {folder.Path}", $"{folders} folders, {files} files");
            ct.ThrowIfCancellationRequested();

            if (!streaming)
            {
                // A small or medium place: the whole set sorted (off the pane's thread), one Reset.
                List<FilePaneItem> sorted;
                using (_host.Measure($"Folder.sort n={buffer.Count}"))
                    sorted = Sorted(buffer, names);
                await writer.WriteAsync(new(sorted, true, folders, files, hiddenFolders, hiddenFiles, failure), ct);
            }
            else if (buffer.Count > 0 || failure is not null)
            {
                await writer.WriteAsync(new(buffer, false, folders, files, hiddenFolders, hiddenFiles, failure), ct);
            }
        }
        catch (Exception ex) { error = ex; }
        finally { writer.TryComplete(error); }
    }

    // ── Another part of the app changing the place ────────────────────────────
    // While another part of the app is mid-change on this place (deleting this worktree, say) the shell marks it busy; the view
    // shows a "please wait" panel in place of the list until it clears, then the place is looked at again. The signal is
    // followed only while the view is shown, since the shell outlives the pane.

    /// <summary>True while a long change is in flight on the place open.</summary>
    [ObservableProperty] private bool   _isFolderBusy;
    [ObservableProperty] private string _folderBusyMessage = string.Empty;

    /// <summary>Raised when a change on the place open finishes (its busy mark cleared), so the pane can read it again or move
    /// off it. Runs on the pane's thread.</summary>
    public event Action? FolderBusyCleared;

    /// <summary>Follows the busy signal and syncs the current state, while the view is shown.</summary>
    public void AttachBusyTracking()
    {
        _host.BusyChanged += RefreshBusyState;
        RefreshBusyState();
    }

    /// <summary>Stops following the busy signal, so the long-lived shell does not hold this pane.</summary>
    public void DetachBusyTracking() => _host.BusyChanged -= RefreshBusyState;

    /// <summary>Re-reads whether the place open is busy and, on a busy → idle change, raises <see cref="FolderBusyCleared"/>.</summary>
    private void RefreshBusyState()
    {
        var message = _location.Folder is { IsHome: false } folder ? _host.BusyMessageOf(folder.Path) : null;
        var nowBusy = !string.IsNullOrEmpty(message);
        var wasBusy = IsFolderBusy;

        FolderBusyMessage = message ?? string.Empty;
        IsFolderBusy      = nowBusy;

        if (wasBusy && !nowBusy) FolderBusyCleared?.Invoke();
    }

    private void OnLocationChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FilePaneLocation.Folder)) return;
        RefreshBusyState();
        WatchCurrentFolder();
    }

    // ── Keeping up with the place ─────────────────────────────────────────────

    /// <summary>The place's watch, held while the view is shown; null inside an archive or where the place cannot say.</summary>
    private IDisposable? _folderWatch;

    /// <summary>The view is shown, so the place open is watched.</summary>
    private bool _watchingFolder;

    /// <summary>The view was hidden while a place was watched: whatever changed meanwhile is caught up on its return.</summary>
    private bool _missedFolderChanges;

    /// <summary>
    /// Watches the place open while the view is shown, so the list keeps up with what changes there — a file added or deleted
    /// elsewhere, one a sync provider downloads, a phone plugged in at home — without the person reading it again. Coming back
    /// after being away catches up on what changed meanwhile.
    /// </summary>
    public void AttachFolderWatching()
    {
        _watchingFolder = true;
        WatchCurrentFolder();
        if (!_missedFolderChanges) return;
        _missedFolderChanges = false;
        OnFolderChanged(FilePaneChange.All);
    }

    public void DetachFolderWatching()
    {
        _watchingFolder = false;
        if (_folderWatch is not null) _missedFolderChanges = true;
        _folderWatch?.Dispose();
        _folderWatch = null;
    }

    private void WatchCurrentFolder()
    {
        _folderWatch?.Dispose();
        _folderWatch = null;
        if (!_watchingFolder || _location.Folder is not { InContainer: false } folder) return;
        _folderWatch = _source.Watch(folder, OnFolderChanged);
    }

    /// <summary>
    /// The place open changed: the rows the change named are drawn from outside the listing again, and the place is read again
    /// in place, so every row stays where it was and only what differs changes.
    /// </summary>
    private void OnFolderChanged(FilePaneChange change)
    {
        if (IsFolderBusy) return;   // the shell's own operation is changing it; the place is read again when that finishes

        // Only an owner's columns are drawn from outside the listing (a cloud file's status), so only where there are some is
        // a named row told to ask again.
        if (_location.Folder is { Fields.Count: > 0 })
            foreach (var entry in Entries)
                if (change.Touches(entry.Path)) entry.RecheckStatus();

        if (IsLoadingEntries)
        {
            _reloadWhenLoaded = true;
            return;
        }
        ReadFolder(FilePaneRead.Changed);
    }

    // ── Outline ──────────────────────────────────────────────────────────────────

    /// <summary>True while the rows are an outline: each folder opened shows what it holds beneath it, a level deeper, and the place
    /// read is the outline's root. Its model sets it from its layout.</summary>
    public bool IsOutline
    {
        get => _isOutline;
        internal set
        {
            if (_isOutline == value) return;
            _isOutline = value;
            Rearrange();
        }
    }

    private bool _isOutline;

    // The folders opened in place, by path: kept while the place is read again, so a reload opens them again, and let go of on
    // leaving it.
    private readonly HashSet<string> _opened = new(StringComparer.OrdinalIgnoreCase);

    // Folders shut since the place was last read, with the rows that were beneath them: opened again, they are put back as they were
    // rather than read again — a disk image's folder is slow to read. Let go of whenever the place is read again.
    private readonly Dictionary<FilePaneItem, List<FilePaneItem>> _shut = [];

    /// <summary>A folder of the outline about to be shut, and the rows about to go from beneath it — a view whose selection is among
    /// them hands it to the folder.</summary>
    public event Action<FilePaneItem, IReadOnlyList<FilePaneItem>>? Shutting;

    /// <summary>Opens <paramref name="folder"/> in place, or shuts it when it is open.</summary>
    public Task ToggleAsync(FilePaneItem folder)
    {
        if (!folder.IsExpanded) return ExpandAsync(folder);
        Collapse(folder);
        return Task.CompletedTask;
    }

    /// <summary>Shows what <paramref name="folder"/> holds beneath it — read from the source, or, shut since the place was read, put
    /// back as it was — sorted as the outline is; a folder opened beneath it before is opened again.</summary>
    public async Task ExpandAsync(FilePaneItem folder)
    {
        if (!IsOutline || !folder.IsFolder || folder.IsExpanded || !Entries.Contains(folder)) return;
        folder.IsExpanded = true;
        _opened.Add(folder.Path);

        var root = _location.CurrentPath;
        var rows = _shut.Remove(folder, out var held) ? Sorted(held, NamesHere) : await ReadLevelAsync(folder);

        // Shut again, gone, or the pane gone elsewhere while it was read; or not a place to open after all.
        var at = Entries.IndexOf(folder);
        if (!folder.IsExpanded || at < 0 || _location.CurrentPath != root) return;
        if (rows is null)
        {
            folder.IsExpanded = false;
            _opened.Remove(folder.Path);
            return;
        }

        Entries.InsertRange(at + 1, rows);
        foreach (var row in rows)
            if (row.IsFolder && !row.IsExpanded && _opened.Contains(row.Path)) await ExpandAsync(row);
    }

    /// <summary>Takes away what <paramref name="folder"/> holds from beneath it, and keeps it: opening the folder again puts it back as
    /// it was, folders opened inside it included.</summary>
    public void Collapse(FilePaneItem folder)
    {
        if (!folder.IsExpanded) return;
        folder.IsExpanded = false;
        _opened.Remove(folder.Path);

        var at = Entries.IndexOf(folder);
        if (at < 0) return;
        var end = at + 1;
        while (end < Entries.Count && Entries[end].Depth > folder.Depth) end++;
        var gone = Entries.Skip(at + 1).Take(end - at - 1).ToList();
        Shutting?.Invoke(folder, gone);
        Entries.RemoveRange(at + 1, gone.Count);
        _shut[folder] = gone;
    }

    /// <summary>Right on <paramref name="row"/>: a shut folder opens; an open one answers its first row, for the selection to go to.</summary>
    public async Task<FilePaneItem?> StepInAsync(FilePaneItem row)
    {
        if (!IsOutline || !row.IsFolder) return null;
        if (!row.IsExpanded)
        {
            await ExpandAsync(row);
            return null;
        }
        var at = Entries.IndexOf(row);
        return at >= 0 && at + 1 < Entries.Count && Entries[at + 1].Depth > row.Depth ? Entries[at + 1] : null;
    }

    /// <summary>Left on <paramref name="row"/>: an open folder shuts; anything else answers the folder it is in, for the selection to
    /// go to.</summary>
    public FilePaneItem? StepOut(FilePaneItem row)
    {
        if (!IsOutline) return null;
        if (row.IsExpanded)
        {
            Collapse(row);
            return null;
        }
        for (var i = Entries.IndexOf(row) - 1; i >= 0; i--)
            if (Entries[i].Depth < row.Depth) return Entries[i];
        return null;
    }

    /// <summary>Opens every folder on the way to <paramref name="path"/> so that its row is shown, and answers that row; null when
    /// it is not under the place, or a folder on the way could not be opened.</summary>
    public async Task<FilePaneItem?> RevealAsync(string path)
    {
        if (!IsOutline) return null;
        var names = NamesHere;
        for (;;)
        {
            if (Entries.FirstOrDefault(row => names.Equals(row.Path, path)) is { } shown) return shown;
            if (Entries.FirstOrDefault(row => row.IsFolder && !row.IsExpanded && _source.IsWithin(path, row.Path)) is not { } step) return null;
            await ExpandAsync(step);
            if (!step.IsExpanded) return null;
        }
    }

    /// <summary>What <paramref name="folder"/> holds, a level beneath it and sorted; null when it is no place to open.</summary>
    private async Task<List<FilePaneItem>?> ReadLevelAsync(FilePaneItem folder)
    {
        var ct   = _loadCts?.Token ?? CancellationToken.None;
        var rows = new List<FilePaneItem>();
        try
        {
            if (await _source.OpenFolderAsync(folder.Path, ct) is not { } opened) return null;
            await foreach (var row in _source.ListAsync(opened, FilePaneRead.Browse, ct))
            {
                if (!Showing.Shows(row)) continue;
                row.Depth = folder.Depth + 1;
                rows.Add(row);
            }
        }
        catch (Exception unread) when (unread is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // What was read of it stands; a folder that could not be read at all opens empty.
        }
        return Sorted(rows, NamesHere);
    }

    /// <summary>After the place is read again in place, the folders that were open are opened again: the reading kept their rows and
    /// took away what was beneath them.</summary>
    private async Task ReopenAsync()
    {
        foreach (var row in Entries.Where(row => row.Depth == 0 && row.IsFolder).ToList())
        {
            row.IsExpanded = false;
            if (_opened.Contains(row.Path)) await ExpandAsync(row);
        }
    }

    // ── Arranged ─────────────────────────────────────────────────────────────

    private IFilePaneArrangement? _arrangement;
    private bool _sortChosenHere;
    private bool _shownArranged;
    private int _arranging;
    private int _arrangementHeld;
    private bool _arrangementOwed;
    private IReadOnlyList<FilePaneArrangedGroup> _groups = [];
    private readonly Dictionary<string, FilePaneSection> _sections = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _folds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _openStacks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FilePaneStack> _stacks = new(StringComparer.Ordinal);

    /// <summary>
    /// The page's arrangement of the place's rows under headings — a browser's Smart view — or none, for the rows in the order
    /// of the column chosen. Changed, the rows shown are arranged again at once.
    /// </summary>
    public IFilePaneArrangement? Arrangement
    {
        get => _arrangement;
        set
        {
            if (ReferenceEquals(_arrangement, value)) return;
            if (_arrangement is not null) _arrangement.Changed -= Rearrange;
            _arrangement = value;
            if (_arrangement is not null)
            {
                // Asked for now, the arrangement is the reader's latest choice, over a column they chose before.
                _sortChosenHere = false;
                _arrangement.Changed += Rearrange;
            }
            Rearrange();
        }
    }

    /// <summary>
    /// Whether the list shows the arranged rows: there is an arrangement, the place is a folder rather than home, the layout is not
    /// an outline (which keeps each level's order) and the reader has not chosen a column's order here.
    /// </summary>
    public bool IsArranged => _arrangement is not null && !_isOutline && !_sortChosenHere && _location.Folder is { IsHome: false };

    /// <summary>The rows an arrangement shows: headings, the rows of the open ones, and a stack's files beneath it while it is open.</summary>
    public RangeObservableCollection<object> Shown { get; } = [];

    /// <summary>What the list shows: <see cref="Shown"/> while the place is arranged, <see cref="Entries"/> otherwise.</summary>
    public System.Collections.IList Rows => IsArranged ? Shown : Entries;

    /// <summary>The place's rows a choice in the list stands for: a stack's files for the stack, none for a heading, each once.</summary>
    public static IReadOnlyList<FilePaneItem> EntriesOf(System.Collections.IEnumerable rows)
    {
        var entries = new List<FilePaneItem>();
        var seen    = new HashSet<FilePaneItem>(ReferenceEqualityComparer.Instance);
        foreach (var row in rows)
        {
            if (row is FilePaneStack stack)
            {
                foreach (var member in stack.Members)
                    if (seen.Add(member)) entries.Add(member);
            }
            else if (row is FilePaneItem item && seen.Add(item)) entries.Add(item);
        }
        return entries;
    }

    /// <summary>Shuts a heading's rows away, or opens them; remembered while the reader stays in the place.</summary>
    public void ToggleSection(FilePaneSection section)
    {
        if (!IsArranged) return;
        _folds[section.Key] = !section.IsOpen;
        ShowArranged();
    }

    /// <summary>Opens a stack's files beneath it, or shuts them away — saying so first, so a view choosing one of them can choose the stack.</summary>
    public void ToggleStack(FilePaneStack stack)
    {
        if (!IsArranged) return;
        if (_openStacks.Remove(stack.Key)) Shutting?.Invoke(stack, stack.Members);
        else _openStacks.Add(stack.Key);
        ShowArranged();
    }

    /// <summary>
    /// Opens the heading and the stack <paramref name="row"/> is shut away under, so it is in the list to choose; false where the
    /// list is not arranged or does not hold it.
    /// </summary>
    public bool Unfold(FilePaneItem row)
    {
        if (!IsArranged) return false;
        foreach (var group in _groups)
            foreach (var held in group.Rows)
            {
                var stack = held as FilePaneStack;
                if (!ReferenceEquals(held, row) && stack?.Members.Contains(row) != true) continue;

                var opened = _groups.Count > 1 && _sections.TryGetValue(group.Key, out var section) && !section.IsOpen;
                if (opened) _folds[group.Key] = true;
                if (stack is not null && !ReferenceEquals(held, row)) opened |= _openStacks.Add(stack.Key);
                if (opened) ShowArranged();
                return true;
            }
        return false;
    }

    /// <summary>A new place: what the reader shut and opened, and the order they chose, were the last place's.</summary>
    private void ForgetArrangement()
    {
        _sortChosenHere = false;
        _folds.Clear();
        _openStacks.Clear();
        _sections.Clear();
        _stacks.Clear();
    }

    /// <summary>Changes to the place's rows made as one — a reading's batch, a sort — arrange them once, when the last is made.</summary>
    private IDisposable HoldArrangement()
    {
        _arrangementHeld++;
        return new ArrangementHold(this);
    }

    private sealed class ArrangementHold(FilePaneListing owner) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (--owner._arrangementHeld > 0 || !owner._arrangementOwed) return;
            owner._arrangementOwed = false;
            owner.Rearrange();
        }
    }

    /// <summary>Says whether the list shows the arranged rows, when that changes.</summary>
    private void AnnounceArranged()
    {
        var arranged = IsArranged;
        if (_shownArranged == arranged) return;
        _shownArranged = arranged;
        OnPropertyChanged(nameof(IsArranged));
        OnPropertyChanged(nameof(Rows));
    }

    /// <summary>
    /// Arranges the place's rows again — off the UI thread past the streaming threshold, the newest asking winning — and shows
    /// them; or, the list no longer arranged, lets the arranged rows go.
    /// </summary>
    private async void Rearrange()
    {
        AnnounceArranged();
        var generation = ++_arranging;
        if (!IsArranged)
        {
            if (Shown.Count == 0) return;
            Shown.Clear();
            foreach (var entry in Entries) entry.InStack = false;
            _groups = [];
            return;
        }

        var arrangement = _arrangement!;
        var request     = new FilePaneArrangeRequest(_location.CurrentPath, [.. Entries], NamesHere);
        IReadOnlyList<FilePaneArrangedGroup> groups;
        try
        {
            groups = request.Rows.Count > StreamThreshold
                ? await Task.Run(() => arrangement.Arrange(request))
                : arrangement.Arrange(request);
        }
        catch (Exception ex)
        {
            // An arrangement that fails is said in the log, and the place's rows are shown under no heading rather than not at all.
            _host.Note("Folder.Arrange failed", ex.Message);
            groups = [new FilePaneArrangedGroup("all", string.Empty, request.Rows)];
        }
        if (generation != _arranging || !IsArranged) return;

        _groups = KeepStacks(groups);
        ShowArranged();
    }

    /// <summary>The stacks shown before stand for the same files again, so one chosen stays chosen as the place changes.</summary>
    private List<FilePaneArrangedGroup> KeepStacks(IReadOnlyList<FilePaneArrangedGroup> groups)
    {
        var kept   = new List<FilePaneArrangedGroup>(groups.Count);
        var standing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            if (!group.Rows.Any(row => row is FilePaneStack))
            {
                kept.Add(group);
                continue;
            }
            var rows = new List<FilePaneItem>(group.Rows.Count);
            foreach (var row in group.Rows)
            {
                if (row is not FilePaneStack fresh) { rows.Add(row); continue; }
                standing.Add(fresh.Key);
                if (_stacks.TryGetValue(fresh.Key, out var held) && held.Path == fresh.Path && held.TakeOn(fresh))
                {
                    held.Members = fresh.Members;
                    rows.Add(held);
                }
                else
                {
                    _stacks[fresh.Key] = fresh;
                    rows.Add(fresh);
                }
            }
            kept.Add(group with { Rows = rows });
        }
        foreach (var key in _stacks.Keys.Where(key => !standing.Contains(key)).ToList()) _stacks.Remove(key);
        return kept;
    }

    /// <summary>Lays the arranged groups out as the list's rows: each heading (one group has none), then what is open beneath it.</summary>
    private void ShowArranged()
    {
        var rows   = new List<object>(Entries.Count + _groups.Count);
        var headed = _groups.Count > 1;
        foreach (var group in _groups)
        {
            var open = true;
            if (headed)
            {
                if (!_sections.TryGetValue(group.Key, out var section)) _sections[group.Key] = section = new FilePaneSection(group.Key);
                open = _folds.TryGetValue(group.Key, out var left) ? left : !group.StartsShut;
                section.Hold(group.Heading, group.Rows, open);
                rows.Add(section);
            }

            foreach (var row in group.Rows)
            {
                if (open) rows.Add(row);
                if (row is not FilePaneStack stack)
                {
                    row.InStack = false;
                    continue;
                }
                var stackOpen = _openStacks.Contains(stack.Key);
                stack.IsExpanded = stackOpen;
                foreach (var member in stack.Members)
                {
                    member.InStack = true;
                    if (open && stackOpen) rows.Add(member);
                }
            }
        }

        if (rows.Count > StreamThreshold) Shown.ReplaceAll(rows);
        else Shown.MatchTo(rows, row => row, ReferenceEqualityComparer.Instance, (_, _) => true);
    }
}
