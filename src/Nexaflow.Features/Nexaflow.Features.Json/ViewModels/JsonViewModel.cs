using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Json.ClientTools;
using Nexaflow.Features.Json.Models;
using Nexaflow.Features.Json.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Localization.Formatting;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Nexaflow.Features.Json.ViewModels;

/// <summary>
/// The JSON page: the document (<see cref="JsonFileModel"/>) as a flat, virtualizing list of rows — the tree opened as far as the user
/// opened it, a node's text or table drawn beneath its row, placeholders for what a windowed file has not read — with the selected
/// node's path, the view-mode toggles, the "?" search and the assistant's view of the file.
/// <para>
/// A large file is held as a window: the list is pre-filled with a placeholder for every top-level item the file is estimated to hold,
/// batches are read in through the byte-offset index (<see cref="JsonOffsetIndex"/>) as rows near the view need them, and the items
/// furthest from the view are let go once the window holds <see cref="MaxWindowSize"/>.
/// </para>
/// </summary>
internal sealed partial class JsonViewModel : ObservableObject, IPageViewModel, IContextPreview, IDisposable, ILoadsWhenUsed, IEditedPage
{
    private readonly JsonFileModel   _document;
    private readonly IShellServices _shellServices;

    // O(1) lookup from model node → its display item (loaded nodes only)
    private readonly Dictionary<JsonNodeModel, JsonTreeDisplayItem> _nodeItems = [];
    private JsonInlineContentDisplayItem? _activeInlineItem;
    private CancellationTokenSource? _loadCts;

    // ── Streaming / window state (large files only) ──────────────────────────
    // The display list is pre-populated with N_estimated virtual placeholders.
    // A sliding window of ≤ MaxWindowSize real model nodes is kept in memory.
    // RangeObservableCollection lets us add thousands of placeholders in one shot.

    private const int MaxWindowSize    = 300;   // max real depth-1 nodes in memory at once
    private const int UnloadBatchSize  = 100;   // items unloaded at a time when window is full
    private const int MaxPrePopulated  = 10_000; // cap on pre-populated virtual rows

    private int  _estimatedCount;              // estimated total depth-1 items (0 = unknown)

    // The window: the top-level items held, by their index in the file — the one account of what is loaded, from which the root's
    // children (the items with a placeholder for each stretch not read) and the list's rows are both made. An array item carries its
    // index itself; an object's entry is known by it here alone.
    private readonly SortedList<int, JsonNodeModel> _window = [];
    private readonly Dictionary<JsonNodeModel, int> _indexOf = new(ReferenceEqualityComparer.Instance);

    // The index of the file's last top-level item, once a read has reached the end of the file.
    private int? _lastInFile;

    // Where each top-level item starts on disk, as far as is known, and which reads have failed: used to seek for both forward and
    // backward loading, and never to retry an offset that could not be parsed.
    private readonly JsonOffsetIndex _offsets = new();

    private bool _loadInProgress;

    // Failure is reported once per file load: each retry would otherwise throw a fresh reader exception at the user.
    private bool _hasReportedLoadError;

    // Visible viewport range (display list indices), updated by the view as it scrolls.
    // Defaults assume ~50-row viewport so the initial load auto-fills before any scroll event.
    private int _firstVisibleDisplayIdx;
    private int _lastVisibleDisplayIdx = 50;
    private const int PreloadRows = 50;   // load this many rows past the visible bottom

    public JsonViewModel(string filePath, IVirtualFileSystem vfs,
                         JsonPathEvaluator evaluator, IShellServices shellServices)
    {
        _document      = new JsonFileModel(filePath, vfs, evaluator);
        _scanner       = new JsonTextScanner(_document.Loader);
        _shellServices = shellServices;
        _vfs           = vfs;
        FilePath       = filePath;
        FileName       = vfs.GetDisplayName(filePath);
        _document.PropertyChanged += OnDocumentChanged;
    }

    private readonly IVirtualFileSystem _vfs;

    // ── File state ───────────────────────────────────────────────────────────

