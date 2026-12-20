using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Processes.ClientTools;
using Nexaflow.Features.Processes.Models;
using Nexaflow.Features.Processes.Services;
using Nexaflow.Interaction;
using Nexaflow.Localization;

namespace Nexaflow.Features.Processes.ViewModels;

/// <summary>
/// The process list page. Samples the system once a second off the UI thread while the page is on screen — the view says when,
/// through <see cref="OnActivated"/> and <see cref="OnDeactivated"/> — folds each snapshot into its <see cref="ProcessTree"/>,
/// and brings <see cref="Rows"/> to the tree as laid out, in place, so the selection and the expansion survive every tick.
/// Exposes the live picture to the assistant as context and as read and act tools.
/// </summary>
public sealed partial class ProcessesViewModel : ObservableObject, IPageViewModel, IDisposable
{
    private readonly IShellServices _shell;
    private readonly IProcessSource _source;
    private readonly IUiTimer _timer;
    private readonly ProcessTree _tree = new();
    private readonly Dictionary<int, ProcessRowViewModel> _rowsByPid = [];
    private readonly SampleHistory _cpuSamples = new();
    private readonly SampleHistory _memorySamples = new();
    private ProcessOrder _order = ProcessOrder.Default;
    private bool _refreshing;

    /// <summary>The rows shown, in order: a depth-first walk of the tree honouring expansion, or the flat list of matches.</summary>
    public ObservableCollection<ProcessRowViewModel> Rows { get; } = [];

    public IReadOnlyList<string> PriorityClasses => PriorityChoice.Names;

    [ObservableProperty] private string _sortColumn = ProcessOrder.Default.Column;
    [ObservableProperty] private bool _sortAscending = ProcessOrder.Default.Ascending;   // busiest first
    [ObservableProperty] private bool _treeMode = true;   // the tree is the default; its branches start collapsed
    [ObservableProperty] private bool _autoRefreshEnabled = true;
    [ObservableProperty] private ProcessRowViewModel? _selectedRow;

    [ObservableProperty] private string _filterText = "";

    [ObservableProperty] private double _systemCpuPercent;
    [ObservableProperty] private double _memoryLoadPercent;
    [ObservableProperty] private long _totalPhysicalBytes;
    [ObservableProperty] private long _usedPhysicalBytes;
    [ObservableProperty] private int _processCount;
    [ObservableProperty] private IReadOnlyList<double> _cpuHistory = [];
    [ObservableProperty] private IReadOnlyList<double> _memoryHistory = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _hasData;

    /// <summary>The one read a page not yet on screen takes came back with nothing.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _snapshotFailed;

    public ProcessesViewModel(IShellServices shell) : this(shell, new LiveProcessSource()) { }

