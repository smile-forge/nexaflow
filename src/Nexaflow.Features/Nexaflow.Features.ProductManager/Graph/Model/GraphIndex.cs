using Nexaflow.Services.Initiatives.Graph.Model;

namespace Nexaflow.Features.ProductManager.Graph.Model;

/// <summary>One community present in a neighbourhood: how many of its nodes are there, and the one that names it.</summary>
public sealed record CommunityGroup(int Id, string Label, int Count);

/// <summary>
/// A knowledge graph indexed for walking it: each node by id, who is next to whom (a hyperedge makes every pair of its
/// endpoints neighbours), and the questions the Graph viewer asks of it — where to open, what lies within so many hops of a
/// node, which communities that neighbourhood holds, and which of it to keep when it is too big to draw. Built once per
/// load, off the UI thread.
/// </summary>
public sealed class GraphIndex
{
    private readonly Dictionary<string, GraphNode> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _adjacency = new(StringComparer.Ordinal);
    private readonly List<GraphNode> _nodes = [];
    private readonly List<GraphEdge> _edges = [];
    private readonly List<GraphHyperEdge> _hyperEdges = [];

    private GraphIndex(KnowledgeGraph graph)
    {
        foreach (var n in graph.Nodes.OrderBy(n => n.Id, StringComparer.Ordinal))
            if (_byId.TryAdd(n.Id, n)) _nodes.Add(n);

        foreach (var e in graph.Edges)
            if (_byId.ContainsKey(e.Source) && _byId.ContainsKey(e.Target))
            {
                _edges.Add(e);
                Connect(e.Source, e.Target);
            }

        foreach (var h in graph.HyperEdges)
        {
            if (h.Endpoints.All(e => _byId.ContainsKey(e.Node))) _hyperEdges.Add(h);
            for (var i = 0; i < h.Endpoints.Count; i++)
                for (var j = i + 1; j < h.Endpoints.Count; j++)
                    Connect(h.Endpoints[i].Node, h.Endpoints[j].Node);
        }

        Summary = $"{graph.Nodes.Count:N0} nodes · {graph.Edges.Count:N0} edges · {graph.HyperEdges.Count:N0} hyperedges";
    }

    public static GraphIndex Of(KnowledgeGraph graph) => new(graph);

    /// <summary>Every node, in id order.</summary>
    public IReadOnlyList<GraphNode> Nodes => _nodes;

    /// <summary>The binary edges whose two ends are both in the graph.</summary>
    public IReadOnlyList<GraphEdge> Edges => _edges;

    /// <summary>The hyperedges whose endpoints are all in the graph.</summary>
    public IReadOnlyList<GraphHyperEdge> HyperEdges => _hyperEdges;

    /// <summary>"n nodes · n edges · n hyperedges", for the page's context.</summary>
    public string Summary { get; }

    public GraphNode? Node(string? id) => id is not null && _byId.TryGetValue(id, out var n) ? n : null;

    /// <summary>
    /// The node to open on: a product node no other product node contains, preferring the one with the most beneath it, so a
    /// forest of top-level groups opens on its biggest tree.
    /// </summary>
    public GraphNode? PickRoot()
    {
        var childrenOf = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var contained = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in _edges)
            if (e.Relationship == EdgeRelationship.Contains)
            {
                if (!childrenOf.TryGetValue(e.Source, out var list)) childrenOf[e.Source] = list = [];
                list.Add(e.Target);
                contained.Add(e.Target);
            }

