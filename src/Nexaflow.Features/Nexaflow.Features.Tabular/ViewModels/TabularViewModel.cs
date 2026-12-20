using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Tabular.ClientTools;
using Nexaflow.Features.Tabular.Detection;
using Nexaflow.Features.Tabular.Models;
using Nexaflow.Features.Tabular.Streaming;
using Nexaflow.Features.Tabular.Templates;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization;

namespace Nexaflow.Features.Tabular.ViewModels;

/// <summary>
/// The table page: a delimited file (<see cref="TabularFile"/>) as a grid the person scrolls, orders, filters, reshapes and saves as a
/// template, and the assistant reads.
/// <para>
/// The grid is a place for every row shown (<see cref="Rows"/>) — every row of the file, or those the column filters let through, found in
/// one pass, or the rows a search pinned (<see cref="ShownRows"/>). Only the window around where the view stands is read: the view says
/// which places it shows (<see cref="ShowPlaces"/>), and a window is read there when what is read does not cover them. Places not read
/// yet hold nothing, which the grid draws as a row still to come.
/// </para>
/// </summary>
public sealed partial class TabularViewModel : ObservableObject, IPageViewModel, IContextPreview, IDisposable, ITabularPlaces
{
    /// <summary>How many rows a window reads.</summary>
    private const int WindowSize = 150;

    /// <summary>How many rows a window reads above the first in view, so a short scroll back up finds them read.</summary>
    private const int WindowLead = 30;

    private readonly IShellServices _shell;

    /// <summary>The runtime's file system the table is read through — on disk, in an archive or on a location.</summary>
    private readonly IVirtualFileSystem _vfs;
    private readonly IAIService _ai;
    private readonly TabularTemplatesConfig _templates;
    private readonly string? _initialTransformsJson;

    private TabularFile? _file;
    private CancellationTokenSource _windowCts = new();
    private CancellationTokenSource _findCts = new();
    private CancellationTokenSource? _countCts;

    // The row count runs detached, and it holds an open handle on the file for as long as it reads.
    // Dispose has to be able to WAIT for it, not just cancel it — see Dispose.
    private Task? _counting;

    private List<TabularTemplate> _pendingChoices = [];

    /// <summary>Which rows the grid shows, by place.</summary>
    private readonly ShownRows _shown = new();

    // The places the window read covers: from its first, up to (not including) its end — the end past every place once it read to the
    // end of what is shown. The window being read, while one is.
    private int _windowFrom = -1;
    private int _windowEnd = -1;
    private int _readingFrom = -1;
    private List<TabularRowViewModel> _window = [];

    // Whether the rows are shown yet — they are once the file is read and its first set of rows laid out.
    private bool _showing;

    // The place the grid last wanted that is not read, and whether a read of it is on its way.
    private int _wantedPlace;
    private bool _wantPending;

    // The places the view last said it shows.
    private int _viewFirst;
    private int _viewLast = WindowSize - 1;

    // Rows of a file still being counted: the count so far, and the furthest row a window has read.
    private int _rowsCounted;
    private int _rowsSeen;

    // The rows the grid has selected, as runs of places.
    private IReadOnlyList<(int First, int Count)> _selectedRuns = [];

    /// <summary>The current data shape (raw shape + transform chain). Used by the ribbon pin handler to capture the user's morphs
    /// into the pinned button's params.</summary>
    public DataShape? DataShape => _file?.Shape;

