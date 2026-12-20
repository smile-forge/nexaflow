using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.ProductManager.ClientTools;
using Nexaflow.Features.ProductManager.Graph.ClientTools;
using Nexaflow.Features.ProductManager.Graph.Layout;
using Nexaflow.Features.ProductManager.Graph.Loaders;
using Nexaflow.Features.ProductManager.Graph.Model;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Graph.Model;

namespace Nexaflow.Features.ProductManager.Graph.ViewModels;

/// <summary>
/// The Graph viewer page. Loads a graph archive off the UI thread into a <see cref="GraphIndex"/>, then shows a <b>focused
/// neighbourhood</b>: the nodes within <see cref="HopRadius"/> hops of <see cref="FocusNodeId"/> (a whole-repo graph is far too
/// big to show at once). It opens on the product root; selecting a node re-centres on it. Positions are a view concern,
/// laid out again on each focus change and never stored.
/// </summary>
public sealed partial class GraphViewModel : ObservableObject, IPageViewModel
{
    /// <summary>Hard ceiling on drawn nodes — a deep neighbourhood keeps the nearest (by hop, then kind) and reports the rest
    /// in <see cref="CapNote"/> rather than drawing thousands.</summary>
    private const int MaxRealized = 700;

    private readonly GraphLoader _loader;
    private readonly IShellServices? _shell;

    private GraphIndex? _index;
    private readonly Dictionary<string, GraphNodeViewModel> _byId = new(StringComparer.Ordinal);
    private GraphNodeViewModel? _rootNode;
    private CancellationTokenSource? _layoutCts;

    private readonly HashSet<int> _hiddenCommunities = [];   // what the reader toggled off; survives a re-focus
    private Dictionary<string, int> _dist = new(StringComparer.Ordinal);   // the last neighbourhood: id → hops from the focus
    private bool _suppressToggle;                            // holds the rail's callback while rows are set from here
    private double _viewScale = 1.0;                         // the zoom the view last reported, for the LOD pass

    private readonly Stack<string> _history = new();
    private bool _navigatingBack;
    private bool _resetView;   // Root and Back lay out afresh and re-centre, even when the target is already showing

    /// <summary>Node to land on instead of the root — a deep link from the graph search results.</summary>
    private readonly string? _initialFocusId;

    public GraphViewModel(string filePath, GraphLoader? loader = null, IShellServices? shell = null, string? focusNodeId = null)
    {
        FilePath = filePath;
        _loader = loader ?? new GraphLoader();
        _shell = shell;
        _initialFocusId = focusNodeId;
    }

    public string FilePath { get; }
    public string FileName => Path.GetFileName(FilePath);

    /// <summary>The neighbourhood drawn — never the whole graph.</summary>
    public ObservableCollection<GraphNodeViewModel> Nodes { get; } = [];
    public ObservableCollection<GraphEdgeViewModel> Edges { get; } = [];

    /// <summary>The n-ary hyperedges (signature / annotated / calls) whose endpoints are all drawn.</summary>
    public ObservableCollection<GraphHyperEdgeViewModel> HyperEdges { get; } = [];

    /// <summary>The Segments rail: a row per community in the neighbourhood, each toggling its nodes on and off.</summary>
    public ObservableCollection<CommunitySegmentViewModel> Communities { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyPropertyChangedFor(nameof(ShowNodePlaceholder))]
    [NotifyCanExecuteChangedFor(nameof(OpenInCodeCommand))]
    private GraphNodeViewModel? _selectedNode;

    public bool HasSelection => SelectedNode is not null;
    public bool ShowNodePlaceholder => SelectedNode is null;

    /// <summary>The node the neighbourhood is centred on, driven by selection.</summary>
    [ObservableProperty] private string? _focusNodeId;