        var roots = _nodes.Where(n => n.Type == NodeType.Product && !contained.Contains(n.Id)).ToList();
        if (roots.Count == 0) return _nodes.FirstOrDefault(n => n.Type == NodeType.Product) ?? _nodes.FirstOrDefault();
        if (roots.Count == 1) return roots[0];
        return roots.OrderByDescending(r => Reach(r.Id, childrenOf)).ThenBy(r => r.Id, StringComparer.Ordinal).First();
    }

    /// <summary>Every node within <paramref name="radius"/> hops of <paramref name="start"/>, with its distance.</summary>
    public Dictionary<string, int> Within(string start, int radius)
    {
        var dist = new Dictionary<string, int>(StringComparer.Ordinal) { [start] = 0 };
        var queue = new Queue<string>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            if (dist[u] >= radius || !_adjacency.TryGetValue(u, out var neighbours)) continue;
            foreach (var v in neighbours)
                if (dist.TryAdd(v, dist[u] + 1)) queue.Enqueue(v);
        }
        return dist;
    }

    /// <summary>
    /// The communities a neighbourhood holds, largest first: each named by its most representative node — nearest the focus,
    /// then product, file, type, member.
    /// </summary>
    public IReadOnlyList<CommunityGroup> Communities(IReadOnlyDictionary<string, int> dist)
    {
        var groups = new Dictionary<int, (int Count, string Label, int Rank, int Dist)>();
        foreach (var (id, d) in dist)
        {
            if (Node(id) is not { Community: int c } node) continue;
            var label = LabelOf(node);
            var rank = KindRank(node.Type);
            if (!groups.TryGetValue(c, out var g)) { groups[c] = (1, label, rank, d); continue; }
            var better = d < g.Dist || (d == g.Dist && rank < g.Rank);
            groups[c] = (g.Count + 1, better ? label : g.Label, better ? rank : g.Rank, better ? d : g.Dist);
        }

        return [.. groups.OrderByDescending(g => g.Value.Count).ThenBy(g => g.Key)
                         .Select(g => new CommunityGroup(g.Key, g.Value.Label, g.Value.Count))];
    }

    /// <summary>
    /// The nodes of a neighbourhood that are drawn: all but those of a hidden community (the focus is always kept), then — past
    /// <paramref name="cap"/> — the nearest by hop and kind. <paramref name="overflow"/> is how many the cap left out, which
    /// the page reports rather than dropping them silently.
    /// </summary>
    public HashSet<string> Shown(IReadOnlyDictionary<string, int> dist, string focus, IReadOnlySet<int> hiddenCommunities,
                                 int cap, out int overflow)
    {
        var visible = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in dist.Keys)
        {
            if (id != focus && Node(id) is { Community: int c } && hiddenCommunities.Contains(c)) continue;
            visible.Add(id);
        }

        overflow = 0;
        if (visible.Count <= cap) return visible;

        var kept = visible
            .OrderBy(id => dist.TryGetValue(id, out var d) ? d : int.MaxValue)
            .ThenBy(id => Node(id) is { } n ? KindRank(n.Type) : 9)
            .ThenBy(id => id, StringComparer.Ordinal)
            .Take(cap)
            .ToHashSet(StringComparer.Ordinal);
        kept.Add(focus);
        overflow = visible.Count - kept.Count;
        return kept;
    }

    /// <summary>A node's label, or its id when it has none.</summary>
    public static string LabelOf(GraphNode node) => string.IsNullOrEmpty(node.Label) ? node.Id : node.Label;

    /// <summary>Product before file before type before anything finer — the order a node is kept or named by.</summary>
    public static int KindRank(string kind) => kind switch
    {
        NodeType.Product => 0,
        NodeType.File    => 1,
        NodeType.Type    => 2,
        _                => 3,
    };

    private void Connect(string a, string b)
    {
        if (!_adjacency.TryGetValue(a, out var la)) _adjacency[a] = la = [];
        la.Add(b);
        if (!_adjacency.TryGetValue(b, out var lb)) _adjacency[b] = lb = [];
        lb.Add(a);
    }

    private static int Reach(string start, IReadOnlyDictionary<string, List<string>> childrenOf)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { start };
        var queue = new Queue<string>();
        queue.Enqueue(start);
        while (queue.Count > 0)
        {
            if (!childrenOf.TryGetValue(queue.Dequeue(), out var children)) continue;
            foreach (var c in children) if (seen.Add(c)) queue.Enqueue(c);
        }
        return seen.Count;
    }
}
