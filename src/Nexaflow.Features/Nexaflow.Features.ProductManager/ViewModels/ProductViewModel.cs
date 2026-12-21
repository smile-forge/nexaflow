using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.ProductManager.ClientTools;
using Nexaflow.Features.ProductManager.Model;
using Nexaflow.Features.ProductManager.Services;
using Nexaflow.Interaction;
using Nexaflow.IO.Common;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.ViewModels;

/// <summary>
/// The Product page: a zoomable sunburst of the product tree beside a details pane for the part of it in focus. The live
/// <b>Current</b> version is editable; <b>snapshots</b> (committed in the export folder) are frozen. What the page shows of
/// the product is asked of its <see cref="ProductEditing"/>, which also makes every change; this holds what is on screen —
/// the focus, the rows, which card is open — and the questions the shell asks before a change.
/// </summary>
public partial class ProductViewModel : ObservableObject, IPageViewModel, IDisposable
{
    /// <summary>The id the sunburst's centre and the restructure tree's top row go by when they stand for the product.</summary>
    public const string ProductRootSentinel = ProductEditing.RootSentinel;

    private readonly ProductEditing _product;
    private readonly IShellServices _shell;
    private readonly IFileWatch? _watch;
    private readonly IFileWatch? _integrityWatch;
    private IReadOnlyList<IClientTool>? _tools;

    /// <summary>Set while the page fills its own fields from the model, so their change handlers do not write them back.</summary>
    private bool _filling;

    public string ProductRoot => _product.Root;

    [ObservableProperty] private string _productName = Str.Get("ProductManager.Page.Title");
    [ObservableProperty] private string? _focusedNodeId;
    [ObservableProperty] private ProductArc? _sunburstRoot;
    [ObservableProperty] private bool _hasNodes;

    // ── Details: the scope's summary ─────────────────────────────────────────
    [ObservableProperty] private string _headerTitle = string.Empty;
    [ObservableProperty] private string _caption = string.Empty;
    [ObservableProperty] private string _versionInfoLine = string.Empty;
    [ObservableProperty] private bool _showVersionInfo;        // only for a (read-only) snapshot
    [ObservableProperty] private bool _hasNeedsAttention;      // the section folds away when nothing is faulted

    /// <summary>How the leaves in scope split by status — the stacked bar under the title.</summary>
    [ObservableProperty] private ProductAggregator.StatusCount _scopeCount = new(0, 0, 0, 0);

    public ObservableCollection<AttentionRow> NeedsAttention { get; } = [];

    // ── Details: the node in focus (edited on Current only) ──────────────────
    [ObservableProperty] private bool _isNodeSelected;

    /// <summary>True at the product root — where a node shows its properties, the root shows count tiles.</summary>
    [ObservableProperty] private bool _isRootSelected = true;