    public ProcessesViewModel(IShellServices shell, IProcessSource source)
    {
        _shell  = shell;
        _source = source;
        _timer  = shell.CreateUiTimer(TimeSpan.FromSeconds(1), TriggerRefresh);
        Rows.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ShownCount));
        // The once-a-second poll starts when the page is shown — there is no point sampling a page nobody sees. One sample is
        // taken now, off the UI thread, so the page is context-ready even when it is only pinned as an AI context item and never
        // shown; it gives way to any fresher sample a shown page took first.
        LoadBootstrapSnapshot();
    }

    /// <summary>How many processes the list shows — every process, or the matches while it is filtered.</summary>
    public int ShownCount => Rows.Count;

    private void LoadBootstrapSnapshot()
    {
        var task = new LoadProcessSnapshotTask(_source);
        _shell.QueueBackgroundTask(task, onComplete: ok =>
        {
            if (HasData) return;
            if (ok && task.Result is { } snap) ApplySnapshot(snap);
            else SnapshotFailed = true;
        });
    }

    // ── On screen ───────────────────────────────────────────────────────────────────────────────

    /// <summary>The page is on screen: sampling runs, live or once.</summary>
    public void OnActivated()
    {
        if (AutoRefreshEnabled) _timer.Start();
        TriggerRefresh();
    }

    /// <summary>The page left the screen, or its window was minimized: sampling stops.</summary>
    public void OnDeactivated() => _timer.Stop();

    partial void OnAutoRefreshEnabledChanged(bool value)
    {
        if (value) { _timer.Start(); TriggerRefresh(); }
        else _timer.Stop();
    }

    partial void OnTreeModeChanged(bool value) => Relay();

    partial void OnFilterTextChanged(string value)
    {
        // Typing in the box takes the list back from the assistant: a "?" query or a pinned set must not go on filtering
        // underneath words the user is now writing.
        if (!_suppressFilterReset) _filter = ProcessFilter.Typed(value);
        Relay();
    }

    [RelayCommand]
    private void RefreshNow() => TriggerRefresh();

    [RelayCommand]
    private void ClearFilter() => FilterText = "";

    [RelayCommand]
    private void ExpandAll() => SetAllExpanded(true);

    [RelayCommand]
    private void CollapseAll() => SetAllExpanded(false);

    private void SetAllExpanded(bool expanded)
    {
        foreach (var row in _rowsByPid.Values) row.IsExpanded = expanded;
        Relay();
    }

    private void TriggerRefresh() => _ = ReadAgainAsync();

    /// <summary>Samples the processes now and shows them, unless a sample is already being taken; completes when it has.</summary>
    internal async Task ReadAgainAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var snap = await Task.Run(_source.Snapshot);
            ApplySnapshot(snap);
        }
        catch { /* a sampling hiccup must not stop the loop */ }
        finally { _refreshing = false; }
    }

    // ── Reconcile (UI thread) ─────────────────────────────────────────────────────────────────────

    /// <summary>Folds a fresh snapshot into the rows without clearing them — internal so tests drive it without the timer.</summary>
    internal void ApplySnapshot(ProcessSnapshot snap)
    {
        var change = _tree.Take(snap);
        foreach (var pid in change.Gone) _rowsByPid.Remove(pid);
        foreach (var pid in change.Fresh) _rowsByPid[pid] = new ProcessRowViewModel(pid);

        foreach (var sample in _tree.Samples)
        {
            var row = _rowsByPid[sample.Pid];
            row.Update(sample);
            row.HasChildren = _tree.HasChildren(sample.Pid);
        }

        Relay();
        UpdateGauges(snap);
        if (!HasData) HasData = true;
    }

    /// <summary>Lays the tree out again — after a sample, a sort, a filter or a branch opening — and brings the rows to it.</summary>
    private void Relay()
    {
        if (_tree.Count == 0) return;
        var places = _tree.Lay(TreeMode, _filter, _order, pid => _rowsByPid[pid].IsExpanded);
        var rows = new List<ProcessRowViewModel>(places.Count);
        foreach (var place in places)
        {
            var row = _rowsByPid[place.Pid];
            row.Depth = place.Depth;
            rows.Add(row);
        }
        Rows.SyncTo(rows);
    }

    private void UpdateGauges(ProcessSnapshot snap)
    {
        SystemCpuPercent   = snap.SystemCpuPercent;
        MemoryLoadPercent  = snap.MemoryLoadPercent;
        TotalPhysicalBytes = snap.TotalPhysicalBytes;
        UsedPhysicalBytes  = snap.UsedPhysicalBytes;
        ProcessCount       = snap.Processes.Count;

        _cpuSamples.Push(snap.SystemCpuPercent);
        _memorySamples.Push(snap.MemoryLoadPercent);
        CpuHistory    = _cpuSamples.Values;
        MemoryHistory = _memorySamples.Values;
    }

    // ── Sorting (a header click) ──────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void SortBy(string column)
    {
        if (string.IsNullOrEmpty(column)) return;
        _order = _order.By(column);
        SortColumn    = _order.Column;
        SortAscending = _order.Ascending;
        Relay();
    }

    // ── Expansion ─────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void ToggleExpand(ProcessRowViewModel? row)
    {
        if (row is null || !row.HasChildren) return;
        row.IsExpanded = !row.IsExpanded;
        Relay();
    }

    /// <summary>Opens <paramref name="row"/>'s branch, or — open already, or a leaf — steps into its first child.</summary>
    [RelayCommand]
    private void ExpandOrEnter(ProcessRowViewModel? row)
    {
        if (row is null || !TreeMode || IsFilterActive) return;
        if (row.HasChildren && !row.IsExpanded) { row.IsExpanded = true; Relay(); return; }
        var index = Rows.IndexOf(row);
        if (row.IsExpanded && index + 1 < Rows.Count && Rows[index + 1].Depth > row.Depth) SelectedRow = Rows[index + 1];
    }

    /// <summary>Closes <paramref name="row"/>'s branch, or — closed already, or a leaf — steps out to its parent.</summary>
    [RelayCommand]
    private void CollapseOrLeave(ProcessRowViewModel? row)
    {
        if (row is null || !TreeMode || IsFilterActive) return;
        if (row.HasChildren && row.IsExpanded) { row.IsExpanded = false; Relay(); return; }
        if (_tree.ParentOf(row.Pid) is { } parent && _rowsByPid.TryGetValue(parent, out var up)) SelectedRow = up;
    }

    private bool IsFilterActive => _filter.IsActive;

    // ── Actions ───────────────────────────────────────────────────────────────────────────────────

    [RelayCommand]
    private void ViewDetails(ProcessRowViewModel? row)
    {
        if (row is null) return;
        _shell.OpenTab(ProcessDetailPageRegistration.StaticPageKind,
            new Dictionary<string, string> { ["pid"] = row.Pid.ToString() });
    }

    [RelayCommand] private Task Kill(ProcessRowViewModel? row)     => ConfirmKill(row, tree: false);
    [RelayCommand] private Task KillTree(ProcessRowViewModel? row) => ConfirmKill(row, tree: true);

    private async Task ConfirmKill(ProcessRowViewModel? row, bool tree)
    {
        if (row is null) return;
        var (title, body) = ProcessWords.KillQuestion(row.Name, row.Pid, tree);
        if (!await _shell.ConfirmAsync(title, body)) return;

        await ProcessActions.KillAsync(_shell, row.Pid, row.Name, tree);
        TriggerRefresh();
    }

    [RelayCommand]
    private void OpenLocation(ProcessRowViewModel? row)
    {
        if (row is null) return;
        var path = string.IsNullOrWhiteSpace(row.Path) ? _source.ReadDetail(row.Pid)?.Path : row.Path;
        var dir  = string.IsNullOrWhiteSpace(path) ? null : System.IO.Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir))
        {
            _shell.ShowError(Str.Format("Processes.Error.CannotLocateImageFormat", row.Name));
            return;
        }
        _shell.OpenTab("FileSystem", new Dictionary<string, string>
        {
            ["mode"]  = "path",
            ["path"]  = dir,
            ["label"] = row.Name,
        });
    }

    [RelayCommand]
    private async Task CopyDetails(ProcessRowViewModel? row)
    {
        if (row?.Sample is not { } sample) return;
        await CopyAsync(ProcessWords.Details(sample));
    }

    [RelayCommand] private async Task CopyName(ProcessRowViewModel? row) { if (row is not null) await CopyAsync(row.Name); }
    [RelayCommand] private async Task CopyPid(ProcessRowViewModel? row)  { if (row is not null) await CopyAsync(row.Pid.ToString()); }

    [RelayCommand]
    private async Task CopyPath(ProcessRowViewModel? row)
    {
        if (row is null) return;
        if (string.IsNullOrWhiteSpace(row.Path)) { _shell.ShowError(Str.Format("Processes.Error.NoImagePathFormat", row.Name)); return; }
        await CopyAsync(row.Path);
    }

    private Task CopyAsync(string text) => _shell.Clipboard.WriteAsync(ComposedPayload.OfText(text));

    // ── Hooks the assistant's tools use ───────────────────────────────────────────────────────────

    internal ProcessTree Tree => _tree;

    internal IReadOnlyList<ProcessRowViewModel> RowsSnapshot() => _rowsByPid.Values.ToList();
    internal ProcessRowViewModel? FindByPid(int pid) => _rowsByPid.GetValueOrDefault(pid);

    internal ProcessRowViewModel? FindByNameOrPid(string query)
    {
        var q = query.Trim();
        var isId = int.TryParse(q, out var pid);
        if (isId && _rowsByPid.TryGetValue(pid, out var byPid)) return byPid;
        // A number is an id: part of a name would let an id that has gone act on some other process.
        return _rowsByPid.Values.FirstOrDefault(r => r.Name.Equals(q, StringComparison.OrdinalIgnoreCase))
            ?? _rowsByPid.Values.FirstOrDefault(r =>
                   (!isId && r.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) ||
                   $"{q}.exe".Equals(r.Name, StringComparison.OrdinalIgnoreCase));
    }

    internal ProcessDetail? ReadDetail(int pid) => _source.ReadDetail(pid);

    internal async Task<ProcessActionOutcome> KillByToolAsync(int pid, bool tree)
    {
        var name = FindByPid(pid)?.Name ?? $"PID {pid}";
        var outcome = await ProcessActions.KillAsync(_shell, pid, name, tree);
        TriggerRefresh();
        return outcome;
    }

    internal async Task<ProcessActionOutcome> SetPriorityByToolAsync(int pid, string priority)
    {
        var name = FindByPid(pid)?.Name ?? $"PID {pid}";
        var outcome = await ProcessActions.SetPriorityAsync(_shell, pid, name, priority);
        TriggerRefresh();
        return outcome;
    }

    // ── IPageViewModel ─────────────────────────────────────────────────────────────────────────────

    public string GetContext() =>
        HasData        ? ProcessWords.ListContext(_tree, SystemCpuPercent, MemoryLoadPercent)
        : SnapshotFailed ? "Running processes: they could not be read."
        :                  "Running processes: still gathering…";

    public bool IsContextReady => HasData || SnapshotFailed;

    public IReadOnlyList<IClientTool> GetClientTools() => ProcessTools.For(this);

    public string? GetSecurityContext() => "running-processes";

    public ContextSecurityRisk GetContextSecurityRisk() => ContextSecurityRisk.High;

    public void Dispose()
    {
        _timer.Dispose();
        (_source as IDisposable)?.Dispose();
    }
}