    [ObservableProperty] private string  _filePath    = string.Empty;
    [ObservableProperty] private string  _fileName    = string.Empty;
    [ObservableProperty] private string  _encodingName = "?";
    [ObservableProperty] private string  _detectedShapeLabel = Str.Get("Tabular.Shape.Detecting");
    [ObservableProperty] private long    _fileSizeBytes;
    [ObservableProperty] private int?    _knownRowCount;
    [ObservableProperty] private int     _estimatedRowCount;
    [ObservableProperty] private bool    _isCountingRows;
    [ObservableProperty] private bool    _isSmallMode;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))] private bool    _isLoading = true;

    /// <summary>The row at the top of the view — where the view stands, or was last asked to go.</summary>
    [ObservableProperty] private int     _focalRow;
    [ObservableProperty] private string  _statusMessage = string.Empty;

    /// <summary>The comment lines the file began with and that were skipped, for the "#" header's tooltip.</summary>
    [ObservableProperty] private string  _commentTooltip = string.Empty;
    [ObservableProperty] private bool    _hasComments;

    /// <summary>Whether a scan is still finding the rows the column filters let through.</summary>
    [ObservableProperty] private bool    _isFiltering;

    /// <summary>How many rows the grid shows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShownRowsLabel))]
    private int _shownRowCount;

    /// <summary>Whether the grid shows fewer than every row: a filter or a pinned search narrows it.</summary>
    [ObservableProperty] private bool    _isNarrowed;

    /// <summary>What the scrollbar spans while every row is shown: the file's row count once known, otherwise the most of the estimate,
    /// the count so far and the furthest row read.</summary>
    public int TotalRowCount => KnownRowCount ?? Math.Max(EstimatedRowCount, Math.Max(_rowsCounted, _rowsSeen));

    /// <summary>The footer's row count: the file's total once known, otherwise that it is still being counted.</summary>
    public string RowCountLabel => KnownRowCount is { } rows
        ? Str.Format("Tabular.Footer.RowsFormat", rows)
        : Str.Get("Tabular.Footer.RowsCounting");

    /// <summary>The footer's count of the rows a filter or a pinned search leaves.</summary>
    public string ShownRowsLabel => Str.Format("Tabular.Footer.ShownFormat", ShownRowCount);

    partial void OnKnownRowCountChanged(int? value) => OnRowCountChanged();
    partial void OnEstimatedRowCountChanged(int value) => OnRowCountChanged();

    /// <summary>True iff at least one column is picked out for filtering — the side panel's visibility.</summary>
    public bool IsFilterPanelOpen => PickedColumns.Count > 0;

    public RangeObservableCollection<TabularColumnViewModel> Columns { get; } = [];

    /// <summary>The columns picked out for filtering, in column order — the filter panel's editors.</summary>
    public ObservableCollection<TabularColumnViewModel> PickedColumns { get; } = [];

    /// <summary>The grid's rows: a place for every row shown, holding the rows read.</summary>
    public TabularRowList Rows { get; }

    /// <summary>The rows read around where the view stands, top first.</summary>
    public IReadOnlyList<TabularRowViewModel> Window => _window;

    public ObservableCollection<BreadcrumbStep> PathBreadcrumb { get; } = [];

    /// <summary>The grid is asked to bring the place given into view.</summary>
    public event EventHandler<int>? ScrollRequested;

    private Task _ready = Task.CompletedTask;
    /// <summary>Completes when the initial sample + shape detection + first window have all
    /// finished. Tests await this; the View doesn't need to.</summary>
    public Task Ready => _ready;

    // ── Templates: Template-This popup ────────────────────────────────────
    [ObservableProperty] private bool _isTemplatePopupOpen;
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(SaveTemplateCommand))] private string _templateName = string.Empty;
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(SaveTemplateCommand))] private TemplateScope _selectedScope = TemplateScope.Folder;
    [ObservableProperty][NotifyCanExecuteChangedFor(nameof(SaveTemplateCommand))] private string _globPattern = string.Empty;
    [ObservableProperty] private string _templateFolderPath = string.Empty;

    // ── Templates: Apply-Template panel ───────────────────────────────────
    [ObservableProperty] private bool _isTemplatePanelOpen;
    [ObservableProperty] private bool _showOnlyCompatible = true;
    /// <summary>True while the panel is forcing a choice between several auto-apply matches.</summary>
    [ObservableProperty] private bool _isChooseMode;
    public ObservableCollection<TemplateItemViewModel> PanelTemplates { get; } = [];

    partial void OnShowOnlyCompatibleChanged(bool value) => RebuildPanelTemplates();

    public TabularViewModel(string filePath, IShellServices shell, IVirtualFileSystem vfs, IAIService ai,
                            TabularTemplatesConfig templates, string? initialTransformsJson = null)
    {
        _shell                  = shell;
        _vfs                    = vfs;
        _ai                     = ai;
        _templates              = templates;
        _initialTransformsJson  = initialTransformsJson;
        Rows                    = new TabularRowList(this);
        FilePath                = filePath;
        FileName                = string.IsNullOrEmpty(filePath) ? "Tabular" : vfs.GetDisplayName(filePath);
        if (!string.IsNullOrEmpty(filePath))
        {
            _ready = LoadAsync();
        }
    }

    // ── IPageViewModel ────────────────────────────────────────────────────

    public string GetContext()
    {
        var sb = new StringBuilder();
        sb.Append($"Tabular file '{FileName}' — {EncodingName}, {_file?.SeparatorDescription ?? "unknown"}-delimited, " +
                  $"{KnownRowCount?.ToString() ?? "still counting"} rows, " +
                  $"{Columns.Count} columns. Detected shape: {_file?.ShapeDescription ?? "Detecting…"}. " +
                  $"Mode: {(IsSmallMode ? "small (full-file, sortable)" : "large (windowed)")}.");

        if (Columns.Count > 0)
        {
            sb.Append("\nColumns:");
            for (int i = 0; i < Columns.Count; i++)
                sb.Append($"\n  [{i + 1}] {Columns[i].Header} ({Columns[i].DisplayType})");
        }

        // Current column filter(s) — so the model knows the grid it's reading may be narrowed.
        var activeFilters = Columns.Where(c => c.Filter.IsActive).Select(c => c.Header).ToList();
        sb.Append(activeFilters.Count > 0
            ? $"\nActive filter on: {string.Join(", ", activeFilters)} — {ShownRowCount} row(s) pass it{(IsFiltering ? " so far" : string.Empty)}."
            : "\nNo column filter is active.");

        // Which rows are on screen: the window read reaches above and below them.
        var inView = Window.Where(r => _shown.PositionOf(r.AbsoluteIndex) is var place && place >= _viewFirst && place <= _viewLast).ToList();
        if (inView.Count == 0) inView = [.. Window];
        if (inView.Count > 0)
            sb.Append($"\nVisible rows {inView[0].AbsoluteIndex + 1}–{inView[^1].AbsoluteIndex + 1} of {TotalRowCount}.");

        // A small peek at the data; read_rows (below) is the way to read any range in full.
        var selected = SelectedRowCount > 0;
        var sampleRows = selected
            ? Window.Where(r => IsRowSelected(r.AbsoluteIndex)).Take(20).ToList()
            : inView.Take(5).ToList();
        if (sampleRows.Count > 0)
        {
            sb.Append($"\n{(selected ? "Selected" : "First visible")} rows:");
            foreach (var r in sampleRows)
            {
                sb.Append($"\n  row {r.AbsoluteIndex + 1}: ");
                sb.Append(string.Join(" | ", r.Cells.Take(8)));
                if (r.Cells.Count > 8) sb.Append(" | …");
            }
        }

        sb.Append("\nUse read_rows to read the actual cell values for any range of rows.");
        return sb.ToString();
    }

    /// <summary>False while the file is first read and its shape worked out, so the model is never told of a table with nothing in it yet.</summary>
    public bool IsContextReady => !IsLoading || string.IsNullOrEmpty(FilePath);

    /// <summary>The most rows the context preview shows.</summary>
    private const int PreviewRowCount = 8;

    /// <summary>
    /// A reminder of the table for the conversation context panel: its size in rows and columns, then a few of its
    /// first columns over the rows the user selected — or, with none selected, the rows where the grid stands. The
    /// panel's header names the file. A fresh control each time the chip is selected, per the contract; it copies
    /// what it shows.
    /// </summary>
    public object CreateContextPreview()
    {
        var rows = KnownRowCount is { } known ? known.ToString("N0") : $"~{EstimatedRowCount:N0}";
        var meta = SelectedRowCount > 0
            ? Str.Format("Tabular.Preview.SizeSelectedFormat", rows, Columns.Count, SelectedRowCount)
            : Str.Format("Tabular.Preview.SizeFormat", rows, Columns.Count);

        var atFocus = Window.SkipWhile(r => r.AbsoluteIndex < FocalRow);
        var shown = SelectedRowCount > 0
            ? Window.Where(r => IsRowSelected(r.AbsoluteIndex))
            : atFocus.Any() ? atFocus : Window;
        var body = TabularPreviewTable.Format(
            Columns.Select(c => c.Header).ToList(),
            shown.Take(PreviewRowCount).Select(r => r.Cells));

        return new TextContextPreview(meta, body);
    }

    public string? GetSecurityContext() => FilePath;

    /// <summary>The table this tab shows.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFile(FilePath);

    public IReadOnlyList<IClientTool> GetClientTools() =>
    [
        // ── Read (auto-run) — the actual cell data the view-move tools can't return ──
        new DelegateClientTool(
            "read_rows",
            "Read the real cell values for a range of rows (honours the active column filter) — the way to read "
          + "data out of the grid. 'start' is the 1-based row number to begin at; 'count' is how many rows to return.",
            [
                new ClientToolParameter("start", "1-based row number to start at (default 1).", Required: false, Type: "number"),
                new ClientToolParameter("count", "How many rows to return (default 20, max 200).", Required: false, Type: "number"),
            ],
            ToolSafety.SafeOperation,
            async (arguments, ct) =>
            {
                if (_file?.Rows is not { } source) return ToolResult.Error("No tabular data is loaded.");
                int start   = Math.Max(1, ToolArgs.Int(arguments, "start", 1));
                int count   = Math.Clamp(ToolArgs.Int(arguments, "count", 20), 1, 200);
                int fromRow = start - 1;

                List<HydratedRow> rows;
                try { rows = await source.GetVisibleAsync(fromRow, count, BuildColumnFilter(), ct); }
                catch (Exception ex) { return ToolResult.Error($"Failed to read rows: {ex.Message}"); }

                if (rows.Count == 0)
                    return ToolResult.Ok("no rows", $"No rows at or after row {start}.");

                var body = new StringBuilder();
                if (Columns.Count > 0)
                    body.Append(string.Join(" | ", Columns.Select(c => c.Header))).Append('\n');
                foreach (var r in rows)
                    body.Append($"row {r.AbsoluteIndex + 1}: ").Append(string.Join(" | ", r.Cells)).Append('\n');

                return ToolResult.Ok($"read {rows.Count} row(s) from {start}", body.ToString().TrimEnd());
            }),
        new DelegateClientTool(
            "open_filter",
            "Open the filter side panel",
            [],
            ToolSafety.SafeOperation,
            async (arguments, ct) =>
            {
                await _shell.RunOnUiAsync(() => { if (Columns.Count > 0) Columns[0].IsSelected = true; });
                return ToolResult.Ok("opened filter", "Opened the filter side panel.");
                }) { OnScreenOnly = true },
        new DelegateClientTool(
            "scroll_to_top",
            "Scroll to the first row",
            [],
            ToolSafety.SafeOperation,
            async (arguments, ct) =>
            {
                await _shell.RunOnUiAsync(() => ScrollToPlace(0));
                return ToolResult.Ok("scrolled to top", "Scrolled to the first row.");
                }) { OnScreenOnly = true },
        new DelegateClientTool(
            "scroll_to_end",
            "Scroll to the last row",
            [],
            ToolSafety.SafeOperation,
            async (arguments, ct) =>
            {
                await _shell.RunOnUiAsync(() => ScrollToPlace(_shown.Count - 1));
                return ToolResult.Ok("scrolled to end", "Scrolled to the last row.");
                }) { OnScreenOnly = true },

        // ── Narrowing by a column and the saved templates (TabularViewTools) ──
        .. TabularViewTools.For(this),
    ];

    /// <summary>Runs <paramref name="act"/> on the UI thread, where the page's state is changed from.</summary>
    internal Task RunOnUiAsync(Action act) => _shell.RunOnUiAsync(act);

    /// <summary>Completes when the scan for the rows the column filters let through has come to an end.</summary>
    internal async Task FilterSettledAsync(CancellationToken ct)
    {
        for (var turns = 0; IsFiltering && turns < 500; turns++) await Task.Delay(20, ct);
    }

    /// <summary>Every template saved, each with whether it fits this file.</summary>
    internal IReadOnlyList<TemplateItemViewModel> SavedTemplates()
        => [.. _templates.Templates.Select(t => new TemplateItemViewModel(
            t, _file is not null && TemplateMatcher.IsCompatible(t, _file.Shape.RawShape, _file.Shape.RawHeaderCells)))];

    /// <summary>Shapes the table by <paramref name="template"/>, putting a template that does not fit to the person first.</summary>
    internal Task ApplyTemplateNamedAsync(TemplateItemViewModel template) => ApplyTemplateCommand.ExecuteAsync(template);

    // ── Loading + shape detection ─────────────────────────────────────────

    private async Task LoadAsync()
    {
        try
        {
            IsLoading = true;
            StatusMessage = Str.Get("Tabular.Status.ReadingSample");
            BuildBreadcrumb();

            var sample = await TabularFile.SampleAsync(_vfs, FilePath);
            FileSizeBytes = sample.FileLength;
            EncodingName  = sample.Encoding.WebName.ToUpperInvariant();

            StatusMessage = Str.Get("Tabular.Status.DetectingShape");
            var file = await TabularFile.OpenAsync(_vfs, FilePath, sample, shapes => PickShapeAsync(shapes, sample));
            _file = file;

            var label = TabularDisplayText.ShapeLabel(file.DetectedShape);
            DetectedShapeLabel = file.HeaderFromComment ? Str.Format("Tabular.Shape.HeaderFromCommentFormat", label) : label;

            // The tooltip lists everything treated as a comment — not the promoted comment, which is now the header.
            if (file.SkippedComments.Count > 0)
            {
                HasComments    = true;
                CommentTooltip = Str.Format("Tabular.Status.CommentsSkippedFormat", string.Join("\n", file.SkippedComments));
            }

            TakeStartingLayout(file.Shape);

            IsSmallMode = file.IsSmall;
            RebuildColumns();
            await file.OpenRowsAsync();

            // An estimate up-front, so the grid can scroll past the first window before a large file's count finishes.
            EstimatedRowCount = file.EstimatedRowCount;
            if (file.Rows!.KnownRowCount is { } known) KnownRowCount = known;
            else StartCounting(file);

            _shown.ShowEveryRow(TotalRowCount);
            Rows.Reset(_shown.Count);
            _showing = true;
            NoteShown();
            await LoadWindowAsync(0);
            StatusMessage = string.Empty;

            // A single auto-apply match is applied silently (the reshaped grid is self-evident).
            // Only the ambiguous case needs the user: surface the candidates and let them pick.
            if (_pendingChoices.Count > 1)
            {
                IsChooseMode = true;
                RebuildPanelTemplates();
                IsTemplatePanelOpen = true;
                _shell.ShowNotification(Str.Get("Tabular.Templates.MultipleMatch"));
            }
        }
        catch (Exception ex)
        {
            StatusMessage = Str.Format("Tabular.Status.ErrorFormat", ex.Message);
            _shell.ShowError(Str.Format("Tabular.Status.OpenFailedFormat", ex.Message));
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>
    /// The transforms the file opens with: a ribbon pin's own chain, replayed; else the one template that auto-applies to this file
    /// and shape. Several matching templates are not guessed between — the person picks once the file is open.
    /// </summary>
    private void TakeStartingLayout(DataShape shape)
    {
        if (!string.IsNullOrEmpty(_initialTransformsJson))
        {
            foreach (var t in TransformSerializer.Deserialize(_initialTransformsJson))
                shape.AddTransform(t);
            return;
        }

        var matches = TemplateMatcher.FindAutoApply(_templates.Templates, FilePath, shape.RawShape, shape.RawHeaderCells);
        if (matches.Count == 1)
        {
            foreach (var t in TransformSerializer.Deserialize(matches[0].TransformsJson))
                shape.AddTransform(t);
        }
        else if (matches.Count > 1)
        {
            _pendingChoices = [.. matches];
        }
    }

    /// <summary>
    /// Counts a large file's rows in the background: the count so far widens the scrollbar as it goes, and the count once done is the
    /// file's. Its continuation hands its UI work on without waiting for it, so <see cref="Dispose"/> can wait for it from the UI thread.
    /// </summary>
    private void StartCounting(TabularFile file)
    {
        IsCountingRows = true;
        _countCts = new CancellationTokenSource();
        _counting = file.CountRowsAsync(rows => _ = _shell.RunOnUiAsync(() => OnRowsCounted(rows)), _countCts.Token)
            .ContinueWith(t =>
            {
                _ = _shell.RunOnUiAsync(() =>
                {
                    IsCountingRows = false;
                    if (t.Status == TaskStatus.RanToCompletion) KnownRowCount = t.Result;
                });
            }, TaskScheduler.Default);
    }

    private void OnRowsCounted(int rows)
    {
        if (KnownRowCount is not null || rows <= _rowsCounted) return;
        _rowsCounted = rows;
        OnRowCountChanged();
    }

    /// <summary>The file's row count, or what is reckoned of it, changed: every row shown is that many.</summary>
    private void OnRowCountChanged()
    {
        OnPropertyChanged(nameof(TotalRowCount));
        OnPropertyChanged(nameof(RowCountLabel));
        if (!_showing || !_shown.IsEveryRow) return;

        var before = _shown.Count;
        _shown.Resize(TotalRowCount);
        if (_shown.Count == before) return;
        Grew(before);
    }

    private async Task<CsvShape> PickShapeAsync(IReadOnlyList<CsvShape> shapes, FileSample sample)
    {
        // The detector resolves the vast majority of files on its own; only a genuinely close,
        // structurally-different pair of candidates needs the model's judgement.
        if (ShapeDetector.TryPickConfident(shapes, out var confident)) return confident;

        // Ambiguous — ask the Disambiguation model.
        var sampleText = string.Join("\n", sample.HeadLines.Take(4).Concat(sample.TailLines.Take(4)));
        var ctx = $"Filename: {FileName}\nEncoding: {EncodingName}\nFirst+last 4 lines:\n{sampleText}";
        var question = "Which interpretation best matches the data?";
        var options = shapes.Take(4)
            .Select(s => (Label: s.Label, Detail: s.Description))
            .ToList();

        try
        {
            var idx = await _ai.DisambiguateOptionAsync(ctx, question, options);
            if (idx is int i && i >= 0 && i < shapes.Count) return shapes[i];
        }
        catch { /* fall through to the top-ranked shape */ }
        return shapes[0];
    }

    /// <summary>
    /// Rebuilds <see cref="Columns"/> from the layout's effective columns: once on load and again after any morph. Selection, order and
    /// filters are not carried across — the columns are not the same columns — so a small file goes back to its own order.
    /// </summary>
    private void RebuildColumns()
    {
        if (_file is null) return;
        foreach (var c in Columns) c.PropertyChanged -= OnColumnChanged;
        _file.Order(0, null, CsvDataType.String);

        var effective = _file.Shape.EffectiveColumns;
        var columns = effective.Select((column, i) => new TabularColumnViewModel
        {
            Header         = column.Header,
            DetectedType   = column.Type,
            DisplayType    = column.Type,
            IsTypeExplicit = column.IsTypeExplicit,
            Index          = i,
        }).ToList();
        foreach (var c in columns) c.PropertyChanged += OnColumnChanged;

        PickedColumns.Clear();
        Columns.ReplaceAll(columns);
        OnPropertyChanged(nameof(IsFilterPanelOpen));
    }

    private void OnColumnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not TabularColumnViewModel column) return;
        switch (e.PropertyName)
        {
            case nameof(TabularColumnViewModel.IsSelected):
                PickedColumns.Clear();
                foreach (var picked in Columns.Where(c => c.IsSelected)) PickedColumns.Add(picked);
                OnPropertyChanged(nameof(IsFilterPanelOpen));
                break;

            // A filter that narrows the rows, or one that stopped narrowing them, means another set of rows.
            case nameof(TabularColumnViewModel.Filter) when Columns.Any(c => c.Filter.IsActive) || !_shown.IsEveryRow:
                _ = ReshowAsync();
                break;
        }
    }

    // ── The rows shown ────────────────────────────────────────────────────

    /// <summary>
    /// The view shows the places <paramref name="first"/> to <paramref name="last"/>: where it stands is noted, and a window is read
    /// there unless what is read — or being read — covers them.
    /// </summary>
    public void ShowPlaces(int first, int last)
    {
        if (_shown.Count == 0) return;
        first = Math.Clamp(first, 0, _shown.Count - 1);
        last  = Math.Clamp(last, first, _shown.Count - 1);
        _viewFirst = first;
        _viewLast  = last;
        FocalRow   = _shown.RowAt(first);

        if (Covers(first, last)) return;
        _ = LoadWindowAsync(Math.Max(0, first - WindowLead));
    }

    /// <summary>Whether the window read, or the one being read, holds the places <paramref name="first"/> to <paramref name="last"/>.</summary>
    private bool Covers(int first, int last)
        => first >= _windowFrom && last < _windowEnd
        || _readingFrom >= 0 && first >= _readingFrom && last < _readingFrom + WindowSize;

    /// <summary>Re-reads the window where it stands — after a change to what its rows show.</summary>
    public Task RefreshWindowAsync() => LoadWindowAsync(Math.Max(0, _windowFrom));

    /// <summary>
    /// Reads the window from the place <paramref name="from"/>: the rows shown from there on, and the window they make is what the grid
    /// holds. A newer read supersedes it. While every row is shown, what it read says how long the file is: a window that ended short
    /// ends the file there, and one that read past the count says the file is at least that long.
    /// </summary>
    private async Task LoadWindowAsync(int from)
    {
        if (_file?.Rows is not { } source) return;

        _windowCts.Cancel();
        _windowCts = new CancellationTokenSource();
        var ct = _windowCts.Token;

        if (_shown.Count == 0)
        {
            _readingFrom = -1;
            ShowWindow(0, [], reachedEnd: true);
            return;
        }

        from = Math.Clamp(from, 0, _shown.Count - 1);
        _readingFrom = from;
        var fromRow = _shown.RowAt(from);

        // Pinned rows are not every row a filter passes: the read passes over the others to reach them.
        var want = _pinnedRows is null ? WindowSize : SearchScanCap;

        List<HydratedRow> rows;
        try { rows = await source.GetVisibleAsync(fromRow, want, BuildColumnFilter(), ct); }
        catch (Exception ex)
        {
            if (!ct.IsCancellationRequested) _readingFrom = -1;
            _shell.ShowError(ex.Message);
            return;
        }
        if (ct.IsCancellationRequested) return;   // a newer read superseded this one — drop its result
        _readingFrom = -1;

        var reachedEnd = rows.Count < want;
        if (_shown.IsEveryRow && rows.Count > 0)
        {
            var observed = rows[^1].AbsoluteIndex + 1;
            if (reachedEnd) KnownRowCount = observed;
            else if (observed > TotalRowCount)
            {
                _rowsSeen = observed;
                OnRowCountChanged();
            }
        }

        ShowWindow(from, rows, reachedEnd && _shown.IsComplete);
    }

    /// <summary>The rows read from the place <paramref name="from"/> are what the grid holds now, each at its place.</summary>
    private void ShowWindow(int from, IReadOnlyList<HydratedRow> rows, bool reachedEnd)
    {
        var width  = Columns.Count;
        var placed = new Dictionary<int, TabularRowViewModel>();
        var window = new List<TabularRowViewModel>();
        foreach (var read in rows)
        {
            var place = _shown.PositionOf(read.AbsoluteIndex);
            if (place < 0) continue;

            var row = new TabularRowViewModel(read.AbsoluteIndex, Padded(read.Cells, width));
            placed[place] = row;
            window.Add(row);
            if (window.Count >= WindowSize) break;
        }

        _window     = window;
        _windowFrom = from;
        _windowEnd  = reachedEnd ? int.MaxValue : placed.Count > 0 ? placed.Keys.Max() + 1 : from;
        Rows.Hold(placed);

        TakeSamples(window);
        WidenColumnTypes();
        ApplySearchHitsToWindow();
        OnPropertyChanged(nameof(Window));
    }

    private static IReadOnlyList<string> Padded(string[] cells, int width)
    {
        if (cells.Length >= width) return cells;
        var padded = new string[width];
        Array.Copy(cells, padded, cells.Length);
        Array.Fill(padded, string.Empty, cells.Length, width - cells.Length);
        return padded;
    }

    /// <summary>
    /// The rows at <paramref name="count"/> places from <paramref name="first"/>, read from the file whether or not the window holds them —
    /// what a copy of a selection reaching past the window reads, a run at a time. A place past where the file was found to end (a count still
    /// reckoned) is a row of blanks, so every place asked for has a row.
    /// </summary>
    async Task<IReadOnlyList<TabularRowViewModel>> ITabularPlaces.ReadPlacesAsync(int first, int count, CancellationToken ct)
    {
        var length = Math.Max(0, Math.Min(count, _shown.Count - first));
        var rows   = new TabularRowViewModel?[length];
        var width  = Columns.Count;

        if (_file?.Rows is { } source && length > 0)
        {
            var filter = BuildColumnFilter();
            var end    = first + length;
            for (var place = first; place < end;)
            {
                // Pinned rows are not every row a filter passes: the read passes over the others to reach them.
                var want = _pinnedRows is null ? end - place : SearchScanCap;
                var read = await source.GetVisibleAsync(_shown.RowAt(place), want, filter, ct);
                ct.ThrowIfCancellationRequested();

                var reached = place;
                foreach (var row in read)
                {
                    var at = _shown.PositionOf(row.AbsoluteIndex);
                    if (at < place || at >= end) continue;
                    rows[at - first] = new TabularRowViewModel(row.AbsoluteIndex, Padded(row.Cells, width));
                    reached = at + 1;
                }
                if (reached == place) break;   // the file ended before the places did
                place = reached;
            }
        }

        var blanks = Padded([], width);
        return [.. rows.Select((row, i) => row ?? new TabularRowViewModel(_shown.RowAt(first + i), blanks))];
    }

    int ITabularPlaces.PlaceOf(int row) => _shown.PositionOf(row);

    /// <summary>
    /// The grid wants a place not read — a row it made, scrolled or brought into view. The window there is read once the grid has done laying
    /// out, unless what is read, or being read, covers it already.
    /// </summary>
    void ITabularPlaces.Want(int place)
    {
        if (!_showing || Covers(place, place)) return;
        _wantedPlace = place;
        if (_wantPending) return;
        _wantPending = true;
        _ = ReadSoonAsync();
    }

    /// <summary>Reads the window at the place last wanted, once — however many places were wanted in the meantime.</summary>
    private async Task ReadSoonAsync()
    {
        await Task.Yield();
        _wantPending = false;
        var place = _wantedPlace;
        if (place >= _shown.Count || Covers(place, place)) return;
        await LoadWindowAsync(Math.Max(0, place - WindowLead));
    }

    /// <summary>
    /// The first place from <paramref name="from"/> on, going round past the last, whose cell in <paramref name="column"/> begins with
    /// <paramref name="prefix"/>, ignoring case as the person's language does — read from the file, among the rows shown; -1 where none does.
    /// </summary>
    async Task<int> ITabularPlaces.FindPlaceAsync(int column, string prefix, int from, CancellationToken ct)
    {
        if (_file?.Rows is not { } source || _shown.Count == 0 || column < 0) return -1;
        from = Math.Clamp(from, 0, _shown.Count - 1);

        var shown = BuildColumnFilter();
        RowFilter begins = cells => column < cells.Length
                                 && cells[column].StartsWith(prefix, StringComparison.CurrentCultureIgnoreCase)
                                 && shown(cells);

        var place = await FirstPlaceAsync(source, _shown.RowAt(from), begins, ct);
        if (place >= 0) return place;
        place = await FirstPlaceAsync(source, 0, begins, ct);
        return place >= 0 && place < from ? place : -1;
    }

    /// <summary>The place of the first row shown from <paramref name="fromRow"/> of the file on that <paramref name="matches"/> passes; -1 where none is.</summary>
    private async Task<int> FirstPlaceAsync(ITabularRowSource source, int fromRow, RowFilter matches, CancellationToken ct)
    {
        var want = _pinnedRows is null ? 1 : SearchScanCap;
        var read = await source.GetVisibleAsync(fromRow, want, matches, ct);
        ct.ThrowIfCancellationRequested();
        foreach (var row in read)
            if (_shown.PositionOf(row.AbsoluteIndex) is var at and >= 0) return at;
        return -1;
    }

    /// <summary>Places were added at the end, from <paramref name="before"/>: the grid has them, and the window no longer reaches past them.</summary>
    private void Grew(int before)
    {
        Rows.Resize(_shown.Count);
        NoteShown();
        if (_shown.Count < before) return;

        _windowEnd = Math.Min(_windowEnd, before);
        if (_viewLast >= before && !Covers(_viewFirst, _viewLast))
            _ = LoadWindowAsync(Math.Max(0, _viewFirst - WindowLead));
    }

    private void NoteShown()
    {
        ShownRowCount = _shown.Count;
        IsNarrowed    = !_shown.IsEveryRow;
    }

    /// <summary>
    /// Shows another set of rows: those the column filters let through — found in one pass, added as they are found — the rows a search
    /// pinned, or every row. The grid starts afresh, and the view goes back to <paramref name="keepRow"/> where it is still shown, else
    /// to the top.
    /// </summary>
    private async Task ReshowAsync(int keepRow = -1)
    {
        if (_file?.Rows is not { } source) return;

        _findCts.Cancel();
        _findCts = new CancellationTokenSource();
        var ct = _findCts.Token;

        var filter    = BuildColumnFilter();
        var filtering = Columns.Any(c => c.Filter.IsActive);
        if (_pinnedRows is not null) _shown.ShowPicked(_pinnedRows, complete: true);
        else if (!filtering)         _shown.ShowEveryRow(TotalRowCount);
        else                         _shown.ShowPicked([], complete: false);

        _selectedRuns = [];
        OnPropertyChanged(nameof(SelectedRowCount));
        _windowFrom = _windowEnd = _readingFrom = -1;
        Rows.Reset(_shown.Count);
        NoteShown();

        if (!_shown.IsComplete)
        {
            IsFiltering = true;
            await source.FindAsync(filter, found => _ = _shell.RunOnUiAsync(() => OnRowsFound(found, ct)), ct);
            await _shell.RunOnUiAsync(() =>
            {
                if (ct.IsCancellationRequested) return;
                _shown.Complete();
                IsFiltering = false;
                if (!Covers(_viewFirst, _viewLast)) _ = LoadWindowAsync(Math.Max(0, _viewFirst - WindowLead));
            });
            return;
        }

        IsFiltering = false;
        var place = keepRow >= 0 ? _shown.PositionOf(keepRow) : -1;
        if (place >= 0) await MoveToAsync(place);
        else await LoadWindowAsync(0);
    }

    private void OnRowsFound(IReadOnlyList<int> found, CancellationToken ct)
    {
        if (ct.IsCancellationRequested || found.Count == 0) return;
        var before = _shown.Count;
        _shown.Append(found);
        Grew(before);
    }

    /// <summary>Brings the place <paramref name="place"/> into view, the row there at the top, and reads the window there.</summary>
    private Task MoveToAsync(int place)
    {
        if (_shown.Count == 0) return Task.CompletedTask;
        place = Math.Clamp(place, 0, _shown.Count - 1);
        var span   = Math.Max(0, _viewLast - _viewFirst);
        FocalRow   = _shown.RowAt(place);
        _viewFirst = place;
        _viewLast  = Math.Min(_shown.Count - 1, place + span);
        ScrollRequested?.Invoke(this, place);
        return Covers(place, place) ? Task.CompletedTask : LoadWindowAsync(Math.Max(0, place - WindowLead));
    }

    /// <summary>Brings the place <paramref name="place"/> into view.</summary>
    public void ScrollToPlace(int place) => _ = MoveToAsync(place);

    /// <summary>Brings <paramref name="row"/> of the file into view, where it is shown.</summary>
    private Task MoveToRowAsync(int row)
    {
        var place = _shown.PositionOf(row);
        return place < 0 ? Task.CompletedTask : MoveToAsync(place);
    }

    /// <summary>
    /// After each window read, widens the type of every column the person has not typed (Evaluate as) as far as the rows read need. Only
    /// widens, so a column's header does not flip back and forth as the view moves through locally uniform data.
    /// </summary>
    private void WidenColumnTypes()
    {
        foreach (var col in Columns)
        {
            if (col.IsTypeExplicit) continue;
            var widened = col.Sample.Widen(col.DisplayType);
            if (col.DisplayType == widened) continue;
            col.DetectedType = widened;
            col.DisplayType  = widened;
        }
    }

    /// <summary>Refills each column's sample from the rows read — what its actions are offered from.</summary>
    private void TakeSamples(IReadOnlyList<TabularRowViewModel> rows)
    {
        foreach (var c in Columns) c.Sample.Clear();
        foreach (var row in rows)
            for (int i = 0; i < Columns.Count && i < row.Cells.Count; i++)
                Columns[i].Sample.Add(row.Cells[i]);
    }

    /// <summary>The AND of every active per-column filter. Separate from the "?" search restriction,
    /// which is cross-column and composes with this rather than replacing it.</summary>
    private RowFilter BuildColumnFilter() => ColumnFilter.AllOf([.. Columns.Select(c => c.Filter)]);

    // ── Row selection ─────────────────────────────────────────────────────

    /// <summary>How many rows are selected.</summary>
    public int SelectedRowCount => _selectedRuns.Sum(run => run.Count);

    /// <summary>The grid's selection: runs of places, each its first and how many.</summary>
    public void SelectPlaces(IEnumerable<(int First, int Count)> runs)
    {
        _selectedRuns = [.. runs.Where(run => run.Count > 0)];
        OnPropertyChanged(nameof(SelectedRowCount));
    }

    /// <summary>Whether <paramref name="row"/> of the file is selected.</summary>
    public bool IsRowSelected(int row)
    {
        var place = _shown.PositionOf(row);
        if (place < 0) return false;
        foreach (var (first, count) in _selectedRuns)
            if (place >= first && place < first + count) return true;
        return false;
    }

    // ── Ordering ──────────────────────────────────────────────────────────

    /// <summary>
    /// Orders a small file's rows by the column at <paramref name="column"/>, read as its type — a header clicked, which the grid hands the
    /// rows. The rows shown are said afresh (a reset) before this returns. Ordering moves every row, so a search's hits, which name rows by
    /// where they stood, are let go of.
    /// </summary>
    void ITabularPlaces.SortBy(int column, bool ascending)
    {
        if (!IsSmallMode || _file is null || column < 0 || column >= Columns.Count) return;
        _file.Order(column, ascending ? ListSortDirection.Ascending : ListSortDirection.Descending, Columns[column].DisplayType);
        Reordered();
    }

    /// <summary>Puts a small file's rows back in the file's own order — a header clicked a third time.</summary>
    void ITabularPlaces.RestoreFileOrder()
    {
        if (_file is null) return;
        _file.Order(0, null, CsvDataType.String);
        Reordered();
    }

    private void Reordered()
    {
        ForgetSearch();
        _ = ReshowAsync();
    }

    // ── Header context menu commands ──────────────────────────────────────

    /// <summary>
    /// What a column's header menu offers: renaming it; merging it with the one before; filtering it; splitting it by any separator its
    /// values hold — those they do not are shown, disabled, so the person sees which would and would not split — and reading it as any
    /// type every value reads as. Text is always offered: any column can be read as words, to sort a number column alphabetically or to
    /// filter it by a prefix.
    /// </summary>
    public IReadOnlyList<ColumnActionItem> ActionsFor(TabularColumnViewModel column)
    {
        var index = column.Index;

        var split = SampledColumn.SplitCandidates.Select(separator =>
        {
            var present = column.Sample.Contains(separator);
            var name    = TabularDisplayText.SeparatorName(separator);
            var shown   = TabularDisplayText.SeparatorGlyph(separator);
            return new ColumnActionItem(
                present ? Str.Format("Tabular.Column.SplitItemFormat", name, shown)
                        : Str.Format("Tabular.Column.SplitNotInSampleFormat", name, shown),
                present ? new AsyncRelayCommand(() => SplitColumnByAsync(index, separator)) : null,
                IsEnabled: present);
        }).ToList();

        var evaluate = Enum.GetValues<CsvDataType>().Select(type =>
        {
            var current = column.DisplayType == type;
            var can     = !current && column.Sample.ReadsAs(type);
            return new ColumnActionItem(
                $"{CsvDataTypeIcons.Glyph(type)}  {TabularDisplayText.TypeName(type)}{(current ? "  ✓" : string.Empty)}",
                can ? new AsyncRelayCommand(() => EvaluateColumnAsAsync(index, type)) : null,
                IsEnabled: can);
        }).ToList();

        return
        [
            new ColumnActionItem(Str.Get("Tabular.Column.Rename"), new RelayCommand(() => RequestRenameColumn(index))),
            new ColumnActionItem(Str.Get("Tabular.Column.MergeWithPrevious"),
                                 index > 0 ? new AsyncRelayCommand(() => MergeWithPreviousAsync(index)) : null,
                                 IsEnabled: index > 0,
                                 ToolTip: Str.Get("Tabular.Column.MergeWithPreviousTip")),
            new ColumnActionItem(Str.Get(column.IsSelected ? "Tabular.Column.StopFiltering" : "Tabular.Column.Filter"),
                                 new RelayCommand(() => column.IsSelected = !column.IsSelected)),
            ColumnActionItem.Separator,
            new ColumnActionItem(Str.Get("Tabular.Column.SplitBy"), Items: split),
            new ColumnActionItem(Str.Get("Tabular.Column.EvaluateAs"), Items: evaluate),
        ];
    }

    /// <summary>
    /// Re-interprets the boundary between <paramref name="index"/> and <paramref name="index"/>-1
    /// as data rather than a separator — the original character that produced the split
    /// (the detected CSV separator) is rejoined into the previous cell's value.
    /// </summary>
    public async Task MergeWithPreviousAsync(int index)
    {
        if (index <= 0 || _file is null) return;
        // The separator that made the boundary: a split's own character for a column a split made, so split-then-merge round-trips;
        // the file's separator for the file's own columns.
        var effective = _file.Shape.EffectiveColumns;
        string sep = (index < effective.Length ? effective[index].LeftSeparator : null)
                     ?? _file.Shape.Separator?.ToString()
                     ?? " ";
        await ReshapeAsync(new MergeWithPreviousTransform(index, sep));
    }

    /// <summary>Splits one column by a literal character into N cells, where N is the
    /// maximum number of split parts seen across the column's current sample values
    /// (≥ 2). Subsequent rows split into the same N cells — under-arity rows pad with
    /// "", over-arity rows keep the overflow inside the last cell.</summary>
    public async Task SplitColumnByAsync(int index, char separator)
    {
        if (_file is null || index < 0 || index >= Columns.Count) return;
        await ReshapeAsync(new SplitByTransform(index, separator, Columns[index].Sample.SplitArity(separator)));
    }

    /// <summary>Renames the column at <paramref name="index"/>. The new name is stored
    /// as a <see cref="RenameColumnTransform"/> so it survives subsequent re-derivations
    /// from the raw header tokens and round-trips through ribbon pinning.</summary>
    public async Task RenameColumnAsync(int index, string newHeader)
    {
        if (_file is null || index < 0 || index >= Columns.Count) return;
        if (string.IsNullOrWhiteSpace(newHeader)) return;
        await ReshapeAsync(new RenameColumnTransform(index, newHeader.Trim()));
    }

    /// <summary>Opens the shell's text-input overlay pre-filled with the column's
    /// current header; on confirm, applies <see cref="RenameColumnAsync"/>.</summary>
    public void RequestRenameColumn(int index)
    {
        if (index < 0 || index >= Columns.Count) return;
        var current = Columns[index].Header;
        _shell.ShowPrompt(
            title:        Str.Get("Tabular.Rename.Title"),
            label:        Str.Get("Tabular.Rename.Label"),
            initialValue: current,
            onConfirm:    async name => await RenameColumnAsync(index, name),
            onCancel:     () => { });
    }

    /// <summary>Re-classifies a column's display type — surfaced only for types whose
    /// parser succeeds on every non-empty sample value.</summary>
    public async Task EvaluateColumnAsAsync(int index, CsvDataType type)
    {
        if (_file is null || index < 0 || index >= Columns.Count) return;
        Columns[index].IsTypeExplicit = true;
        Columns[index].DisplayType    = type;
        _file.Shape.AddTransform(new EvaluateAsTransform(index, type));
        await RefreshWindowAsync();
    }

    /// <summary>A morph applied: the columns are made again, and the rows shown again from where the view stood.</summary>
    private async Task ReshapeAsync(IColumnTransform transform)
    {
        _file!.Shape.AddTransform(transform);
        await RelayoutAsync();
    }

    private async Task RelayoutAsync()
    {
        var keep = FocalRow;
        RebuildColumns();
        await ReshowAsync(keep);
    }

    // ── Template commands ─────────────────────────────────────────────────

    [RelayCommand]
    private void OpenTemplateThis()
    {
        if (_file is null) return;
        TemplateName        = Path.GetFileNameWithoutExtension(FileName);
        TemplateFolderPath  = Path.GetDirectoryName(FilePath) ?? string.Empty;
        GlobPattern         = "*" + Path.GetExtension(FilePath);
        SelectedScope       = TemplateScope.Folder;
        IsTemplatePopupOpen = true;
    }

    [RelayCommand]
    private void CancelTemplateThis() => IsTemplatePopupOpen = false;

    private bool CanSaveTemplate() =>
        !string.IsNullOrWhiteSpace(TemplateName) &&
        (SelectedScope != TemplateScope.Glob || !string.IsNullOrWhiteSpace(GlobPattern));

    [RelayCommand(CanExecute = nameof(CanSaveTemplate))]
    private void SaveTemplate()
    {
        if (_file is null) return;
        var folder = Path.GetDirectoryName(FilePath) ?? string.Empty;
        var tmpl   = TemplateMatcher.Capture(TemplateName, SelectedScope, folder, GlobPattern.Trim(), _file.Shape);
        _templates.Templates.Add(tmpl);
        _shell.SaveFeatureConfig(_templates);
        IsTemplatePopupOpen = false;
        _shell.ShowNotification(Str.Format("Tabular.Templates.SavedFormat", tmpl.Name));
    }

    /// <summary>Toolbar toggle for the Apply-Template side panel.</summary>
    [RelayCommand]
    private void OpenTemplatePanel()
    {
        if (IsTemplatePanelOpen) { IsTemplatePanelOpen = false; return; }
        IsChooseMode = false;
        RebuildPanelTemplates();
        IsTemplatePanelOpen = true;
    }

    [RelayCommand]
    private void CloseTemplatePanel() => IsTemplatePanelOpen = false;

    [RelayCommand]
    private async Task ApplyTemplate(TemplateItemViewModel? item)
    {
        if (item is null) return;
        if (!item.IsCompatible)
        {
            bool ok = await _shell.ConfirmAsync(
                Str.Get("Tabular.Templates.ApplyIncompatibleTitle"),
                Str.Get("Tabular.Templates.ApplyIncompatibleMessage"));
            if (!ok) return;
        }
        await ApplyTemplateChainAsync(item.Template);
        _pendingChoices.Clear();
        IsChooseMode        = false;
        IsTemplatePanelOpen = false;
    }

    [RelayCommand]
    private void DeleteTemplate(TemplateItemViewModel? item)
    {
        if (item is null) return;
        _templates.Templates.RemoveAll(t => t.Id == item.Template.Id);
        _pendingChoices.RemoveAll(t => t.Id == item.Template.Id);
        _shell.SaveFeatureConfig(_templates);
        RebuildPanelTemplates();
    }

    /// <summary>Replaces the live transform chain with the template's — i.e. loads the file with a
    /// predefined shape — then rebuilds columns and the rows shown.</summary>
    private async Task ApplyTemplateChainAsync(TabularTemplate t)
    {
        if (_file is null) return;
        _file.Shape.ClearTransforms();
        foreach (var tr in TransformSerializer.Deserialize(t.TransformsJson))
            _file.Shape.AddTransform(tr);
        await RelayoutAsync();
    }

    private void RebuildPanelTemplates()
    {
        PanelTemplates.Clear();
        var src = IsChooseMode ? (IEnumerable<TabularTemplate>)_pendingChoices : _templates.Templates;
        foreach (var t in src)
        {
            bool compat = _file is not null &&
                          TemplateMatcher.IsCompatible(t, _file.Shape.RawShape, _file.Shape.RawHeaderCells);
            if (!IsChooseMode && ShowOnlyCompatible && !compat) continue;
            PanelTemplates.Add(new TemplateItemViewModel(t, compat));
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────

    private void BuildBreadcrumb()
    {
        PathBreadcrumb.Clear();
        if (string.IsNullOrEmpty(FilePath)) return;
        try
        {
            var dir = Path.GetDirectoryName(FilePath);
            if (string.IsNullOrEmpty(dir)) return;
            var parts = dir.TrimEnd(Path.DirectorySeparatorChar).Split(Path.DirectorySeparatorChar);
            string acc = string.Empty;
            for (int i = 0; i < parts.Length; i++)
            {
                acc = i == 0 ? parts[i] + Path.DirectorySeparatorChar : Path.Combine(acc, parts[i]);
                PathBreadcrumb.Add(new BreadcrumbStep(parts[i], acc));
            }
            PathBreadcrumb.Add(new BreadcrumbStep(Path.GetFileName(FilePath), FilePath, IsFile: true));
        }
        catch { /* best effort */ }
    }

    public void OpenBreadcrumb(BreadcrumbStep step)
    {
        if (step.IsFile) return;
        _shell.OpenTab("FileSystem", new Dictionary<string, string>
        {
            ["mode"]  = "path",
            ["path"]  = step.FullPath,
            ["label"] = step.Label,
        });
    }

    /// <summary>
    /// Releases the file. The row count is the part that needs care: it runs detached on a thread-pool
    /// thread with the file open for the whole scan, and cancelling it is <i>cooperative</i> — the token
    /// is checked between chunks, so <c>Cancel()</c> returns while the read is still in flight and the
    /// handle is still held. Returning there would mean a disposed view model whose file cannot be
    /// deleted or moved yet, which is exactly what a user gets when they close a tab and then try to
    /// delete the CSV.
    /// <para>
    /// So the cancel is followed by a bounded wait. It is normally over in well under a millisecond (one
    /// chunk), and the timeout is only there so a wedged read cannot hang the caller — this runs on the
    /// UI thread when a tab closes. Waiting cannot deadlock against that thread: the continuation hands
    /// its UI work to <c>RunOnUiAsync</c> without awaiting it, so it completes on the pool either way.
    /// </para>
    /// </summary>
    public void Dispose()
    {
        _windowCts.Cancel();
        _findCts.Cancel();
        _countCts?.Cancel();

        try { _counting?.Wait(TimeSpan.FromSeconds(5)); }
        catch (AggregateException) { /* a cancelled or failed count has nothing left to release */ }

        _file?.Dispose();
    }
}