    [ObservableProperty] private string _detailTitle = string.Empty;
    [ObservableProperty] private string _detailDescription = string.Empty;
    [ObservableProperty] private Status _detailStatus = Status.Should;
    [ObservableProperty] private string _detailNote = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNodeSnaplinks))]
    private int _nodeSnaplinkCount;

    /// <summary>True when the node in focus has children: its status is rolled up from theirs and cannot be set.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCycleStatus))]
    private bool _isStatusDerived;

    public bool HasNodeSnaplinks => NodeSnaplinkCount > 0;

    /// <summary>The status pill cycles only on a leaf of the editable version.</summary>
    public bool CanCycleStatus => IsEditable && !IsStatusDerived;

    public ObservableCollection<ConcernBox> ConcernBoxes { get; } = [];
    public ObservableCollection<SnaplinkRow> Snaplinks { get; } = [];
    public ObservableCollection<string> AddableConcerns { get; } = [];

    /// <summary>Whether the node lacks any of the product's concerns — what "+ concern" offers.</summary>
    public bool HasAddableConcerns => AddableConcerns.Count > 0;

    // ── The snaplinks card — shared by the concern boxes and the node's properties ──
    private SnaplinkEditTarget? _editTarget;
    [ObservableProperty] private bool _concernSnaplinksVisible;
    [ObservableProperty] private string _concernSnaplinksTitle = string.Empty;
    public ObservableCollection<SnaplinkRow> ConcernSnaplinkRows { get; } = [];
    [ObservableProperty] private SnaplinkPickerViewModel? _picker;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewSnaplinkUrl))]
    private string _newSnaplinkUrl = string.Empty;

    public bool HasNewSnaplinkUrl => !string.IsNullOrWhiteSpace(NewSnaplinkUrl);

    // ── The restructure card — the whole tree, dragged to re-parent ──────────
    [ObservableProperty] private bool _restructureVisible;
    public ObservableCollection<RestructureNode> RestructureRoots { get; } = [];

    // ── Integrity — the broken-snaplink count; the list and the scan live on the Integrity page ──
    [ObservableProperty] private int _integrityIssueCount;
    [ObservableProperty] private string _integrityCheckedLine = Str.Get("ProductManager.Detail.Integrity.NeverValidated");

    /// <summary>Count tiles for the product root. Open-ended — another metric is another tile.</summary>
    public ObservableCollection<CountWidget> RootWidgets { get; } = [];
    private CountWidget? _integrityWidget;

    // ── Versions (Current = live and editable; the rest committed, read-only snapshots) ──
    public ObservableCollection<string> Versions { get; } = [];
    [ObservableProperty] private string _selectedVersion = ProductStore.CurrentVersion;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCycleStatus))]
    [NotifyPropertyChangedFor(nameof(CanDeleteSnapshot))]
    private bool _isEditable = true;

    /// <summary>Only a snapshot can be deleted, and only while one is shown.</summary>
    public bool CanDeleteSnapshot => !IsEditable;

    // ── The take-snapshot card ───────────────────────────────────────────────
    [ObservableProperty] private bool _takeSnapshotVisible;
    [ObservableProperty] private string _newSnapshotVersion = string.Empty;

    // ── The settings card (export folder and concern vocabulary) ─────────────
    [ObservableProperty] private bool _settingsVisible;
    [ObservableProperty] private string _settingsExportDir = string.Empty;
    [ObservableProperty] private string _newSettingsConcern = string.Empty;
    public ObservableCollection<ConcernDefRow> SettingsConcerns { get; } = [];

    /// <summary>
    /// This page's hold on the product's live state — the tree loaded once and watched, the knowledge graph kept warm —
    /// shared with every other Product surface on the same root and released when the last of them closes.
    /// </summary>
    private readonly ProductSession _session;

    /// <summary>
    /// What the graph is doing, when it is doing something: missing and being built, or stale and being brought up to date.
    /// Null the rest of the time — a banner on every page open would stop being read.
    /// </summary>
    [ObservableProperty] private string? _graphBanner;

    public ProductViewModel(ProductStore store, ProductGit git, string root, IShellServices shell)
    {
        _product = new ProductEditing(store, git, root);
        _shell   = shell;
        Load();

        // Only the live tree is watched — snapshots do not change — and a change that is this page's own save is not one.
        _watch = shell.WatchFile(store.TreeFilePath, () =>
        {
            if (SelectedVersion == ProductStore.CurrentVersion && !_product.IsOwnWrite()) Load();
        });
        // The Integrity page rewrites integrity.json after a scan or a repair — keep the root's tile honest.
        _integrityWatch = shell.WatchFile(store.IntegrityFilePath, LoadIntegritySummary);

        // Opening the page is what puts the graph in memory and, if it is missing or behind, starts fixing that.
        _session = ProductSession.Open(shell, root);
        _session.GraphStatusChanged += OnGraphStatusChanged;
        GraphBanner = _session.GraphStatus;
    }

    [RelayCommand] private void Refresh() => Load();

    private void Load()
    {
        _product.Load(SelectedVersion);
        if (_product.Version != SelectedVersion) Quietly(() => SelectedVersion = _product.Version);   // the snapshot went

        IsEditable  = _product.IsEditable;
        ProductName = _product.ProductName;
        SyncVersions();
        if (FocusedNodeId is not null && !_product.Contains(FocusedNodeId)) FocusedNodeId = null;
        RebuildAll();
        LoadIntegritySummary();
    }

    // ── Integrity: the count tile, and the page that owns the scan ───────────

    /// <summary>Reads the last saved report — a cheap file read, so the root's tile never waits on a scan.</summary>
    private void LoadIntegritySummary()
    {
        var report = _product.Store.LoadIntegrity();
        IntegrityIssueCount = report?.IssueCount ?? 0;
        IntegrityCheckedLine = report?.Generated is { } g && DateTime.TryParse(g, out var when)
            ? Str.Format("ProductManager.Detail.Integrity.LastValidatedFormat", when, report.ScannedSnaplinks)
            : Str.Get("ProductManager.Detail.Integrity.NeverValidated");

        if (_integrityWidget is null)
        {
            _integrityWidget = new CountWidget("🔗", Str.Get("ProductManager.Detail.Widget.IntegrityIssues"), IntegrityIssueCount, OpenIntegrity);
            RootWidgets.Add(_integrityWidget);
        }
        else _integrityWidget.Count = IntegrityIssueCount;
    }

    /// <summary>⋮ → Validate snaplinks, and the root's integrity tile: the Integrity page, which scans off the UI thread.</summary>
    [RelayCommand]
    private void OpenIntegrity() =>
        _shell.OpenTab(ProductIntegrityTabRegistration.StaticPageKind, new Dictionary<string, string> { ["path"] = ProductRoot });

    /// <summary>⋮ → Generate graph: builds the product ⊕ code knowledge graph on the shell's background queue, then opens it.</summary>
    [RelayCommand]
    private void GenerateGraph()
    {
        var task = new BuildGraphTask(_product.State, ProductRoot);
        _shell.QueueBackgroundTask(task, ok =>
        {
            if (ok) _shell.OpenTab(Graph.GraphViewerTabRegistration.StaticPageKind, new Dictionary<string, string> { ["path"] = task.GraphFilePath });
        });
    }

    /// <summary>⋮ → Open graph: the existing graph, without rebuilding it — built first only when there is none.</summary>
    [RelayCommand]
    [LocalDiskOnly("the product graph's file in the product's repository, a checkout on this disk")]
    private void OpenGraph()
    {
        if (File.Exists(_product.Store.GraphFilePath))
            _shell.OpenTab(Graph.GraphViewerTabRegistration.StaticPageKind, new Dictionary<string, string> { ["path"] = _product.Store.GraphFilePath });
        else
            GenerateGraph();
    }

    /// <summary>["Current", …snapshots] — refilled only when the set changes, keeping a valid selection.</summary>
    private void SyncVersions()
    {
        var desired = _product.Versions();
        if (Versions.SequenceEqual(desired)) return;

        Quietly(() =>
        {
            Versions.SyncTo(desired);
            if (!Versions.Contains(SelectedVersion)) SelectedVersion = ProductStore.CurrentVersion;
        });
    }

    partial void OnSelectedVersionChanged(string value)
    {
        if (_filling) return;
        FocusedNodeId = null;   // a different tree: start at its product root
        Load();
    }

    // ── Snapshots and settings ───────────────────────────────────────────────

    [RelayCommand]
    private void ShowTakeSnapshot()
    {
        NewSnapshotVersion = string.Empty;
        TakeSnapshotVisible = true;
    }

    [RelayCommand] private void CancelTakeSnapshot() => TakeSnapshotVisible = false;

    [RelayCommand]
    private void ConfirmTakeSnapshot()
    {
        if (TakeSnapshotAs(NewSnapshotVersion) is { } error) _shell.ShowError(error);
    }

    /// <summary>Takes the snapshot and opens it; the reason it could not be taken, or null once it is.</summary>
    internal string? TakeSnapshotAs(string version)
    {
        var outcome = _product.TakeSnapshot(version, DateTime.Now);
        if (outcome.Error is { } error) return error;

        TakeSnapshotVisible = false;
        _shell.ShowNotification(outcome.Notice!);
        SyncVersions();
        SelectedVersion = version.Trim();   // open the new (read-only) snapshot
        return null;
    }

    /// <summary>Runs <paramref name="act"/> on the UI thread, where the page is changed from.</summary>
    internal Task RunOnUiAsync(Action act) => _shell.RunOnUiAsync(act);

    [RelayCommand]
    private void ShowSettings()
    {
        SettingsExportDir = _product.ExportDir;
        NewSettingsConcern = string.Empty;
        SettingsConcerns.Clear();
        foreach (var c in _product.ConcernVocabulary())
            SettingsConcerns.Add(new ConcernDefRow(c.Name, c.IsDefault, c.RequiresSnaplink, RemoveSettingsConcern));
        SettingsVisible = true;
    }

    [RelayCommand] private void CancelSettings() => SettingsVisible = false;

    [RelayCommand]
    private void AddSettingsConcern()
    {
        var name = NewSettingsConcern.Trim();
        if (name.Length == 0 || SettingsConcerns.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))) return;
        SettingsConcerns.Add(new ConcernDefRow(name, false, false, RemoveSettingsConcern));
        NewSettingsConcern = string.Empty;
    }

    private void RemoveSettingsConcern(ConcernDefRow row) => SettingsConcerns.Remove(row);

    [RelayCommand]
    private void ConfirmSettings()
    {
        if (!_product.SaveSettings(SettingsExportDir, SettingsConcerns.Select(r => r.ToDef())))
        {
            _shell.ShowError(Str.Get("ProductManager.Error.EnterExportFolder"));
            return;
        }
        SettingsVisible = false;
        Quietly(() => SelectedVersion = ProductStore.CurrentVersion);
        Load();
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSnapshot))]
    private async Task DeleteSnapshot()
    {
        var version = SelectedVersion;
        if (version == ProductStore.CurrentVersion) { _shell.ShowError(Str.Get("ProductManager.Error.CurrentNotSnapshot")); return; }
        if (!await ConfirmDeleteAsync(Str.Get("ProductManager.Dialog.DeleteSnapshot"),
                Str.Format("ProductManager.Dialog.DeleteSnapshotPromptFormat", version, _product.ExportDir)))
            return;

        _product.DeleteSnapshot(version);
        Quietly(() => SelectedVersion = ProductStore.CurrentVersion);
        Load();
    }

    partial void OnIsEditableChanged(bool value) => DeleteSnapshotCommand.NotifyCanExecuteChanged();

    // ── Navigation ───────────────────────────────────────────────────────────

    /// <summary>A click on an arc focuses its node.</summary>
    public void OnArcClicked(string id)
    {
        if (id != ProductRootSentinel) NavigateTo(id);
    }

    /// <summary>A click on the centre goes up a level.</summary>
    public void OnCentreClicked()
    {
        if (FocusedNodeId is null) return;
        NavigateTo(_product.Node(FocusedNodeId)?.Parent);
    }

    /// <summary>Raised as the focus path changes, so the page registration rebuilds the tab's breadcrumb bar. Each segment is
    /// (Label, NodeId); NodeId is null for the product root.</summary>
    public event Action<IReadOnlyList<(string Label, string? NodeId)>>? NavigationChanged;

    /// <summary>The path from the product down to the focus, for the registration's first breadcrumbs.</summary>
    public IReadOnlyList<(string Label, string? NodeId)> CurrentPath { get; private set; } = [];

    /// <summary>A deep link: the Integrity page or a search result asks this tab to focus a node.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (pageParams.TryGetValue("node", out var nodeId) && !string.IsNullOrWhiteSpace(nodeId)) NavigateTo(nodeId);
    }

    /// <summary>Focuses a node (null = the product root).</summary>
    public void NavigateTo(string? nodeId)
    {
        FocusedNodeId = nodeId;
        RebuildAll();
    }

    /// <summary>Moves the page to the node when there is one with that id, as a click on an arc or an attention row does.</summary>
    internal bool TryShowNode(string? nodeId)
    {
        if (nodeId is null || !_product.Contains(nodeId)) return false;
        NavigateTo(nodeId);
        return true;
    }

    [RelayCommand] private void NavigateToNode(string? id) { if (id is not null) NavigateTo(id); }

    private void PublishPath()
    {
        CurrentPath = ProductScope.PathTo(_product.State, ProductName, FocusedNodeId);
        NavigationChanged?.Invoke(CurrentPath);
    }

    // ── Rebuild ──────────────────────────────────────────────────────────────

    private void RebuildAll()
    {
        HasNodes = _product.State.Nodes.Count > 0;
        SunburstRoot = ProductSunburst.Build(_product.State, ProductName, FocusedNodeId);
        BuildDetail();
    }

    private void BuildDetail() => Quietly(() =>
    {
        var node = _product.Node(FocusedNodeId);
        IsNodeSelected = node is not null;
        IsRootSelected = node is null;

        HeaderTitle = node?.Title ?? ProductName;
        PublishPath();

        ScopeCount = ProductScope.Breakdown(_product.State, FocusedNodeId);
        Caption = Str.Format("ProductManager.Detail.CaptionFormat",
            ScopeCount.Percent, ScopeCount.Done, ScopeCount.Should, ScopeCount.Faulted, ScopeCount.Shouldnt);

        RefreshAttention();

        var snapshot = _product.Snapshot;
        ShowVersionInfo = snapshot is not null;
        VersionInfoLine = snapshot is null ? string.Empty
            : snapshot.Tag is null
                ? Str.Format("ProductManager.Detail.SnapshotFormat", snapshot.Date)
                : Str.Format("ProductManager.Detail.SnapshotTaggedFormat", snapshot.Date, snapshot.Tag);

        DetailTitle       = node?.Title       ?? string.Empty;
        DetailDescription = node?.Description ?? string.Empty;
        DetailNote        = node?.Note        ?? string.Empty;

        // A parent's status is rolled up from its children; a leaf's is its own. Either way the pill leaves out this node's
        // own concerns — they are their own boxes (where the sunburst's arc bundles them in).
        IsStatusDerived = node is not null && _product.HasChildren(FocusedNodeId!);
        DetailStatus = node is null ? Status.Should : ProductAggregator.DerivedStatusExcludingConcerns(_product.State, FocusedNodeId!);

        ConcernBoxes.Clear();
        foreach (var link in node?.Concerns ?? [])
            ConcernBoxes.Add(new ConcernBox(link, IsEditable, SaveAndRollup, RemoveConcernBox, EditConcernSnaplinks));

        // These rows feed the property panel's 🔗 menu (open only) — adding and removing go through the snaplinks card.
        Snaplinks.Clear();
        foreach (var link in node?.Snaplinks ?? [])
            Snaplinks.Add(new SnaplinkRow(link, _product.Save, _ => { }, r => OpenSnaplink(r.Model)));
        NodeSnaplinkCount = Snaplinks.Count;

        AddableConcerns.SyncTo(node is null ? [] : _product.AddableConcerns(FocusedNodeId!));
        OnPropertyChanged(nameof(HasAddableConcerns));
    });

    private void RefreshAttention()
    {
        NeedsAttention.SyncTo([.. ProductScope.NeedsAttention(_product.State, FocusedNodeId).Select(AttentionRow.Of)]);
        HasNeedsAttention = NeedsAttention.Count > 0;
    }

    // ── Editing the node in focus (Current only) ─────────────────────────────

    partial void OnDetailTitleChanged(string value)
    {
        if (!EditFocused(n => n.Title = value)) return;
        HeaderTitle = value;
        SunburstRoot = ProductSunburst.Build(_product.State, ProductName, FocusedNodeId);
        PublishPath();
    }

    partial void OnDetailDescriptionChanged(string value) => EditFocused(n => n.Description = NullIfBlank(value));

    partial void OnDetailNoteChanged(string value)
    {
        if (EditFocused(n => n.Note = NullIfBlank(value))) Quietly(RefreshAttention);
    }

    partial void OnDetailStatusChanged(Status value)
    {
        if (EditFocused(n => n.Status = value)) RebuildAll();
    }

    /// <summary>Click-to-cycle the focused leaf's status (should → shouldn't → done → faulted).</summary>
    [RelayCommand]
    private void CycleDetailStatus()
    {
        if (CanCycleStatus) DetailStatus = StatusInfo.Next(DetailStatus);
    }

    private bool EditFocused(Action<ProductNode> edit) => !_filling && FocusedNodeId is not null && _product.Edit(FocusedNodeId, edit);

    // ── Concerns ─────────────────────────────────────────────────────────────

    /// <summary>Saves, and redraws the sunburst — a rolled-up status depends on the concerns' at every level.</summary>
    private void SaveAndRollup()
    {
        _product.Save();
        SunburstRoot = ProductSunburst.Build(_product.State, ProductName, FocusedNodeId);
    }

    [RelayCommand]
    private void AddConcern(string? name)
    {
        if (FocusedNodeId is not null && _product.AddConcern(FocusedNodeId, name)) RebuildAll();
    }

    private void RemoveConcernBox(ConcernBox box)
    {
        if (FocusedNodeId is not null && _product.RemoveConcern(FocusedNodeId, box.Model)) RebuildAll();
    }

    // ── The snaplinks card (shared: concern boxes and the node's properties) ──

    /// <summary>What the snaplinks card is editing — a concern's links or a node's — as a get/set of the list plus a refresh of
    /// whatever opened the card.</summary>
    private sealed class SnaplinkEditTarget(Func<List<Snaplink>?> get, Action<List<Snaplink>?> set, Action refresh)
    {
        public IReadOnlyList<Snaplink> List => get() ?? [];
        public void Add(Snaplink link) { var l = get() ?? []; l.Add(link); set(l); }
        public void Remove(Snaplink link) { var l = get(); l?.Remove(link); set(l is { Count: > 0 } ? l : null); }
        public void Refresh() => refresh();
    }

    private void OpenSnaplinkEditor(string title, SnaplinkEditTarget target)
    {
        _editTarget = target;
        ConcernSnaplinksTitle = title;
        Picker = new SnaplinkPickerViewModel(ProductRoot);
        NewSnaplinkUrl = string.Empty;
        RebuildConcernSnaplinkRows();
        ConcernSnaplinksVisible = true;
    }

    private void EditConcernSnaplinks(ConcernBox box)
        => OpenSnaplinkEditor(Str.Format("ProductManager.Snaplinks.TitleFormat", box.Tag),
            new SnaplinkEditTarget(() => box.Model.Snaplinks, v => box.Model.Snaplinks = v, box.RefreshSnaplinks));

    /// <summary>Opens the snaplinks card on the focused node's own attachments (the property panel's 🔗).</summary>
    [RelayCommand]
    private void EditNodeSnaplinks()
    {
        if (!IsEditable || _product.Node(FocusedNodeId) is not { } node) return;
        OpenSnaplinkEditor(Str.Format("ProductManager.Snaplinks.AttachmentsTitleFormat", node.Title),
            new SnaplinkEditTarget(() => node.Snaplinks, v => node.Snaplinks = v, BuildDetail));
    }

    [RelayCommand] private void CloseConcernSnaplinks() => ConcernSnaplinksVisible = false;

    private void RebuildConcernSnaplinkRows()
    {
        ConcernSnaplinkRows.Clear();
        foreach (var l in _editTarget?.List ?? [])
            ConcernSnaplinkRows.Add(new SnaplinkRow(l, _product.Save, RemoveConcernSnaplink, r => OpenSnaplink(r.Model)));
    }

    /// <summary>Adds what is chosen in the picker to the links being edited.</summary>
    [RelayCommand]
    private void AddPickedSnaplink()
    {
        if (IsEditable && Picker?.BuildSelectedLink() is { } link) AddEditedSnaplink(link);
    }

    /// <summary>Opens a snaplink's target in a new tab (markdown or code), or hands a URL to the shell.</summary>
    public void OpenSnaplink(Snaplink link)
    {
        if (link.Type == "url")
        {
            if (!string.IsNullOrWhiteSpace(link.Target)) _shell.HandleObject(link.Target!);
            return;
        }
        if (string.IsNullOrWhiteSpace(link.Doc)) return;

        var p = new Dictionary<string, string> { ["path"] = Path.IsPathRooted(link.Doc) ? link.Doc : Path.Combine(ProductRoot, link.Doc) };
        if (link.Type == "code")
        {
            if (!string.IsNullOrWhiteSpace(link.Ast)) p["ast"] = link.Ast!;
            _shell.OpenTab("Code", p);
        }
        else
        {
            if (link.TitlePath is { Count: > 0 } tp) p["heading"] = string.Join(">", tp);
            _shell.OpenTab("Writing", p);
        }
    }

    [RelayCommand] private void OpenSnaplinkRow(SnaplinkRow? row) { if (row is not null) OpenSnaplink(row.Model); }

    private void RemoveConcernSnaplink(SnaplinkRow row)
    {
        if (!IsEditable || _editTarget is null) return;
        _editTarget.Remove(row.Model);
        _product.Save();
        RebuildConcernSnaplinkRows();
        _editTarget.Refresh();
    }

    /// <summary>Adds the URL typed (or dropped) on the Link URL tab as a snaplink, then clears the field.</summary>
    [RelayCommand]
    private void AddConcernUrl()
    {
        if (!IsEditable || !HasNewSnaplinkUrl) return;
        AddEditedSnaplink(new Snaplink { Type = "url", Target = NewSnaplinkUrl.Trim(), Status = Status.Should });
        NewSnaplinkUrl = string.Empty;
    }

    /// <summary>The Link URL tab's drop box: fills the field with what was dropped.</summary>
    public void SetDroppedUrl(string url)
    {
        if (!string.IsNullOrWhiteSpace(url)) NewSnaplinkUrl = url.Trim();
    }

    private SnaplinkUrlDropTarget? _urlDrops;

    /// <summary>What the Link URL tab's box takes drops with.</summary>
    public IDropTarget UrlDrops => _urlDrops ??= new SnaplinkUrlDropTarget(SetDroppedUrl);

    private void AddEditedSnaplink(Snaplink link)
    {
        if (_editTarget is null) return;
        _editTarget.Add(link);
        _product.Save();
        RebuildConcernSnaplinkRows();
        _editTarget.Refresh();
    }

    // ── The tree (Current only; from the sunburst's menu, the empty state and the restructure card) ──

    private Task<bool> ConfirmDeleteAsync(string title, string prompt)
        => _shell.ConfirmAsync(title, prompt, Str.Get("ProductManager.Dialog.Delete"), Str.Get("ProductManager.Dialog.Cancel"));

    /// <summary>Asks for a title, then adds a node under <paramref name="parentId"/> (null: top level).</summary>
    [RelayCommand]
    public void AddChild(string? parentId)
    {
        if (!IsEditable) return;
        _shell.ShowPrompt(Str.Get("ProductManager.Dialog.NewNode"), Str.Get("ProductManager.Dialog.NodeTitleLabel"), string.Empty,
            title => { if (_product.AddNode(parentId, title) is not null) RebuildAll(); },
            () => { });
    }

    [RelayCommand]
    public void RenameNode(string id)
    {
        if (!IsEditable || _product.Node(id) is not { } node) return;
        _shell.ShowPrompt(Str.Get("ProductManager.Dialog.RenameNode"), Str.Get("ProductManager.Dialog.NodeTitleLabel"), node.Title,
            title => { if (_product.Rename(id, title)) RebuildAll(); },
            () => { });
    }

    /// <summary>Sets a status from the sunburst's menu, cascading it down the subtree.</summary>
    public void SetNodeStatus(string id, Status status)
    {
        if (_product.SetStatus(id, status)) RebuildAll();
    }

    [RelayCommand]
    private async Task DeleteNode(string id)
    {
        if (!IsEditable || id == ProductRootSentinel || _product.Node(id) is not { } node) return;
        if (!await ConfirmDeleteAsync(Str.Get("ProductManager.Dialog.DeleteNode"),
                Str.Format("ProductManager.Dialog.DeleteNodePromptFormat", node.Title)))
            return;

        var parent = node.Parent;
        if (!_product.DeleteSubtree(id)) return;
        if (FocusedNodeId is not null && !_product.Contains(FocusedNodeId))
            FocusedNodeId = _product.Contains(parent) ? parent : null;
        RebuildAll();
        if (RestructureVisible) BuildRestructure();
    }

    public bool CanPromoteNode(string id) => _product.CanPromote(id);
    public bool CanDemoteNode(string id)  => _product.CanDemote(id);

    /// <summary>Outdent: the node becomes a sibling of its parent.</summary>
    public void PromoteNode(string id) { if (_product.Promote(id)) RebuildAll(); }

    /// <summary>Indent: the node moves under its previous sibling.</summary>
    public void DemoteNode(string id) { if (_product.Demote(id)) RebuildAll(); }

    /// <summary>Asks for a title, then wraps the node in a new parent between it and its own.</summary>
    public void InsertParentAbove(string id)
    {
        if (!IsEditable || !_product.Contains(id)) return;
        _shell.ShowPrompt(Str.Get("ProductManager.Dialog.InsertParent"), Str.Get("ProductManager.Dialog.InsertParentLabel"), string.Empty,
            title => { if (_product.InsertParentAbove(id, title) is not null) RebuildAll(); },
            () => { });
    }

    /// <summary>Moves <paramref name="id"/> under <paramref name="newParentId"/> (the product sentinel or null: top level);
    /// refused for a cycle. The restructure tree's drop.</summary>
    public bool ReparentNode(string id, string? newParentId)
    {
        if (!_product.Reparent(id, newParentId)) return false;
        RebuildAll();
        if (RestructureVisible) BuildRestructure();
        return true;
    }

    [RelayCommand]
    private void ShowRestructure()
    {
        if (!IsEditable) return;
        BuildRestructure();
        RestructureVisible = true;
    }

    [RelayCommand] private void CloseRestructure() => RestructureVisible = false;

    private void BuildRestructure()
    {
        var root = new RestructureNode(ProductRootSentinel, ProductName, null);
        foreach (var id in ProductAggregator.Roots(_product.State)) root.Children.Add(RestructureBranch(id));
        RestructureRoots.Clear();
        RestructureRoots.Add(root);
    }

    private RestructureNode RestructureBranch(string id)
    {
        var node = _product.State.Nodes[id];
        var branch = new RestructureNode(id, node.Title, node.Status);
        foreach (var c in node.Children.Where(_product.State.Nodes.ContainsKey)) branch.Children.Add(RestructureBranch(c));
        return branch;
    }

    // ── IPageViewModel ───────────────────────────────────────────────────────

    public string GetContext() => ProductTools.Describe(_product.State, FocusedNodeId);

    /// <summary>The product folder this tab works on — a stable scope, so two pinned Product tabs on different products don't
    /// collapse first-wins.</summary>
    public string? GetSecurityContext() => ProductRoot;

    /// <summary>The product's folder, with everything under it.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFolder(ProductRoot);

    public IReadOnlyList<IClientTool> GetClientTools() => _tools ??= [.. ProductTools.ForRoot(ProductRoot), .. ProductPageTools.For(this)];

    public string? GetAiSystemPromptGuidance() =>
        "A product tracker: a tree of component nodes, each with a status (should/shouldn't/done/faulted), " +
        "cross-cutting concerns, and snaplinks. Faulted items are leaks that must not vanish. Explore with " +
        "product_zoom (a ring at a time); record progress by marking nodes/concerns done or faulted.";

    public void Dispose()
    {
        _watch?.Dispose();
        _integrityWatch?.Dispose();
        _session.GraphStatusChanged -= OnGraphStatusChanged;
        _session.Dispose();
    }

    /// <summary>Raised off the UI thread by the background build, so it is marshalled — a feature never touches the dispatcher.</summary>
    private void OnGraphStatusChanged() => _ = _shell.RunOnUiAsync(() => GraphBanner = _session.GraphStatus);

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>Runs <paramref name="fill"/> with the page's own change handlers held, so filling a field is not an edit.</summary>
    private void Quietly(Action fill)
    {
        var was = _filling;
        _filling = true;
        try { fill(); }
        finally { _filling = was; }
    }

    private static string? NullIfBlank(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
