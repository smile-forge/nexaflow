using Nexaflow.Features.ProductManager.Services;
using Nexaflow.IO.Common;
using Nexaflow.Search;
using Nexaflow.Services.Initiatives.Graph;
using Nexaflow.Services.Initiatives.Graph.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.Model;

/// <summary>Why a graph search found nothing to show: there is no graph yet, or the pattern does not compile.</summary>
public enum GraphSearchFailure { None, NoGraph, InvalidPattern }

/// <summary>
/// What one search of a product's knowledge graph found: the nodes whose names matched (up to the cap, with how many there
/// were in all) and the lines of source that did.
/// </summary>
public sealed record GraphSearchResult(
    IReadOnlyList<GraphNode> Names,
    int NameTotal,
    IReadOnlyList<GraphQuery.GrepHit> Lines,
    GraphSearchFailure Failure)
{
    public static GraphSearchResult Failed(GraphSearchFailure why) => new([], 0, [], why);
}

/// <summary>
/// A search over one product's knowledge graph — node names and the source behind them — with the graph read once and kept,
/// so a second query costs a grep and not a re-read of the archive. Pure: it touches no page state, which is what lets the
/// results page run it inside a <c>Task.Run</c>.
/// </summary>
public sealed class GraphSearchRun(string productRoot)
{
    /// <summary>Hits kept per pass. A common word can match thousands of lines; the page says where it stopped.</summary>
    public const int PassCap = 200;

    private KnowledgeGraph? _graph;
    private bool _read;

    public string ProductRoot { get; } = productRoot;

    public GraphSearchResult Run(SearchRequest request, CancellationToken ct)
    {
        if (!_read)
        {
            _graph = new ProductStore(ProductRoot).LoadGraph();
            _read  = _graph is not null;
        }
        if (_graph is not { } graph) return GraphSearchResult.Failed(GraphSearchFailure.NoGraph);
        if (GraphTextSearch.TryCompile(request) is not { } regex) return GraphSearchResult.Failed(GraphSearchFailure.InvalidPattern);

        ct.ThrowIfCancellationRequested();
        var names = GraphTextSearch.Names(graph, request, regex);

        ct.ThrowIfCancellationRequested();
        var lines = GraphTextSearch.InSource(graph, request, regex, Reader(ProductRoot), PassCap);

        return new GraphSearchResult([.. names.Take(PassCap)], names.Count, lines, GraphSearchFailure.None);
    }

    /// <summary>Source is read from the product root — the reader the assistant's graph tools use, so a line shown is the line
    /// they would quote.</summary>
    [LocalDiskOnly("the product's repository, a checkout on this disk, which the product graph reads")]
    private static GraphQuery.ReadLines Reader(string root) => rel =>
    {
        try
        {
            var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(full) ? File.ReadAllText(full).Replace("\r\n", "\n").Split('\n') : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    };
}