    [ObservableProperty] private string         _filePath      = string.Empty;
    [ObservableProperty] private string         _fileName      = string.Empty;
    [ObservableProperty] private string         _fileSizeText  = string.Empty;
    [ObservableProperty] private bool           _isLargeFile;
    [ObservableProperty] private bool           _isLoading;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsContextReady))] private string?        _errorMessage;

    /// <summary>The document's root, or null before it is read or when it could not be.</summary>
    public JsonNodeModel? Root => _document.Root;

    /// <summary>How many nodes the tree holds.</summary>
    public int NodeCount => _document.NodeCount;

    /// <summary>Whether the document differs from the file — what shows Save and the status bar's flag.</summary>
    public bool IsModified => _document.IsModified;

    /// <summary>
    /// Whether the page has read what it tells the assistant: the document is read, or reading it failed. A page shown reads on being shown,
    /// so until then its context would call an unread document a scalar; the assistant holds a request until this is true.
    /// </summary>
    public bool IsContextReady => Root is not null || ErrorMessage is not null;

    partial void OnFilePathChanged(string value) => FileName = _vfs.GetDisplayName(value);

    /// <summary>The document's own changes, said again as the page's.</summary>
    private void OnDocumentChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(JsonFileModel.Root):       OnPropertyChanged(nameof(Root)); OnPropertyChanged(nameof(IsContextReady)); break;
            case nameof(JsonFileModel.NodeCount):  OnPropertyChanged(nameof(NodeCount)); break;
            case nameof(JsonFileModel.IsModified): OnPropertyChanged(nameof(IsModified)); break;
        }
    }

    // ── Display list ─────────────────────────────────────────────────────────

    public RangeObservableCollection<JsonDisplayItem> DisplayItems           { get; } = [];
    public ObservableCollection<JsonBreadcrumbItem>  SelectedNodeBreadcrumbs { get; } = [];

    [ObservableProperty] private JsonDisplayItem? _selectedDisplayItem;

    public JsonNodeModel? SelectedNode
        => (SelectedDisplayItem as JsonTreeDisplayItem)?.Node
        ?? (SelectedDisplayItem as JsonTableRowDisplayItem)?.Node
        ?? (SelectedDisplayItem as JsonInlineContentDisplayItem)?.Node;

    // ── The root array as a table ────────────────────────────────────────────
    // While the whole document is tabled, depth-1 rows of the root array are table rows in the display list rather than tree rows, and
    // the list from the first of them on is the table's rows (RootTable). The pre-populated placeholders and the load-on-scroll machinery
    // are unchanged, so the table scrolls and streams as the tree does.

    /// <summary>The root array's rows while the whole document is shown as a table; null otherwise.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRootTableShown))]
    private JsonTableWindow? _rootTable;

    /// <summary>The table's columns: every key the root array's loaded objects hold, in the order each first appears.</summary>
    [ObservableProperty] private IReadOnlyList<string> _tableColumns = [];

    /// <summary>Whether the whole document is shown as a table, in place of the tree.</summary>
    public bool IsRootTableShown => RootTable is not null;

    // ── View modes of the selected node ──────────────────────────────────────
    // Two-way, for toggles: a toggle pressed on switches the selected node to its mode; pressed off, it stays on — a node is always
    // drawn some way — so the state is said again and the toggle follows it.

    public bool IsTreeModeActive
    {
        get => RootTable is null && (_activeInlineItem?.Node != SelectedNode || SelectedNode is null);
        set => ChooseMode(value, NodeViewMode.Tree);
    }

    public bool IsTextModeActive
    {
        get => _activeInlineItem?.Node == SelectedNode && _activeInlineItem?.ViewMode == NodeViewMode.Text;
        set => ChooseMode(value, NodeViewMode.Text);
    }

    public bool IsTableModeActive
    {
        get => RootTable is not null && SelectedNode == Root
            || (_activeInlineItem?.Node == SelectedNode && _activeInlineItem?.ViewMode == NodeViewMode.Table);
        set => ChooseMode(value, NodeViewMode.Table);
    }

    public bool IsTableModeAvailable => JsonTable.CanTable(SelectedNode);

    private void ChooseMode(bool on, NodeViewMode mode)
    {
        if (on) SetViewMode(mode);
        else    RaiseViewModeProperties();
    }

    /// <summary>True when there are still unloaded depth-1 positions in the display list.</summary>
    public bool HasVirtualItems
        => DisplayItems.OfType<JsonVirtualDisplayItem>().Any();

    /// <summary>
    /// The background estimate-and-pre-populate <see cref="LoadAsync"/> starts for a large file, which
    /// fills <see cref="DisplayItems"/> with the placeholders <see cref="HasVirtualItems"/> reports on.
    /// It completes after <c>LoadAsync</c> returns, by design — the first screen should not wait for it.
    /// <para>
    /// Exposed so a caller that reads the display list straight after loading can await the fill rather
    /// than race it. In the app that never arises: both run on the UI thread, so they are already
    /// serialised. Off it — a test — the continuation lands on the thread pool and an
    /// unawaited read can catch the collection mid-mutation.
    /// </para>
    /// </summary>
    internal Task Prepopulation { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// The read of a batch of top-level items in flight, or a completed task when none is. Kept, not dropped, so a caller that must
    /// know the file is let go of — a page closed and its file then deleted or written — can wait for it: a read runs on the load's
    /// token, so closing the page cancels it, but it still lets go of the file a moment after <see cref="Dispose"/> returns.
    /// </summary>
    internal Task VirtualRead { get; private set; } = Task.CompletedTask;

    /// <summary>Closed for good: no read of the file starts any more, not even one already asked of the UI thread.</summary>
    private bool _disposed;

    /// <summary>Asks the view to bring a row into sight — the one just selected, or a node's text or table just opened.</summary>
    public event EventHandler<JsonDisplayItem>? ScrollToItemRequested;

    partial void OnSelectedDisplayItemChanged(JsonDisplayItem? value)
    {
        OnPropertyChanged(nameof(SelectedNode));
        RaiseViewModeProperties();
        OnPropertyChanged(nameof(IsTableModeAvailable));
        RebuildBreadcrumbs(SelectedNode);
        MoveSelectedUpCommand.NotifyCanExecuteChanged();
        MoveSelectedDownCommand.NotifyCanExecuteChanged();

        // A placeholder picked is read in, wherever the view is.
        if (value is JsonVirtualDisplayItem { RootChildIndex: >= 0 } placeholder && !_loadInProgress)
            _ = StartVirtualRead(placeholder.RootChildIndex);
    }

    // ── Load ─────────────────────────────────────────────────────────────────

    private Task? _firstRead;

    /// <inheritdoc/>
    public Task EnsureLoadedAsync() => _firstRead ??= LoadAsync(CancellationToken.None);

    public async Task LoadAsync(CancellationToken ct)
    {
        if (string.IsNullOrEmpty(FilePath)) return;

        _loadCts?.Cancel();
        _loadCts = CancellationTokenSource.CreateLinkedTokenSource(ct);

        IsLoading    = true;
        ErrorMessage = null;
        LeaveRootTable();
        _nodeItems.Clear();
        _activeInlineItem = null;
        DisplayItems.Clear();
        _offsets.Clear();
        ForgetWindow();
        _hasReportedLoadError = false;
        _estimatedCount  = 0;

        try
        {
            var result = await _document.LoadAsync(FilePath, _loadCts.Token);
            if (result.ErrorMessage is not null)
            {
                ErrorMessage = result.ErrorMessage;
                return;
            }

            IsLargeFile  = result.IsLargeFile;
            FileSizeText = SizeFormatter.FormatBytes(result.FileSizeBytes);

            if (Root is not null)
            {
                // Anchor index 0 → byte position of item 0's first byte. Without this,
                // a backward load to the top would call LoadVirtualChunkAsync with
                // offset 0 (before BOM / opening bracket) → guaranteed parse failure.
                if (result.IsLargeFile && result.RootContentOffset > 0)
                    _offsets.Record(0, result.RootContentOffset);

                TakeFrontIntoWindow(Root);
                var rootItem = MakeTreeRow(Root, depth: 0);
                DisplayItems.Add(rootItem);
                ExpandNode(Root, rootItem);
            }

            if (result.IsLargeFile)
            {

                // Estimate and pre-populate in background so initial render isn't blocked. Deliberately
                // not awaited — but kept, not dropped, so a caller that needs the placeholder list
                // settled can wait for it instead of guessing (see Prepopulation).
                Prepopulation = EstimateAndPrepopulateAsync(_loadCts.Token);
            }
        }
        catch (OperationCanceledException) { }
        finally { IsLoading = false; }
    }

    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        var path = pageParams.GetValueOrDefault("path") ?? string.Empty;
        if (path == FilePath) return;
        FilePath = path;
        _ = LoadAsync(CancellationToken.None);
    }

    // After initial load, estimate the total item count from the first+last objects,
    // then pre-populate the display list with virtual placeholders up to that count.
    // This gives the scrollbar the correct size without loading the whole file.
    private async Task EstimateAndPrepopulateAsync(CancellationToken ct)
    {
        try
        {
            var isArray  = Root is JsonArrayNodeModel;
            var estimate = await _document.Loader.EstimateAsync(FilePath, _document.FileSize, isArray, ct);
            if (estimate is null || ct.IsCancellationRequested) return;

            _offsets.AverageItemBytes = estimate.AvgItemBytes;
            _estimatedCount           = estimate.EstimatedCount;

            // How many depth-1 display items are already in the list?
            var alreadyInDisplay = CountDepth1InDisplay();

            // How many more virtual placeholders should we add?
            var target  = Math.Min(_estimatedCount, MaxPrePopulated);
            var toAdd   = target - alreadyInDisplay;
            if (toAdd <= 0) return;

            // Find the display index after the last depth-1 item
            var insertAt = FindInsertIndexAfterLastDepth1();

            var placeholders = Enumerable.Range(alreadyInDisplay, toAdd)
                .Select(idx => (JsonDisplayItem)new JsonVirtualDisplayItem
                {
                    Depth          = 1,
                    RootChildIndex = idx,
                });

            // Rebuild the tail in one go (AddRange notifies once), so thousands of placeholders arrive as one change.
            var tail = DisplayItems.Skip(insertAt).ToList();
            while (DisplayItems.Count > insertAt)
                DisplayItems.RemoveAt(DisplayItems.Count - 1);

            DisplayItems.AddRange(placeholders);
            DisplayItems.AddRange(tail);

            OnPropertyChanged(nameof(HasVirtualItems));

            // Kick off loading so the initial viewport fills without a scroll
            ScheduleNextLoadIfNeeded();
        }
        catch (OperationCanceledException) { }
        catch { /* best-effort */ }
    }

    // ── The window ────────────────────────────────────────────────────────────

    /// <summary>
    /// The root's children as read: every real one held at its place in the file, and — where the loader left a placeholder for the
    /// rest — where the next batch starts. Without one, the whole file is held, and its last item is known.
    /// </summary>
    private void TakeFrontIntoWindow(JsonNodeModel root)
    {
        if (JsonFileModel.ChildrenOf(root) is not { } children) return;

        var index = 0;
        VirtualJsonNodeModel? rest = null;
        foreach (var child in children)
        {
            if (child is VirtualJsonNodeModel sentinel) { rest ??= sentinel; continue; }
            Hold(child, index++);
        }

        if (rest is not null) _offsets.Record(index, rest.ByteOffset);
        else                  _lastInFile = index - 1;
    }

    private void Hold(JsonNodeModel node, int index)
    {
        _window[index] = node;
        _indexOf[node] = index;
    }

    private void LetGo(JsonNodeModel node)
    {
        if (!_indexOf.Remove(node, out var index)) return;
        _window.Remove(index);
    }

    private void ForgetWindow()
    {
        _window.Clear();
        _indexOf.Clear();
        _lastInFile = null;
    }

    /// <summary>Whether everything from top-level item <paramref name="next"/> on has been read — it is past the file's last.</summary>
    private bool IsPastTheEnd(int next) => _lastInFile is { } last && next > last;

    /// <summary>
    /// Makes the root's children the window again: the items held, in file order, with a placeholder standing in each stretch not read
    /// — before them, between them and after them. The placeholders are what refuse a save or a re-indent of a half-read file, and
    /// what an assistant reading the document is told is missing; each says where reading would reach it.
    /// </summary>
    private void Rewindow()
    {
        if (!IsLargeFile || JsonFileModel.ChildrenOf(Root) is not { } children) return;

        var holding = new List<JsonNodeModel>(_window.Count + 2);
        var next = 0;
        foreach (var (index, node) in _window)
        {
            if (index > next) holding.Add(Unread(from: next, upTo: index));
            holding.Add(node);
            next = index + 1;
        }
        if (!IsPastTheEnd(next)) holding.Add(Unread(from: next, upTo: null));

        children.Clear();
        foreach (var node in holding) children.Add(node);
    }

    /// <summary>A placeholder for the unread items from <paramref name="from"/> (up to <paramref name="upTo"/>, or the end), read from the nearest known place.</summary>
    private VirtualJsonNodeModel Unread(int from, int? upTo)
    {
        var (index, offset) = _offsets.Nearest(from);
        return new VirtualJsonNodeModel
        {
            Parent             = Root,
            Index              = index,
            ByteOffset         = offset,
            EndOffset          = _document.FileSize,
            EstimatedItemCount = upTo is { } end ? end - from : 0,
        };
    }

    /// <summary>
    /// The root's rows, laid out again from the window: each top-level item held as its row, a placeholder for each one not, as far as
    /// the file is estimated to reach, and one more past the last row while the file goes on. One change to the list, not one per row.
    /// </summary>
    private void ExpandRoot(JsonTreeDisplayItem rootItem)
    {
        rootItem.IsExpanded = true;
        var at = DisplayItems.IndexOf(rootItem);
        if (at < 0) return;

        // The rows going first, so the ones made for the same nodes below are the ones known by them.
        foreach (var gone in DisplayItems.Skip(at + 1))
            if (gone.Node is not null && !ReferenceEquals(gone.Node, Root)) _nodeItems.Remove(gone.Node);

        var reach = Math.Max(_window.Count > 0 ? _window.Keys[^1] + 1 : 0, Math.Min(_estimatedCount, MaxPrePopulated));
        var rows  = new List<JsonDisplayItem>(reach + 1);
        for (var index = 0; index < reach; index++)
            rows.Add(_window.TryGetValue(index, out var node) ? MakeRow(node, 1) : Placeholder(index));
        if (!IsPastTheEnd(reach)) rows.Add(Placeholder(reach));

        var above = DisplayItems.Take(at + 1).ToList();
        DisplayItems.ReplaceAll(above.Concat(rows));
        OnPropertyChanged(nameof(HasVirtualItems));
    }

    private static JsonVirtualDisplayItem Placeholder(int index) => new() { Depth = 1, RootChildIndex = index };

    /// <summary>While the file goes on past the last top-level row, a placeholder after it — so there is always somewhere to scroll to.</summary>
    private void EnsureRowPastTheEnd()
    {
        var after = FindInsertIndexAfterLastDepth1();
        if (after <= 0 || DisplayItems[after - 1] is JsonVirtualDisplayItem || _window.Count == 0) return;

        var next = _window.Keys[^1] + 1;
        if (!IsPastTheEnd(next)) DisplayItems.Insert(after, Placeholder(next));
    }

    // ── Virtual node loading ──────────────────────────────────────────────────

    /// <summary>
    /// Records the currently visible display-list index range.  Called by the view
    /// as it scrolls so the VM knows where the user is.
    /// </summary>
    internal void SetVisibleRange(int firstDisplayIdx, int lastDisplayIdx)
    {
        _firstVisibleDisplayIdx = firstDisplayIdx;
        _lastVisibleDisplayIdx  = lastDisplayIdx;
    }

    /// <summary>
    /// The rows of the root table in view, by their place in the table: where that puts the view in the display list, and the batches
    /// near it read in.
    /// </summary>
    internal void ShowTableRows(int firstRow, int lastRow)
    {
        if (RootTable is not { } table) return;
        SetVisibleRange(firstRow + table.FirstRow, lastRow + table.FirstRow);
        TriggerVirtualLoads();
    }

    /// <summary>
    /// Loads the next batch IF there's a virtual placeholder in or near the visible
    /// viewport. Viewport-aware: picks the closest placeholder to the viewport (so
    /// scrolling up loads upward, scrolling down loads downward), and never retries
    /// known-failed offsets.
    /// </summary>
    internal void TriggerVirtualLoads()
    {
        if (_loadInProgress || _disposed) return;
        // Gate by viewport so chain-loads stop once the visible band is satisfied —
        // otherwise we'd happily load all 10k placeholders into memory.
        if (!HasVirtualItemsInPreloadRange()) return;

        if (FindNextLoadTarget() is { } target)
            _ = StartVirtualRead(target.RootChildIndex);
    }

    /// <summary>
    /// Find the JsonVirtualDisplayItem closest to the viewport that hasn't already
    /// failed to load. Bounded to the viewport+preload band: if every virtual in
    /// the band is unloadable (all map to failed offsets), we return null instead
    /// of sweeping to far-off placeholders — that would trigger wrong-direction
    /// loads and cascade failures.
    /// </summary>
    private JsonVirtualDisplayItem? FindNextLoadTarget()
    {
        if (DisplayItems.Count == 0) return null;

        var start = Math.Max(0, _firstVisibleDisplayIdx - PreloadRows);
        var end   = Math.Min(DisplayItems.Count - 1, _lastVisibleDisplayIdx + PreloadRows);
        if (start > end) return null;

        var anchor = Math.Clamp(
            (_firstVisibleDisplayIdx + _lastVisibleDisplayIdx) / 2, start, end);

        var maxRadius = Math.Max(anchor - start, end - anchor);
        for (var r = 0; r <= maxRadius; r++)
        {
            var down = anchor + r;
            if (down <= end && IsLoadableVirtual(DisplayItems[down]))
                return (JsonVirtualDisplayItem)DisplayItems[down];

            var up = anchor - r;
            if (r > 0 && up >= start && IsLoadableVirtual(DisplayItems[up]))
                return (JsonVirtualDisplayItem)DisplayItems[up];
        }
        return null;
    }

    private bool IsLoadableVirtual(JsonDisplayItem item)
    {
        if (item is not JsonVirtualDisplayItem { RootChildIndex: >= 0 } placeholder) return false;

        // Loadable unless the read it resolves to has already failed.
        var (_, offset) = _offsets.Nearest(placeholder.RootChildIndex);
        return !_offsets.HasFailed(offset);
    }

    private bool HasVirtualItemsInPreloadRange()
    {
        // Scan from the top of the visible area down to (lastVisible + PreloadRows).
        var start = Math.Max(0, _firstVisibleDisplayIdx);
        var end   = Math.Min(DisplayItems.Count - 1, _lastVisibleDisplayIdx + PreloadRows);
        for (var i = start; i <= end; i++)
        {
            if (DisplayItems[i] is JsonVirtualDisplayItem) return true;
        }
        return false;
    }

    // Defer to the UI thread so the load chain unwinds the current call stack instead of recursing.
    private void ScheduleNextLoadIfNeeded()
        => _ = _shellServices.RunOnUiAsync(TriggerVirtualLoads);

    /// <summary>Reads the batch that holds top-level item <paramref name="requestedIndex"/> on the current load's token, so a reload or
    /// closing the page cancels it, and keeps the read as <see cref="VirtualRead"/>. A closed page reads nothing.</summary>
    private Task StartVirtualRead(int requestedIndex)
    {
        if (_disposed) return Task.CompletedTask;
        return VirtualRead = LoadFromIndexAsync(requestedIndex, _loadCts?.Token ?? CancellationToken.None);
    }

    // Reads the batch that holds top-level item requestedIndex, from the nearest place in the file known to start an item — off the UI
    // thread — and takes it in on the UI thread (TakeIn): the rows it changes are the list the view is reading, and the next read waits
    // until this one has been taken in.
    private async Task LoadFromIndexAsync(int requestedIndex, CancellationToken ct)
    {
        _loadInProgress = true;

        // The index that goes with the offset read from, not the one asked for: Nearest gives the start of an item at or before
        // requestedIndex, and the batch read from there starts at that item, so that is where it is taken in.
        var (actualIdx, offset) = _offsets.Nearest(requestedIndex);
        if (_offsets.HasFailed(offset))
        {
            _loadInProgress = false;
            return;
        }

        List<(string? key, JsonNode? node)>? batch = null;
        long nextOffset = 0;
        Exception? failed = null;
        try
        {
            (batch, nextOffset) = await _document.Loader.LoadVirtualChunkAsync(FilePath, offset, _document.FileSize, Root is JsonArrayNodeModel, ct)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // A read called off is not a place in the file that cannot be read: it is not marked failed.
        }
        catch (Exception ex)
        {
            failed = ex;
        }

        await _shellServices.RunOnUiAsync(() => TakeIn(actualIdx, offset, batch, nextOffset, failed, ct));
    }

    /// <summary>
    /// What a read brought, taken in on the UI thread: the batch held and its rows put in their places, or the place it was read from
    /// marked as one that cannot be read; then the next read, if the view still wants one. Nothing, where the read was called off — the
    /// page closed, or a reload replaced the tree it belonged to.
    /// </summary>
    private void TakeIn(int startIndex, long offset, List<(string? key, JsonNode? node)>? batch, long nextOffset, Exception? failed, CancellationToken ct)
    {
        _loadInProgress = false;
        if (ct.IsCancellationRequested || _disposed) return;

        if (failed is not null)
        {
            RecordFailure(offset, failed);
            return;
        }
        if (batch is not { Count: > 0 })
        {
            RecordFailure(offset);
            return;
        }

        try
        {
            AbsorbBatch(startIndex, batch, nextOffset);
        }
        catch (Exception ex)
        {
            RecordFailure(offset, ex);
            return;
        }
        ScheduleNextLoadIfNeeded();
    }

    private void RecordFailure(long offset, Exception? ex = null)
    {
        _offsets.MarkFailed(offset);
        if (_hasReportedLoadError) return;
        _hasReportedLoadError = true;
        _shellServices.ShowError(ex is null
            ? Str.Format("Json.Load.PartFailedFormat", FileName, offset)
            : Str.Format("Json.Load.PartFailedDetailFormat", FileName, offset, ex.GetType().Name, ex.Message));
    }

    /// <summary>
    /// A batch read from top-level item <paramref name="startIndex"/> on, taken into the window: each item not already held is held at
    /// its place, the root's children are made again around it, and its row takes its placeholder's place in the list — found by index,
    /// so a batch read far from the rest lands where it belongs.
    /// </summary>
    private void AbsorbBatch(int startIndex, List<(string? key, JsonNode? node)> batch, long nextOffset)
    {
        if (Root is not { } root) return;

        // A placeholder picked — End leaves the last one picked — stays picked as the item it stood for, once that arrives.
        var waiting = SelectedDisplayItem is JsonVirtualDisplayItem { RootChildIndex: >= 0 } picked ? picked.RootChildIndex : -1;

        var arrived = new List<(int Index, JsonNodeModel Node)>(batch.Count);
        var nodes   = BuildBatchNodes(batch, root, startIndex);
        for (var k = 0; k < nodes.Count; k++)
        {
            var index = startIndex + k;
            if (_window.ContainsKey(index)) continue;
            Hold(nodes[k], index);
            arrived.Add((index, nodes[k]));
        }

        _offsets.Record(startIndex + batch.Count, nextOffset);
        if (nextOffset >= _document.FileSize - 10) _lastInFile = startIndex + batch.Count - 1;
        Rewindow();

        foreach (var (index, node) in arrived)
        {
            RemovePrePopPlaceholders(index, index + 1);
            InsertNodeItem(FindInsertIndexForBatch(index), node, 1);
        }
        EnsureRowPastTheEnd();
        if (waiting >= 0 && arrived.Any(a => a.Index == waiting) && Depth1ItemAt(waiting) is { } row) SelectedDisplayItem = row;

        OnPropertyChanged(nameof(HasVirtualItems));
        MaybeUnloadAbove();
    }
    // ── Window helpers ────────────────────────────────────────────────────────

    private static List<JsonNodeModel> BuildBatchNodes(
        List<(string? key, JsonNode? node)> batch,
        JsonNodeModel parent, int startIndex)
    {
        var isArray = parent is JsonArrayNodeModel;
        return batch.Select((b, i) =>
        {
            var nc = 0;
            return JsonFileLoader.BuildModelFromJsonNode(
                b.node, parent, b.key,
                isArray ? startIndex + i : (int?)null,
                ref nc);
        }).ToList();
    }

    /// <summary>
    /// Past <see cref="MaxWindowSize"/> held, the items furthest from the view are let go — from the end of the window the view is
    /// further from, so scrolling back does not throw away what was just read — each row back to a placeholder, so the list keeps its
    /// length and the view stays where it is.
    /// </summary>
    private void MaybeUnloadAbove()
    {
        if (_window.Count <= MaxWindowSize) return;

        var viewportIdx = GetViewportRootChildIndex();
        var first       = _window.Keys[0];
        var last        = _window.Keys[^1];
        var fromFront   = viewportIdx < 0 || viewportIdx - first >= last - viewportIdx;

        var going = (fromFront ? _window.Take(UnloadBatchSize) : _window.Reverse().Take(UnloadBatchSize)).ToList();
        foreach (var (index, node) in going)
        {
            ReplaceWithPlaceholder(node, index);
            LetGo(node);
        }
        Rewindow();
    }

    /// <summary>Find the root-child index of the first loaded depth-1 item in the viewport.</summary>
    private int GetViewportRootChildIndex()
    {
        var start = Math.Max(0, _firstVisibleDisplayIdx);
        var end   = Math.Min(DisplayItems.Count - 1, _lastVisibleDisplayIdx);
        for (var i = start; i <= end; i++)
        {
            var item = DisplayItems[i];
            if (item.Depth != 1) continue;
            if (item is JsonVirtualDisplayItem { RootChildIndex: >= 0 } placeholder) return placeholder.RootChildIndex;
            if (item is JsonTreeDisplayItem or JsonTableRowDisplayItem && GetRootChildIndex(item.Node) is >= 0 and var index) return index;
        }
        return -1;
    }

    /// <summary>The depth-1 row standing for <paramref name="child"/> — its tree row, or its table row while the root is tabled.</summary>
    private JsonDisplayItem? Depth1RowOf(JsonNodeModel child)
    {
        if (_nodeItems.TryGetValue(child, out var treeItem)) return treeItem;
        if (RootTable is null) return null;
        foreach (var item in DisplayItems)
            if (item is JsonTableRowDisplayItem row && row.Node == child) return row;
        return null;
    }

    /// <summary>Puts a placeholder in place of <paramref name="child"/>'s depth-1 row, its opened subtree closed first.</summary>
    private void ReplaceWithPlaceholder(JsonNodeModel child, int rootChildIndex)
    {
        if (_nodeItems.TryGetValue(child, out var treeItem) && treeItem.IsExpanded)
            CollapseNode(child, treeItem);

        if (Depth1RowOf(child) is not { } row) return;
        var dispIdx = DisplayItems.IndexOf(row);
        if (dispIdx >= 0) DisplayItems[dispIdx] = Placeholder(rootChildIndex);
        _nodeItems.Remove(child);
    }
    // ── Display list position helpers ─────────────────────────────────────────

    private int CountDepth1InDisplay()
        => DisplayItems.Count(i => i.Depth == 1);

    private int FindInsertIndexAfterLastDepth1()
    {
        for (var i = DisplayItems.Count - 1; i >= 0; i--)
            if (DisplayItems[i].Depth == 1) return i + 1;
        return DisplayItems.Count;
    }

    private void RemovePrePopPlaceholders(int fromRootChildIdx, int toRootChildIdxExclusive)
    {
        for (var i = DisplayItems.Count - 1; i >= 0; i--)
        {
            if (DisplayItems[i] is JsonVirtualDisplayItem vdi
                && vdi.RootChildIndex >= fromRootChildIdx
                && vdi.RootChildIndex < toRootChildIdxExclusive)
            {
                DisplayItems.RemoveAt(i);
            }
        }
    }

    private int FindInsertIndexForBatch(int rootChildIndex)
    {
        // Find the display index just before root child rootChildIndex
        for (var i = 0; i < DisplayItems.Count; i++)
        {
            var item = DisplayItems[i];
            if (item.Depth != 1) continue;

            int itemRootIdx = item switch
            {
                JsonTreeDisplayItem     tdi => GetRootChildIndex(tdi.Node),
                JsonTableRowDisplayItem trd => GetRootChildIndex(trd.Node),
                JsonVirtualDisplayItem  vdi when vdi.RootChildIndex >= 0 => vdi.RootChildIndex,
                _ => -1,
            };

            if (itemRootIdx >= rootChildIndex) return i;
        }
        return FindInsertIndexAfterLastDepth1();
    }

    /// <summary>A top-level item's place in the file, while the window holds it; -1 otherwise.</summary>
    private int GetRootChildIndex(JsonNodeModel node) => _indexOf.TryGetValue(node, out var index) ? index : -1;

    // ── Display list management ───────────────────────────────────────────────

    private int InsertNodeItem(int insertAt, JsonNodeModel node, int depth)
    {
        DisplayItems.Insert(insertAt, MakeRow(node, depth));
        return insertAt + 1;
    }

    /// <summary>A node's row: a table row for a top-level item while the root is tabled, a tree row otherwise.</summary>
    private JsonDisplayItem MakeRow(JsonNodeModel node, int depth)
        => RootTable is not null && depth == 1 && node.Parent == Root ? BuildTableRow(node) : MakeTreeRow(node, depth);

    /// <summary>A node's row in the tree, known by its node from then on.</summary>
    private JsonTreeDisplayItem MakeTreeRow(JsonNodeModel node, int depth)
    {
        var item = new JsonTreeDisplayItem
        {
            Node        = node,
            Depth       = depth,
            HasChildren = JsonFileModel.HasChildren(node),
            IsExpanded  = false,
            KeyLabel    = BuildKeyLabel(node),
            TypeLabel   = BuildTypeLabel(node),
            IsValue     = node is JsonValueNodeModel,
            ValueKind   = (node as JsonValueNodeModel)?.ValueKind ?? JsonValueKind.Undefined,
        };
        _nodeItems[node] = item;
        return item;
    }

    [RelayCommand]
    private void ToggleExpand(JsonNodeModel node)
    {
        if (!_nodeItems.TryGetValue(node, out var item)) return;
        if (item.IsExpanded) CollapseNode(node, item);
        else                 ExpandNode(node, item);
    }

    private void ExpandNode(JsonNodeModel node, JsonTreeDisplayItem? item = null)
    {
        item ??= _nodeItems.GetValueOrDefault(node);
        if (item is null || item.IsExpanded) return;

        // A windowed file's root is laid out from the window: what it holds, and a placeholder for each item it does not.
        if (IsLargeFile && node == Root) { ExpandRoot(item); return; }

        item.IsExpanded = true;
        var insertAt = DisplayItems.IndexOf(item) + 1;
        foreach (var child in JsonFileModel.ChildrenOf(node) ?? [])
            insertAt = InsertNodeItem(insertAt, child, item.Depth + 1);
    }

    /// <summary>Closes a node's row: everything beneath it at a greater depth leaves the list.</summary>
    private void CollapseNode(JsonNodeModel node, JsonTreeDisplayItem? item = null)
    {
        item ??= _nodeItems.GetValueOrDefault(node);
        if (item is null || !item.IsExpanded) return;
        item.IsExpanded = false;
        var startIdx = DisplayItems.IndexOf(item) + 1;
        while (startIdx < DisplayItems.Count && DisplayItems[startIdx].Depth > item.Depth)
        {
            var removed = DisplayItems[startIdx];
            DisplayItems.RemoveAt(startIdx);
            if (removed.Node is not null) _nodeItems.Remove(removed.Node);
        }
    }

    private void ExpandAncestorsOf(JsonNodeModel node)
    {
        var ancestors = new List<JsonNodeModel>();
        var current   = node.Parent;
        while (current is not null) { ancestors.Add(current); current = current.Parent; }
        ancestors.Reverse();
        foreach (var a in ancestors) ExpandNode(a);
    }

    // ── The keyboard on the tree ─────────────────────────────────────────────

    /// <summary>Right: opens the selected row; on a row already open, goes to its first child.</summary>
    [RelayCommand]
    private void ExpandSelected()
    {
        if (SelectedDisplayItem is not JsonTreeDisplayItem { HasChildren: true } item) return;
        if (!item.IsExpanded) { ExpandNode(item.Node, item); return; }

        var at = DisplayItems.IndexOf(item) + 1;
        if (at < DisplayItems.Count && DisplayItems[at] is JsonTreeDisplayItem child && child.Depth > item.Depth)
            Select(child);
    }

    /// <summary>Left: closes the selected row; on a row already closed, goes to its parent.</summary>
    [RelayCommand]
    private void CollapseSelected()
    {
        if (SelectedDisplayItem is not JsonTreeDisplayItem item) return;
        if (item.IsExpanded) { CollapseNode(item.Node, item); return; }
        if (item.Node.Parent is { } parent && _nodeItems.TryGetValue(parent, out var parentItem))
            Select(parentItem);
    }

    /// <summary>Alt+Up: the selected node changes places with the sibling before it.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveSelectedUp))]
    private void MoveSelectedUp() => MoveSelected(-1);

    /// <summary>Alt+Down: the selected node changes places with the sibling after it.</summary>
    [RelayCommand(CanExecute = nameof(CanMoveSelectedDown))]
    private void MoveSelectedDown() => MoveSelected(+1);

    private bool CanMoveSelectedUp()   => SiblingOfSelected(-1) is not null;
    private bool CanMoveSelectedDown() => SiblingOfSelected(+1) is not null;

    private JsonNodeModel? SiblingOfSelected(int step)
    {
        if (SelectedDisplayItem is not JsonTreeDisplayItem { Node: { Parent: { } parent } node }) return null;
        if (JsonFileModel.ChildrenOf(parent) is not { } siblings || siblings.Any(s => s is VirtualJsonNodeModel)) return null;
        var at = siblings.IndexOf(node) + step;
        return at >= 0 && at < siblings.Count && siblings[at] is not VirtualJsonNodeModel ? siblings[at] : null;
    }

    private void MoveSelected(int step)
    {
        if (SelectedNode is not { } node || SiblingOfSelected(step) is not { } sibling) return;
        MoveNode(node, sibling, insertBefore: step < 0);
    }

    // ── View mode commands ────────────────────────────────────────────────────

    [RelayCommand] private void SetTreeMode()  => SetViewMode(NodeViewMode.Tree);
    [RelayCommand] private void SetTextMode()  => SetViewMode(NodeViewMode.Text);
    [RelayCommand] private void SetTableMode() => SetViewMode(NodeViewMode.Table);

    private void SetViewMode(NodeViewMode mode)
    {
        var node = SelectedNode;
        if (node is null) { RaiseViewModeProperties(); return; }

        if (mode == NodeViewMode.Table && !JsonTable.CanTable(node)) { RaiseViewModeProperties(); return; }

        // If we're in root table mode and the user is switching the root's mode,
        // exit table mode first (restores tree rows for depth 1).
        if (RootTable is not null && (node == Root || mode != NodeViewMode.Table))
            ExitRootTableMode();

        if (_activeInlineItem is not null)
        {
            DisplayItems.Remove(_activeInlineItem);
            _activeInlineItem = null;
        }

        if (mode == NodeViewMode.Tree)
        {
            // Opened afresh, so a node already open is not listed twice.
            if (_nodeItems.TryGetValue(node, out var treeItem))
            {
                CollapseNode(node, treeItem);
                ExpandNode(node, treeItem);
            }
            RaiseViewModeProperties();
            return;
        }

        // The root array tabled → its rows are the table's, in the display list, so scrolling and load-on-scroll behave as the tree's.
        if (mode == NodeViewMode.Table && node == Root && node is JsonArrayNodeModel rootArr)
        {
            EnterRootTableMode(rootArr);
            RaiseViewModeProperties();
            return;
        }

        if (_nodeItems.TryGetValue(node, out var nodeItem)) CollapseNode(node, nodeItem);

        var depth = nodeItem?.Depth ?? 0;
        _activeInlineItem = mode == NodeViewMode.Text
            ? new JsonInlineTextDisplayItem { Node = node, Depth = depth, RawJson = JsonNodeSerializer.Serialize(node) }
            : new JsonInlineTableDisplayItem(JsonTable.Of((JsonArrayNodeModel)node)!) { Node = node, Depth = depth };

        if (nodeItem is not null)
            DisplayItems.Insert(DisplayItems.IndexOf(nodeItem) + 1, _activeInlineItem);

        RaiseViewModeProperties();

        // Scroll the inline view into the viewport (otherwise it lands just below
        // the selected row and is easy to miss when near the bottom of the list).
        ScrollToItemRequested?.Invoke(this, _activeInlineItem);
    }

    // ── Root table mode helpers ──────────────────────────────────────────────

    private void EnterRootTableMode(JsonArrayNodeModel rootArr)
    {
        // Columns from the currently loaded object children (first-appearance order).
        var columns = JsonTable.ColumnsOf(rootArr.Children);
        if (columns.Count == 0) return;

        var rootIdx = _nodeItems.TryGetValue(rootArr, out var rootItem)
            ? DisplayItems.IndexOf(rootItem)
            : -1;
        if (rootIdx < 0) return;

        TableColumns = columns;

        // Remove any items deeper than depth 1 (opened subtrees) and replace depth-1 tree rows with table rows.
        for (var i = DisplayItems.Count - 1; i > rootIdx; i--)
        {
            var item = DisplayItems[i];
            if (item.Depth > 1)
            {
                if (item.Node is not null) _nodeItems.Remove(item.Node);
                DisplayItems.RemoveAt(i);
            }
            else if (item is JsonTreeDisplayItem tdi && tdi.Depth == 1)
            {
                _nodeItems.Remove(tdi.Node);
                DisplayItems[i] = BuildTableRow(tdi.Node);
            }
        }

        // The rows from the root's own on are the table's; set last, so it starts from the list as it now stands.
        RootTable = new JsonTableWindow(DisplayItems, rootIdx + 1);
    }

    private void ExitRootTableMode()
    {
        LeaveRootTable();

        var rootIdx = Root is not null && _nodeItems.TryGetValue(Root, out var rootItem)
            ? DisplayItems.IndexOf(rootItem)
            : -1;
        if (rootIdx < 0) return;

        // Strip every table row from depth 1.
        for (var i = DisplayItems.Count - 1; i > rootIdx; i--)
            if (DisplayItems[i] is JsonTableRowDisplayItem)
                DisplayItems.RemoveAt(i);

        // Reset the root's IsExpanded so ExpandNode rebuilds depth-1 from the
        // model (which still holds the loaded children + virtual sentinels).
        if (Root is not null && _nodeItems.TryGetValue(Root, out var ri))
        {
            ri.IsExpanded = false;
            ExpandNode(Root, ri);
        }
    }

    /// <summary>The table lets go of the display list and its columns; the rows themselves are left for the caller.</summary>
    private void LeaveRootTable()
    {
        RootTable?.Dispose();
        RootTable    = null;
        TableColumns = [];
    }

    private JsonTableRowDisplayItem BuildTableRow(JsonNodeModel node) => new()
    {
        Node  = node,
        Depth = 1,
        Cells = JsonTable.CellsOf(node, TableColumns),
    };

    private void RaiseViewModeProperties()
    {
        OnPropertyChanged(nameof(IsTreeModeActive));
        OnPropertyChanged(nameof(IsTextModeActive));
        OnPropertyChanged(nameof(IsTableModeActive));
    }

    // ── Save & Format ─────────────────────────────────────────────────────────

    [RelayCommand]
    private async Task SaveAsync()
    {
        try
        {
            if (await _document.SaveAsync() == JsonSaveResult.PartlyLoaded)
                _shellServices.ShowError(Str.Get("Json.Save.UnloadedSections"));
        }
        catch (Exception ex) { _shellServices.ShowError(Str.Format("Json.Save.FailedFormat", ex.Message)); }
    }

    [RelayCommand]
    private void FormatJson()
    {
        if (Root is null) return;
        if (_document.HasUnloadedSections) { _shellServices.ShowError(Str.Get("Json.Format.UnloadedSections")); return; }
        if (!_document.Reformat()) return;

        RebuildDisplayList();
        if (Root is not null) ExpandNode(Root);
    }

    // ── Commit the raw JSON written in Text mode ──────────────────────────────

    /// <summary>The text written in a node's editor, taken into the document — where it is JSON of the same kind; otherwise left as is.</summary>
    internal void CommitRawJson(JsonNodeModel node, string rawText)
    {
        if (_document.CommitRawJson(node, rawText) && node == Root) RetakeWindow();
    }

    /// <summary>A wholly read root's children changed places or were replaced: the window holds them at their new places.</summary>
    private void RetakeWindow()
    {
        if (Root is null || _document.HasUnloadedSections) return;
        ForgetWindow();
        TakeFrontIntoWindow(Root);
    }

    // ── Reorder ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Moves <paramref name="dragged"/> beside its sibling <paramref name="dropTarget"/> — a drop, or Alt+Up / Alt+Down — and keeps it
    /// selected where it lands. Only among siblings.
    /// </summary>
    internal void MoveNode(JsonNodeModel dragged, JsonNodeModel dropTarget, bool insertBefore)
    {
        if (!_document.Move(dragged, dropTarget, insertBefore)) return;
        if (dragged.Parent == Root) RetakeWindow();
        RebuildSubtree(dragged.Parent!);
        SelectAndScrollToNode(dragged);
    }

    private void RebuildSubtree(JsonNodeModel parent)
    {
        if (!_nodeItems.TryGetValue(parent, out var parentItem)) return;
        var wasExpanded = parentItem.IsExpanded;
        CollapseNode(parent, parentItem);
        if (wasExpanded) ExpandNode(parent, parentItem);
    }

    // ── JSONPath ──────────────────────────────────────────────────────────────

    public void EvaluateJsonPath(string jsonPath)
    {
        if (Root is null) return;
        var matches = _document.Query(jsonPath);
        if (matches.Count == 0) { _shellServices.ShowNotification(Str.Format("Json.Path.NoMatchesFormat", jsonPath)); return; }
        ExpandAncestorsOf(matches[0]);
        if (_nodeItems.TryGetValue(matches[0], out var item))
        {
            Select(item);
            return;
        }
        // The node exists in the model but has no display item — it lives outside the loaded window.
        _shellServices.ShowNotification(
            Str.Format("Json.Path.OutsideWindowFormat", jsonPath));
    }

    // ── Breadcrumb navigation ─────────────────────────────────────────────────

    internal void SelectAndScrollToNode(JsonNodeModel node)
    {
        ExpandAncestorsOf(node);
        if (_nodeItems.TryGetValue(node, out var item)) Select(item);
    }

    /// <summary>Selects a row and asks the view to bring it into sight.</summary>
    private void Select(JsonDisplayItem item)
    {
        SelectedDisplayItem = item;
        ScrollToItemRequested?.Invoke(this, item);
    }

    private void RebuildBreadcrumbs(JsonNodeModel? node)
    {
        SelectedNodeBreadcrumbs.Clear();
        if (node is null) return;
        var chain = new List<JsonNodeModel>();
        for (var n = node; n is not null; n = n.Parent) chain.Add(n);
        chain.Reverse();
        for (var i = 0; i < chain.Count; i++)
        {
            var captured = chain[i];
            SelectedNodeBreadcrumbs.Add(new JsonBreadcrumbItem
            {
                Label           = captured.DisplayKey,
                Node            = captured,
                NavigateCommand = new RelayCommand(() => SelectAndScrollToNode(captured)),
                HasNext         = i < chain.Count - 1,
            });
        }
    }

    // ── IPageViewModel ────────────────────────────────────────────────────────

    public string GetContext()
    {
        if (string.IsNullOrEmpty(FilePath)) return "JSON viewer: no file loaded.";
                if (ErrorMessage is not null) return $"JSON file '{FileName}' could not be read: {ErrorMessage}";
        var rootKind = Root switch
        {
            JsonObjectNodeModel o => $"an object with {o.Children.Count} propert{(o.Children.Count == 1 ? "y" : "ies")}",
            JsonArrayNodeModel a  => $"an array with {a.Children.Count} item(s)" + (IsLargeFile ? ", loaded in a window" : ""),
            _                     => "a scalar",
        };
        var mode  = IsTableModeActive ? "table" : IsTextModeActive ? "raw-text" : "tree";
        var sel   = SelectedNode?.GetJsonPath() ?? "none";
        var dirty = IsModified ? " (unsaved changes)" : string.Empty;
        return $"JSON file '{FileName}' ({FileSizeText}, {NodeCount} nodes){dirty}. Root is {rootKind}. "
             + $"Showing the {mode} view; selected node: {sel}.\n"
                          + (JsonContextOutline.Of(Root) is { Length: > 0 } outline ? $"Top level:\n{outline}\n" : string.Empty)
             + "Use query_json_path to read a value at any path, or read_json for the whole (loaded) document.";
    }

    /// <summary>
    /// A reminder of the document for the conversation context panel: its size and the path of the selected node,
    /// then that node's entries (the root's, with nothing selected) — where the user is, not a second tree. The
    /// panel's header names the file. A fresh preview each time the chip is selected, per the contract; it copies
    /// what it shows.
    /// </summary>
    public object CreateContextPreview()
    {
        var focus = SelectedNode ?? Root;
        var meta  = FileSizeText
                  + (focus is { Parent: not null } ? $" · {focus.GetJsonPath()}" : string.Empty)
                  + (IsModified ? $" · {Str.Get("Json.Preview.UnsavedEdits")}" : string.Empty);
        return new TextContextPreview(meta, JsonContextOutline.Of(focus));
    }

    public string? GetSecurityContext() => FilePath;

    /// <summary>The file this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // ── Read / explore (auto-run) — the data the model couldn't reach before ──
        new DelegateClientTool(
            "query_json_path",
            "Evaluate a JSONPath (e.g. $.store.book[0].title) against the loaded document and return the matching "
          + "value(s) as JSON — the way to read data out of the file.",
            [new ClientToolParameter("path", "A JSONPath expression.")],
            ToolSafety.SafeOperation,
            (args, _) =>
            {
                if (Root is null) return Task.FromResult(ToolResult.Error("No JSON is loaded."));
                var path = ToolArgs.Str(args, "path", "jsonpath", "query");
                if (string.IsNullOrEmpty(path)) return Task.FromResult(ToolResult.Error("No 'path' provided."));
                var matches = _document.Query(path);
                if (matches.Count == 0)
                    return Task.FromResult(ToolResult.Ok($"no match for {path}", $"No node matched JSONPath '{path}'."));
                var body = matches.Count == 1
                    ? JsonNodeSerializer.Serialize(matches[0], indented: true)
                    : "[\n" + string.Join(",\n", matches.Take(50).Select(m => JsonNodeSerializer.Serialize(m, indented: true))) + "\n]";
                var note = matches.Count > 50 ? $"\n({matches.Count} matches; showing the first 50.)"
                         : matches.Count > 1  ? $"\n({matches.Count} matches.)" : string.Empty;
                return Task.FromResult(ToolResult.Ok($"{matches.Count} match(es) for {path}", body + note));
            }),

        new DelegateClientTool(
            "read_json",
            "Return the full JSON document (reflects unsaved edits). For a large windowed file this returns only the "
          + "portion currently loaded.",
            [],
            ToolSafety.SafeOperation,
            (_, _) =>
            {
                if (Root is null) return Task.FromResult(ToolResult.Error("No JSON is loaded."));
                var partial = _document.HasUnloadedSections;
                var body = JsonNodeSerializer.Serialize(Root, indented: true);
                var note = partial ? "\n(This file is loaded in a window — unloaded sections are omitted.)" : string.Empty;
                return Task.FromResult(ToolResult.Ok(partial ? "read (partial)" : "read document", body + note));
            }),

        // ── Mutating (safe — re-indent only; approval not required for a reversible reflow) ──
        new DelegateClientTool(
            "format_json",
            "Re-indent the JSON document.",
            [],
            ToolSafety.SafeOperation,
            (arguments, ct) =>
            {
                FormatJsonCommand.Execute(null);
                return Task.FromResult(ToolResult.Ok("formatted", "Re-indented the JSON document."));
            }),

        // ── How the selected node is drawn (JsonViewTools) ──
        .. JsonViewTools.For(this)
    ];

    public IContext? GetContextObject()
    {
        if (string.IsNullOrEmpty(FilePath)) return null;
        var dir = Path.GetDirectoryName(FilePath);
        if (string.IsNullOrEmpty(dir)) return null;
        return new FileSystemContext { RootPath = dir, CurrentPath = dir, SelectedItems = [FilePath] };
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static string BuildKeyLabel(JsonNodeModel node)
    {
        if (node.Key   is not null) return $"\"{node.Key}\": ";
        if (node.Index is not null) return $"[{node.Index}] ";
        return string.Empty;
    }

    private static string BuildTypeLabel(JsonNodeModel node)
        => node switch
        {
            JsonObjectNodeModel obj => $"{{  }}  {Str.Format("Json.Tree.PropertiesFormat", obj.Children.Count)}",
            JsonArrayNodeModel  arr => $"[  ]  {Str.Format("Json.Tree.ItemsFormat", arr.Children.Count)}",
            JsonValueNodeModel  val => val.DisplayValue,
            VirtualJsonNodeModel    => "…",
            _                       => string.Empty,
        };

    private void RebuildDisplayList()
    {
        LeaveRootTable();
        DisplayItems.Clear();
        _nodeItems.Clear();
        _activeInlineItem = null;
        _offsets.Clear();
        ForgetWindow();
        if (Root is null) return;
        TakeFrontIntoWindow(Root);
        InsertNodeItem(0, Root, depth: 0);
    }

    public void Dispose()
    {
        _disposed = true;
        _loadCts?.Cancel();
        LeaveRootTable();
        _document.PropertyChanged -= OnDocumentChanged;
    }

    /// <inheritdoc/>
    public bool HoldsUnsavedEdits => IsModified;

    /// <inheritdoc/>
    public async Task<bool> SaveEditsAsync(CancellationToken ct)
    {
        if (SaveCommand.CanExecute(null)) await _shellServices.RunOnUiAsync(async () => { await SaveCommand.ExecuteAsync(null); return true; });
        return !IsModified;
    }
}
