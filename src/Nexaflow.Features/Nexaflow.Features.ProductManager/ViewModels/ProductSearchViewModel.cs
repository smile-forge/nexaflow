using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Common;
using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Common.Search;
using Nexaflow.Features.ProductManager.ClientTools;
using Nexaflow.Features.ProductManager.Model;
using Nexaflow.Localization;
using Nexaflow.Search;
using Nexaflow.Services.Initiatives.Graph;
using Nexaflow.Services.Initiatives.Graph.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.ViewModels;

/// <summary>
/// One row of a graph search: a node whose name matched, or a line of source that did.
/// </summary>
/// <param name="NodeId">The graph node id — what every drill-in takes.</param>
/// <param name="Kind">The node's type (<c>product</c> / <c>type</c> / <c>member</c> / <c>file</c> / …).</param>
/// <param name="Detail">Where it is: the node id for a name hit, <c>path:line</c> for a source hit.</param>
/// <param name="Text">The matched source line, or the node id when the name is what matched.</param>
/// <param name="RelativePath">Repo-relative source file, or null for a node with no file behind it.</param>
public sealed record ProductSearchRow(
    string NodeId, string Label, string Kind, string Detail, string Text,
    string? RelativePath, int Line, bool IsSourceHit)
{
    /// <summary>True when this row is a product-tree node — the ones the sunburst can focus.</summary>
    public bool IsProductNode => Kind == NodeType.Product;

    /// <summary>What the "Open" button does, spelled out — the two behaviours differ enough that one word would mislead.</summary>
    public string OpenLabel => IsProductNode ? Str.Get("ProductManager.Search.Row.OpenInTree") : RelativePath is null ? "" : Str.Get("ProductManager.Search.Row.OpenFile");

    public bool CanOpen => IsProductNode || RelativePath is not null;

    public static ProductSearchRow ForName(GraphNode node) => new(
        node.Id, node.Label ?? node.Id, node.Type, node.Id, node.Id, node.FilePath,
        node.Metadata?.GetValueOrDefault("line") is { } t && int.TryParse(t, out var n) ? n : 0,
        IsSourceHit: false);

    public static ProductSearchRow ForLine(GraphQuery.GrepHit hit) => new(
        hit.Node.Id, hit.Node.Label ?? hit.Node.Id, hit.Node.Type, $"{hit.Node.FilePath}:{hit.Line}", hit.Text.Trim(),
        hit.Node.FilePath, hit.Line, IsSourceHit: true);
}

/// <summary>
/// The graph search results page: one query over the <em>whole</em> knowledge graph — node names and the source behind them
/// — with each result openable where it lives. A page and not a filter on the Product tab, because a result may be a
/// feature, a type, a file or a line of code, three of which the sunburst has nowhere to put.
/// <para>
/// The search itself is its <see cref="GraphSearchRun"/>'s, run off the UI thread; this holds the query, the rows and what
/// they say.
/// </para>
/// </summary>
public sealed partial class ProductSearchViewModel : ObservableObject, IPageViewModel
{
    private readonly IShellServices _shell;
    private readonly GraphSearchRun _search;

    public ProductSearchViewModel(string productRoot, string query, IShellServices shell)
    {
        _search = new GraphSearchRun(productRoot);
        _shell  = shell;
        Query   = query ?? string.Empty;
    }

    [ObservableProperty] private string _query = string.Empty;
    [ObservableProperty] private bool _isSearching;
    [ObservableProperty] private bool _isLoaded;
    [ObservableProperty] private string _statusText = string.Empty;

    public ObservableCollection<ProductSearchRow> Results { get; } = [];

    public string ProductRoot => _search.ProductRoot;

    /// <summary>A second search re-points this tab rather than opening another: the shell hands the new query here.</summary>
    public void Reinitialize(Dictionary<string, string> pageParams)
    {
        if (!pageParams.TryGetValue("query", out var query) || string.IsNullOrWhiteSpace(query)) return;
        Query = query;
        _ = SearchAsync();
    }

    /// <summary>
    /// Runs whatever is in <see cref="Query"/>, parsed with the shared syntax rather than taken literally, so <c>/pattern/</c>
    /// means here what it means in the AI bar.
    /// </summary>
    public Task SearchAsync(CancellationToken ct = default) => RunAndShowAsync(SearchSyntax.Parse(Query.Trim()), ct);

    /// <summary>The page shown with a query it was opened with runs it once.</summary>
    public Task SearchOnFirstShowAsync() => IsLoaded ? Task.CompletedTask : SearchAsync();

