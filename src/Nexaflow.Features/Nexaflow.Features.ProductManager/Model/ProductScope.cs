using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.Model;

/// <summary>How far along a product is, counted over its whole tree.</summary>
public sealed record ProductProgress(int Nodes, int Leaves, int DoneLeaves, int Faulted);

/// <summary>
/// What the Product page reports of the part of the tree in focus — a node's subtree, or at the product root the whole
/// product: how its leaves split by status, which of them need attention, and the path down to it.
/// </summary>
public static class ProductScope
{
    /// <summary>How far along the whole product is: its nodes, its leaves and how many of them are done, and how many nodes
    /// are faulted — the folder viewlet's one line.</summary>
    public static ProductProgress Progress(ProductState state)
    {
        var leaves = state.Nodes.Values.Where(n => n.Children.All(c => !state.Nodes.ContainsKey(c))).ToList();
        return new ProductProgress(
            state.Nodes.Count,
            leaves.Count,
            leaves.Count(n => n.Status == Status.Done),
            state.Nodes.Values.Count(n => n.Status == Status.Faulted));
    }

    /// <summary>The leaves in scope: a node's, or every leaf of the product at the root.</summary>
    public static IReadOnlyList<string> Leaves(ProductState state, string? focusId) =>
        focusId is null
            ? [.. state.Nodes.Where(kv => kv.Value.Children.All(c => !state.Nodes.ContainsKey(c))).Select(kv => kv.Key)]
            : ProductAggregator.Leaves(state, focusId);

    /// <summary>How the leaves in scope split by their effective status.</summary>
    public static ProductAggregator.StatusCount Breakdown(ProductState state, string? focusId)
    {
        if (focusId is not null) return ProductAggregator.StatusBreakdown(state, focusId);

        int should = 0, shouldnt = 0, done = 0, faulted = 0;
        foreach (var id in Leaves(state, null))
            switch (ProductAggregator.EffectiveStatus(state, id))
            {
                case Status.Should:   should++;   break;
                case Status.Shouldnt: shouldnt++; break;
                case Status.Done:     done++;     break;
                case Status.Faulted:  faulted++;  break;
            }
        return new ProductAggregator.StatusCount(should, shouldnt, done, faulted);
    }

    /// <summary>The faulted nodes in scope, each with its note — the leaks that must not vanish.</summary>
    public static IReadOnlyList<ProductAggregator.AttentionNode> NeedsAttention(ProductState state, string? focusId) =>
        focusId is null
            ? [.. state.Nodes.Keys.Where(id => ProductAggregator.IsLocallyFaulted(state, id))
                  .Select(id => new ProductAggregator.AttentionNode(id, state.Nodes[id].Title, Status.Faulted, state.Nodes[id].Note))]
            : ProductAggregator.NeedsAttention(state, focusId);

    /// <summary>The way down to the focus, product first: each step's label and node id (null for the product itself).</summary>
    public static IReadOnlyList<(string Label, string? NodeId)> PathTo(ProductState state, string productName, string? focusId)
    {
        var path = new List<(string Label, string? NodeId)> { (productName, null) };
        if (focusId is null) return path;

        var chain = new List<string>();
        var seen = new HashSet<string>();
        for (var cur = focusId; cur is not null && state.Nodes.TryGetValue(cur, out var n) && seen.Add(cur); cur = n.Parent)
            chain.Insert(0, cur);
        foreach (var id in chain) path.Add((state.Nodes[id].Title, id));
        return path;
    }
}
