using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.Model;

/// <summary>
/// How an arc is shaded, in words the theme is asked for later: where it falls on the ramp from the accent to the second
/// accent across its top-level branch, and whether it is a leaf (drawn as a lighter tint of its branch). The centre is
/// neutral.
/// </summary>
public readonly record struct ArcShade(double Ramp, bool IsLeaf, bool IsCentre)
{
    public static ArcShade Centre => new(0, false, true);
}

/// <summary>
/// One arc of the product sunburst — a node, or at the centre the product or the node in focus — with no colour in it yet:
/// its shade and its status are what a view turns into paint, so a theme change repaints it without a rebuild.
/// </summary>
public sealed record ProductArc(
    string Id,
    string Label,
    double Weight,
    ArcShade Shade,
    Status? Status,
    bool HasChildren,
    IReadOnlyList<ProductArc> Children);

/// <summary>
/// The product tree as a sunburst: the centre (the product, or the node in focus) and two rings of what is under it. A
/// node's weight is its number of leaves, so the rings divide by how much is there.
/// </summary>
public static class ProductSunburst
{
    /// <summary>How many rings out from the centre are built.</summary>
    private const int Rings = 2;

    /// <summary>The sunburst centred on <paramref name="focusId"/>, or on the product at null; null for a focus no longer there.</summary>
    public static ProductArc? Build(ProductState state, string productName, string? focusId)
    {
        if (focusId is not null)
            return state.Nodes.ContainsKey(focusId) ? Arc(state, focusId, 0, ArcShade.Centre) : null;

        var roots = ProductAggregator.Roots(state).ToList();
        var children = new List<ProductArc>(roots.Count);
        for (var i = 0; i < roots.Count; i++)
            children.Add(Arc(state, roots[i], 1, ShadeOf(state, roots[i], Ramp(i, roots.Count))));

        return new ProductArc(ProductEditing.RootSentinel, productName, 1, ArcShade.Centre, null, children.Count > 0, children);
    }

    private static ProductArc Arc(ProductState state, string id, int depth, ArcShade shade)
    {
        var node = state.Nodes[id];
        var kids = node.Children.Where(state.Nodes.ContainsKey).ToList();

        var children = new List<ProductArc>();
        if (depth < Rings)
            for (var i = 0; i < kids.Count; i++)
            {
                // The first ring spreads the ramp across its siblings; deeper rings keep their branch's place on it.
                var ramp = depth == 0 ? Ramp(i, kids.Count) : shade.Ramp;
                children.Add(Arc(state, kids[i], depth + 1, ShadeOf(state, kids[i], ramp)));
            }

        return new ProductArc(
            id,
            node.Title,
            Math.Max(1, ProductAggregator.Leaves(state, id).Count),
            shade,
            ProductAggregator.EffectiveStatus(state, id),
            kids.Count > 0,
            children);
    }

    private static ArcShade ShadeOf(ProductState state, string id, double ramp) =>
        new(ramp, IsLeaf: !state.Nodes[id].Children.Any(state.Nodes.ContainsKey), IsCentre: false);

    private static double Ramp(int i, int n) => n <= 1 ? 0.5 : (double)i / (n - 1);
}