    /// <summary>Runs <paramref name="request"/> and fills <see cref="Results"/>, answering what came of it.</summary>
    private async Task<SearchOutcome> RunAndShowAsync(SearchRequest request, CancellationToken ct)
    {
        if (IsSearching) return Outcome([.. Results]);
        IsSearching = true;
        StatusText  = Str.Get("ProductManager.Search.Status.Searching");
        try
        {
            if (request.Text.Trim().Length == 0)
            {
                Results.Clear();
                StatusText = Str.Get("ProductManager.Search.Status.TypeSomething");
                return SearchOutcome.None();
            }

            var found = await Task.Run(() => _search.Run(request, ct), ct).ConfigureAwait(true);
            var rows = Rows(found);
            Results.Clear();
            foreach (var row in rows) Results.Add(row);
            StatusText = Status(found, request);
            return OutcomeOf(found, rows);
        }
        catch (OperationCanceledException)
        {
            StatusText = Str.Get("ProductManager.Search.Status.Cancelled");
            return SearchOutcome.Unsupported(StatusText);
        }
        catch (Exception ex)
        {
            StatusText = Str.Format("ProductManager.Search.Status.FailedFormat", ex.Message);
            return SearchOutcome.Unsupported(StatusText);
        }
        finally
        {
            IsSearching = false;
            IsLoaded    = true;
        }
    }

    private static IReadOnlyList<ProductSearchRow> Rows(GraphSearchResult found) =>
        [.. found.Names.Select(ProductSearchRow.ForName), .. found.Lines.Select(ProductSearchRow.ForLine)];

    private static string Status(GraphSearchResult found, SearchRequest request)
    {
        switch (found.Failure)
        {
            case GraphSearchFailure.NoGraph:        return Str.Get("ProductManager.Search.Status.NoGraph");
            case GraphSearchFailure.InvalidPattern: return Str.Format("ProductManager.Search.Status.InvalidRegexFormat", request.Text);
        }

        int names = found.NameTotal, lines = found.Lines.Count, cap = GraphSearchRun.PassCap;
        var namePart = names == 0 ? Str.Get("ProductManager.Search.Status.NoNames")
            : names > cap ? Str.Format("ProductManager.Search.Status.NamesCappedFormat", names, cap)
            : Str.Format("ProductManager.Search.Status.NamesFormat", names);
        var linePart = lines == 0 ? Str.Get("ProductManager.Search.Status.NoLines")
            : lines >= cap ? Str.Format("ProductManager.Search.Status.LinesCappedFormat", lines, cap)
            : Str.Format("ProductManager.Search.Status.LinesFormat", lines);
        return namePart + " · " + linePart;
    }

    // ── Drill-in ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Opens the result where it lives: a product node focuses the sunburst on it, anything with a file behind it goes to
    /// whatever opens that file. One button, because each row has exactly one obvious destination; it says which.
    /// </summary>
    [RelayCommand]
    private void Open(ProductSearchRow? row)
    {
        if (row is null) return;

        if (row.IsProductNode)
        {
            _shell.OpenTab(ProductManagerTabRegistration.StaticPageKind, new Dictionary<string, string>
            {
                ["path"] = ProductRoot,
                ["node"] = row.NodeId,
            });
            return;
        }

        if (row.RelativePath is not { Length: > 0 } rel) return;
        _shell.HandleObject(Path.Combine(ProductRoot, rel.Replace('/', Path.DirectorySeparatorChar)));
    }

    /// <summary>Opens the graph viewer on this node — "where does this sit" is a different question from "take me to it".</summary>
    [RelayCommand]
    private void ShowInGraph(ProductSearchRow? row)
    {
        if (row is null) return;
        _shell.OpenTab(Graph.GraphViewerTabRegistration.StaticPageKind, new Dictionary<string, string>
        {
            ["path"] = new ProductStore(ProductRoot).GraphFilePath,
            ["node"] = row.NodeId,
        });
    }

    /// <summary>Re-runs the query as edited in the page's own box.</summary>
    [RelayCommand]
    private Task Refresh() => SearchAsync();

    // ── IPageViewModel ────────────────────────────────────────────────────────

    /// <summary>Held until the search finishes, so the page is never pinned as "0 results" mid-run.</summary>
    public bool IsContextReady => IsLoaded;

    public string GetContext()
    {
        if (!IsLoaded) return $"Graph search for \"{Query}\" — still running…";
        if (Query.Length == 0 && Results.Count == 0) return "Graph search results: nothing has been searched yet.";
        if (Results.Count == 0) return $"Graph search for \"{Query}\": no matches. {StatusText}";

        var sb = new StringBuilder();
        sb.Append($"Graph search for \"{Query}\" — {Results.Count} result(s). {StatusText}\n");
        foreach (var row in Results.Take(30))
            sb.Append($"  [{row.Kind}] {row.Label} — {row.Detail}\n");
        if (Results.Count > 30) sb.Append($"  … (+{Results.Count - 30} more)\n");

        return sb.ToString();
    }

    /// <summary>The product root is the scope these results came from.</summary>
    public string? GetSecurityContext() => string.IsNullOrEmpty(ProductRoot) ? null : ProductRoot;

    /// <summary>The product's folder, with everything under it.</summary>
    public ContextGrant GetContextGrant() => ContextGrant.OfFolder(ProductRoot);

    /// <summary>The assistant's way into the results: open one, or show it in the graph (<see cref="ProductSearchTools"/>).</summary>
    public IReadOnlyList<IClientTool> GetClientTools() => ProductSearchTools.For(this);

    /// <summary>Runs <paramref name="act"/> on the UI thread, where the page is acted on from, and gives what it says.</summary>
    internal Task<ToolResult> RunOnUiAsync(Func<ToolResult> act) => _shell.RunOnUiAsync(() => Task.FromResult(act()));
}