    /// <summary>How many edges out from the focus to show (1–10). A shallow default keeps each view readable.</summary>
    [ObservableProperty] private int _hopRadius = 2;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FocusCaption))]
    private string _focusLabel = string.Empty;

    /// <summary>"· focus: …", for the toolbar.</summary>
    public string FocusCaption => FocusLabel.Length == 0 ? string.Empty : Str.Format("ProductManager.Graph.Toolbar.FocusFormat", FocusLabel);

    /// <summary>Hides edges below this confidence (0 = all; raise it to drop weak inferred links).</summary>
    [ObservableProperty] private double _minConfidence;

    [ObservableProperty] private bool _hasCommunities;

    /// <summary>True when the graph has any hyperedges at all (the Hyperedges toggle is shown).</summary>
    [ObservableProperty] private bool _hasHyperEdges;

    [ObservableProperty] private bool _showHyperEdges = true;

    /// <summary>True when the rail has anything to show (communities, or the hyperedge toggle).</summary>
    [ObservableProperty] private bool _showSegmentsRail;

    [ObservableProperty] private bool _isSegmentsRailExpanded = true;

    /// <summary>"Segments (n)".</summary>
    public string SegmentsHeader => Str.Format("ProductManager.Graph.Segments.HeaderFormat", Communities.Count);

    /// <summary>How many in-range nodes the cap left out (0 when everything fits).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CapNote))]
    private int _hiddenByCap;

    public string CapNote => HiddenByCap > 0 ? Str.Format("ProductManager.Graph.Toolbar.CapNoteFormat", HiddenByCap) : string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsContextReady))]
    private bool _isLoaded;

    [ObservableProperty] private bool _hasError;
    [ObservableProperty] private string _errorMessage = string.Empty;
    [ObservableProperty] private string _summary = string.Empty;

    /// <summary>
    /// Raised once the layout has placed the neighbourhood. True for a fresh view (the view frames it); false for an
    /// incremental expand (the view keeps its framing; only the new nodes grow out into place).
    /// </summary>
    public event Action<bool>? LayoutChanged;

    /// <summary>Raised when what is drawn changed without a layout — a node shown or hidden by the zoom, the rail or the
    /// hyperedge toggle — so the view paints again.</summary>
    public event Action? SceneChanged;

    /// <summary>Selects <paramref name="id"/> when the graph holds it, focusing its neighbourhood; false when it does not.</summary>
    public bool SelectById(string? id)
    {
        if (id is not { Length: > 0 } || !_byId.TryGetValue(id, out var vm)) return false;
        SelectedNode = vm;
        return true;
    }

    /// <summary>Reads the graph off the UI thread, indexes it, and focuses the product root (or the node deep-linked to).</summary>
    public async Task LoadAsync()
    {
        if (IsLoaded) return;
        try
        {
            var index = await Task.Run(() => GraphIndex.Of(_loader.Load(FilePath))).ConfigureAwait(true);
            _index = index;
            foreach (var n in index.Nodes) _byId[n.Id] = new GraphNodeViewModel(n);
            HasHyperEdges = index.HyperEdges.Count > 0;
            Summary = index.Summary;

            _rootNode = index.PickRoot() is { } root ? _byId[root.Id] : null;
            if (_rootNode is null)
            {
                HasError = true;
                ErrorMessage = Str.Get("ProductManager.Graph.Error.Empty");
            }
            else if (!SelectById(_initialFocusId)) SelectedNode = _rootNode;
        }
        catch (Exception ex)
        {
            HasError = true;
            ErrorMessage = Str.Format("ProductManager.Graph.Error.OpenFailedFormat", ex.Message);
        }
        finally
        {
            IsLoaded = true;
        }
    }

    partial void OnSelectedNodeChanged(GraphNodeViewModel? value)
    {
        if (value is null) return;
        if (!_navigatingBack && FocusNodeId is not null && FocusNodeId != value.Id)
        {
            _history.Push(FocusNodeId);
            BackCommand.NotifyCanExecuteChanged();
        }
        FocusNodeId = value.Id;
    }

    partial void OnFocusNodeIdChanged(string? value) => RebuildVisible();
    partial void OnHopRadiusChanged(int value) => RebuildVisible();
    partial void OnMinConfidenceChanged(double value) => RebuildVisible();
    partial void OnShowHyperEdgesChanged(bool value) => RealizeNeighbourhood();

    /// <summary>Recomputes the neighbourhood around the focus, refreshes the Segments rail, then realises it.</summary>
    private void RebuildVisible()
    {
        if (_index is null || FocusNodeId is null || _index.Node(FocusNodeId) is null)
        {
            _layoutCts?.Cancel();
            Nodes.Clear(); Edges.Clear(); HyperEdges.Clear(); Communities.Clear(); HasCommunities = false;
            OnPropertyChanged(nameof(SegmentsHeader));
            SceneChanged?.Invoke();
            return;
        }

        _dist = _index.Within(FocusNodeId, HopRadius);
        SyncCommunityRail();
        RealizeNeighbourhood();
    }

    /// <summary>
    /// Realises the neighbourhood into the drawn collections, less what the rail hides and the cap leaves out. A fresh view —
    /// the focus was not showing — is laid out from the centre and framed; otherwise what is showing stays put and only what
    /// was revealed grows out of the focus.
    /// </summary>
    private void RealizeNeighbourhood()
    {
        _layoutCts?.Cancel();
        if (_index is null || FocusNodeId is null || !_byId.TryGetValue(FocusNodeId, out var focusVm))
        {
            Nodes.Clear(); Edges.Clear(); HyperEdges.Clear();
            SceneChanged?.Invoke();
            return;
        }

        var visible = _index.Shown(_dist, FocusNodeId, _hiddenCommunities, MaxRealized, out var overflow);
        HiddenByCap = overflow;

        var fresh = _resetView || Nodes.All(v => v.Id != FocusNodeId);
        _resetView = false;
        double fpx = fresh ? 0 : focusVm.X, fpy = fresh ? 0 : focusVm.Y;

        if (fresh) Nodes.Clear();
        else for (var i = Nodes.Count - 1; i >= 0; i--) if (!visible.Contains(Nodes[i].Id)) Nodes.RemoveAt(i);

        foreach (var v in Nodes) v.IsNew = false;
        var present = new HashSet<string>(Nodes.Select(v => v.Id), StringComparer.Ordinal);
        foreach (var id in visible.OrderBy(x => x, StringComparer.Ordinal))
            if (!present.Contains(id) && _byId.TryGetValue(id, out var vm))
            {
                vm.IsNew = true;
                vm.SnapTo(fpx, fpy);   // a new node starts at the focus, then grows out to where the layout puts it
                Nodes.Add(vm);
            }

        Edges.Clear();
        foreach (var e in _index.Edges)
            if (e.Confidence >= MinConfidence && visible.Contains(e.Source) && visible.Contains(e.Target))
                Edges.Add(new GraphEdgeViewModel(e, _byId[e.Source], _byId[e.Target]));

        HyperEdges.Clear();
        if (ShowHyperEdges)
            foreach (var h in _index.HyperEdges)
                if (h.Confidence >= MinConfidence && h.Endpoints.All(ep => visible.Contains(ep.Node)))
                    HyperEdges.Add(new GraphHyperEdgeViewModel(h, [.. h.Endpoints.Select(ep => new HyperSpokeViewModel(_byId[ep.Node], ep.Role))]));

        RefreshLod();
        FocusLabel = focusVm.Label;

        if (fresh)
        {
            FocusLayout.Apply(Nodes, _dist);   // an immediate radial spread, so the framing has the destination to frame
            LayoutChanged?.Invoke(true);
        }
        else SceneChanged?.Invoke();

        _ = RunLayoutAsync(_dist, fresh);
    }

    /// <summary>The view reports its zoom; the level-of-detail pass hides node kinds below their
    /// <see cref="GraphNodeViewModel.MinScale"/>, and any edge or hyperedge that would dangle from a hidden node.</summary>
    public void ApplyLod(double scale)
    {
        _viewScale = scale;
        if (RefreshLod()) SceneChanged?.Invoke();
    }

    /// <summary>True when anything drawn changed.</summary>
    private bool RefreshLod()
    {
        var changed = false;
        foreach (var n in Nodes) changed |= Set(n.LodVisible, _viewScale >= n.MinScale, v => n.LodVisible = v);
        foreach (var e in Edges) changed |= Set(e.LodVisible, e.From.LodVisible && e.To.LodVisible, v => e.LodVisible = v);
        foreach (var h in HyperEdges) changed |= Set(h.LodVisible, h.Spokes.All(s => s.Node.LodVisible), v => h.LodVisible = v);
        return changed;

        static bool Set(bool was, bool now, Action<bool> write)
        {
            if (was == now) return false;
            write(now);
            return true;
        }
    }

    /// <summary>Rebuilds the Segments rail from the neighbourhood. Which communities are hidden lives in
    /// <see cref="_hiddenCommunities"/>, so a rebuild never fires a toggle and a community the reader hid stays hidden.</summary>
    private void SyncCommunityRail()
    {
        Communities.Clear();
        foreach (var group in _index!.Communities(_dist))
            Communities.Add(new CommunitySegmentViewModel(group.Id, group.Label, group.Count,
                isVisible: !_hiddenCommunities.Contains(group.Id), onToggle: OnCommunityToggled));

        HasCommunities = Communities.Count > 0;
        ShowSegmentsRail = HasCommunities || HasHyperEdges;
        OnPropertyChanged(nameof(SegmentsHeader));
    }

    /// <summary>A rail row was toggled: the hidden set follows, and the neighbourhood is realised again — what stays, stays put.</summary>
    private void OnCommunityToggled(CommunitySegmentViewModel segment)
    {
        if (_suppressToggle) return;
        if (segment.IsVisible) _hiddenCommunities.Remove(segment.Id); else _hiddenCommunities.Add(segment.Id);
        RealizeNeighbourhood();
    }

    /// <summary>Shows every community again.</summary>
    [RelayCommand]
    private void ShowAllCommunities()
    {
        if (_hiddenCommunities.Count == 0) return;
        _hiddenCommunities.Clear();
        _suppressToggle = true;
        foreach (var c in Communities) c.IsVisible = true;
        _suppressToggle = false;
        RealizeNeighbourhood();
    }

    /// <summary>Runs the force layout off the UI thread (fresh: only the focus pinned; incremental: everything already showing
    /// pinned), then publishes where each node should go for the view to ease it there.</summary>
    private async Task RunLayoutAsync(Dictionary<string, int> dist, bool fresh)
    {
        var cts = new CancellationTokenSource();
        _layoutCts = cts;
        var focus = FocusNodeId;
        if (focus is null) return;

        var layoutNodes = new List<LayoutNode>(Nodes.Count);
        foreach (var v in Nodes)
        {
            var product = v.Kind == NodeType.Product;
            var pinned = fresh ? v.Id == focus : !v.IsNew;
            layoutNodes.Add(pinned ? new LayoutNode(v.Id, product, v.X, v.Y) : new LayoutNode(v.Id, product));
        }
        var layoutEdges = Edges.Select(e => (e.From.Id, e.To.Id)).ToList();

        try
        {
            var positions = await Task.Run(() => HybridLayout.Compute(layoutNodes, layoutEdges, dist, cts.Token), cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested) return;

            foreach (var v in Nodes)
                if (positions.TryGetValue(v.Id, out var p)) { v.Tx = p.X; v.Ty = p.Y; }
            LayoutChanged?.Invoke(fresh);
        }
        catch (OperationCanceledException) { /* superseded by a newer focus */ }
    }

    /// <summary>Re-centres on the product root, laid out afresh.</summary>
    [RelayCommand]
    private void ResetFocus()
    {
        if (_rootNode is null) return;
        _resetView = true;
        if (SelectedNode?.Id == _rootNode.Id) RebuildVisible();
        else SelectedNode = _rootNode;
    }

    /// <summary>Back to the node focused before.</summary>
    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        if (_history.Count == 0) return;
        var prev = _history.Pop();
        _navigatingBack = true;
        _resetView = true;
        if (_byId.TryGetValue(prev, out var vm)) SelectedNode = vm;
        else FocusNodeId = prev;
        _navigatingBack = false;
        BackCommand.NotifyCanExecuteChanged();
    }

    private bool CanGoBack => _history.Count > 0;

    /// <summary>Opens the selected node's source in the Code (or Markdown) viewer, at its AST path when it has one.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void OpenInCode()
    {
        if (_shell is null || SelectedNode is not { HasFile: true } node || ProductRoot.Length == 0) return;

        var abs = Path.Combine(ProductRoot, node.FilePath!.Replace('/', Path.DirectorySeparatorChar));
        var isMarkdown = abs.EndsWith(".md", StringComparison.OrdinalIgnoreCase) || abs.EndsWith(".markdown", StringComparison.OrdinalIgnoreCase);

        var p = new Dictionary<string, string> { ["path"] = abs };
        if (!isMarkdown && node.Ast is { Length: > 0 } ast) p["ast"] = ast;
        _shell.OpenTab(isMarkdown ? "Markdown" : "Code", p);
    }

    // ── IPageViewModel ───────────────────────────────────────────────────────

    public bool IsContextReady => IsLoaded;

    public string GetContext()
    {
        if (!IsLoaded) return $"Knowledge graph \"{FileName}\": still loading…";
        if (HasError) return $"Knowledge graph \"{FileName}\": failed to load — {ErrorMessage}";
        return $"Knowledge graph \"{FileName}\": {Summary}. Showing the {HopRadius}-hop neighbourhood of \"{FocusLabel}\". " +
               "Product nodes, code files, types and members with their relationships.";
    }

    /// <summary>
    /// The product folder this graph was built from — <c>&lt;root&gt;/.product/graph.json</c>, two levels up. Not the graph's
    /// own path: the sunburst, the integrity page and this canvas are three views of one tree, scoped together.
    /// </summary>
    public string ProductRoot =>
        Path.GetDirectoryName(Path.GetDirectoryName(FilePath)) ?? Path.GetDirectoryName(FilePath) ?? string.Empty;

    public string? GetSecurityContext() => string.IsNullOrEmpty(ProductRoot) ? FilePath : ProductRoot;

    /// <summary>The product's folder, with everything under it — or, for a graph opened on its own, its file.</summary>
    public ContextGrant GetContextGrant() => string.IsNullOrEmpty(ProductRoot) ? ContextGrant.OfFile(FilePath) : ContextGrant.OfFolder(ProductRoot);

    /// <summary>
    /// The whole product surface, plus the two tools about <em>this view</em>: <c>read_graph</c> reads what is drawn, and
    /// <c>focus_node</c> re-centres it — a camera move, nothing written. Focusing changes the drawn collections, so it is
    /// marshalled to the UI thread through <see cref="IShellServices.RunOnUiAsync(Action)"/>.
    /// </summary>
    public IReadOnlyList<IClientTool> GetClientTools() => [.. ProductTools.ForRoot(ProductRoot), .. ViewTools(), .. GraphViewTools.For(this)];

    private IReadOnlyList<IClientTool> ViewTools() =>
    [
        new DelegateClientTool(
            "read_graph",
            "Read the currently-visible graph neighbourhood: the focused node, the whole-graph summary, and the "
          + "visible neighbour nodes with their kind and relationship to the focus. Pure read of what is on screen.",
            [],
            ToolSafety.SafeOperation,
            (_, _) => Task.FromResult(ReadGraph()),
            parallelizable: true),

        new DelegateClientTool(
            "focus_node",
            "Re-centre the graph on a node, matched by exact id first then by a case-insensitive label substring. "
          + "The neighbourhood is recomputed around the new focus.",
            [
                new ClientToolParameter("node", "Node id (e.g. 'product:root', 'code:src/A.cs#Foo') or a label substring."),
            ],
            ToolSafety.SafeOperation,
            async (arguments, ct) => await FocusNodeAsync(ToolArgs.Str(arguments, "node"))),
    ];

    /// <summary>Runs <paramref name="act"/> on the UI thread, where the page is changed from.</summary>
    internal Task RunOnUiAsync(Action act)
    {
        if (_shell is not null) return _shell.RunOnUiAsync(act);
        act();
        return Task.CompletedTask;
    }

    private ToolResult ReadGraph()
    {
        if (!IsLoaded) return ToolResult.Error("The graph is still loading.");
        if (HasError) return ToolResult.Error($"The graph failed to load: {ErrorMessage}");
        if (FocusNodeId is null || !_byId.TryGetValue(FocusNodeId, out var focus))
            return ToolResult.Ok("no focus", $"Knowledge graph '{FileName}': {Summary}. No node is focused.");

        var sb = new StringBuilder();
        sb.Append($"Knowledge graph '{FileName}' — {Summary}.\n");
        sb.Append($"Focused on [{focus.Kind}] \"{focus.Label}\" ({focus.Id}), showing the {HopRadius}-hop neighbourhood.\n");
        sb.Append($"{Nodes.Count} node(s) and {Edges.Count} edge(s) visible");
        if (ShowHyperEdges && HyperEdges.Count > 0) sb.Append($", {HyperEdges.Count} hyperedge(s)");
        sb.Append('.');
        if (HiddenByCap > 0) sb.Append($" ({HiddenByCap:N0} more beyond the display cap.)");

        var neighbours = Nodes
            .Where(n => n.Id != FocusNodeId)
            .OrderBy(n => _dist.TryGetValue(n.Id, out var d) ? d : int.MaxValue)
            .ThenBy(n => n.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (neighbours.Count == 0)
        {
            sb.Append("\nNo neighbour nodes are visible.");
            return ToolResult.Ok($"focused on {focus.Label}, no neighbours", sb.ToString());
        }

        sb.Append($"\nNeighbours ({neighbours.Count}):");
        foreach (var n in neighbours)
        {
            var hop = _dist.TryGetValue(n.Id, out var d) ? d : -1;
            sb.Append($"\n  [{n.Kind}] {n.Label} ({n.Id}) — {DescribeRelationToFocus(FocusNodeId, n.Id, hop)}");
        }
        return ToolResult.Ok($"{neighbours.Count} neighbour(s) of {focus.Label}", sb.ToString());
    }

    private async Task<ToolResult> FocusNodeAsync(string? query)
    {
        if (!IsLoaded) return ToolResult.Error("The graph is still loading.");
        if (HasError) return ToolResult.Error($"The graph failed to load: {ErrorMessage}");
        if (string.IsNullOrWhiteSpace(query)) return ToolResult.Error("Provide a 'node' — a node id or a label substring to focus on.");

        var all = _index?.Nodes.Select(n => _byId[n.Id]).ToList() ?? [];
        var match = _byId.TryGetValue(query, out var byId) ? byId : null;
        match ??= all.FirstOrDefault(n => n.Label.Contains(query, StringComparison.OrdinalIgnoreCase));
        match ??= all.FirstOrDefault(n => n.Id.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (match is null) return ToolResult.Error($"No node matches \"{query}\".");

        if (FocusNodeId == match.Id)
            return ToolResult.Ok($"already focused on {match.Label}",
                $"The graph is already focused on [{match.Kind}] \"{match.Label}\" ({match.Id}).");

        if (_shell is not null) await _shell.RunOnUiAsync(() => SelectedNode = match);
        else SelectedNode = match;

        return ToolResult.Ok($"focused on {FocusLabel}",
            $"Re-centred on [{match.Kind}] \"{match.Label}\" ({match.Id}). Showing its {HopRadius}-hop neighbourhood ({Nodes.Count} node(s)).");
    }

    /// <summary>A neighbour's relation to the focus for <c>read_graph</c>: the direct edge between them when one is drawn,
    /// else its distance in hops.</summary>
    private string DescribeRelationToFocus(string focusId, string neighbourId, int hop)
    {
        foreach (var e in Edges)
        {
            if (e.From.Id == focusId && e.To.Id == neighbourId) return $"focus {e.Relationship} it";
            if (e.From.Id == neighbourId && e.To.Id == focusId) return $"it {e.Relationship} focus";
        }
        return hop >= 0 ? $"{hop} hop(s) from focus" : "reachable from focus";
    }

    public string? GetAiSystemPromptGuidance() =>
        "A knowledge-graph viewer: the product tree linked into code files, types and members. It shows the " +
        "neighbourhood around a focused node; selecting a node re-centres on it.";
}
