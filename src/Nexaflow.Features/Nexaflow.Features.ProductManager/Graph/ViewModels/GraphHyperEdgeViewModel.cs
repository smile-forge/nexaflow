using Nexaflow.Features.ProductManager.Graph.Model;
using Nexaflow.Services.Initiatives.Graph.Model;

namespace Nexaflow.Features.ProductManager.Graph.ViewModels;

/// <summary>One spoke of a hyperedge: from its connector glyph to one roled endpoint.</summary>
public sealed class HyperSpokeViewModel(GraphNodeViewModel node, string role)
{
    public GraphNodeViewModel Node { get; } = node;
    public string Role { get; } = role;
}

/// <summary>
/// An n-ary hyperedge on the canvas: a connector glyph at the centroid of its endpoints with a spoke to each, coloured by its
/// relationship. The centroid is worked out from where the endpoints are drawn, so the glyph follows them as they move.
/// </summary>
public sealed class GraphHyperEdgeViewModel(GraphHyperEdge model, IReadOnlyList<HyperSpokeViewModel> spokes)
{
    public GraphHyperEdge Model { get; } = model;
    public IReadOnlyList<HyperSpokeViewModel> Spokes { get; } = spokes;

    public string Relationship => Model.Relationship;
    public double Confidence => Model.Confidence;

    /// <summary>Hidden when any endpoint is hidden by the zoom.</summary>
    public bool LodVisible { get; set; } = true;

    public double CenterX => Spokes.Count == 0 ? 0 : Spokes.Average(s => s.Node.CenterX);
    public double CenterY => Spokes.Count == 0 ? 0 : Spokes.Average(s => s.Node.CenterY);

    /// <summary>Fainter for a less certain hyperedge, as a binary edge is.</summary>
    public double StrokeOpacity => 0.25 + (0.55 * Confidence);

    /// <summary>The theme colour of its glyph and spokes.</summary>
    public string GlyphKey => GraphPalette.GlyphKey(Relationship);

    public string Tooltip => $"{Relationship}: {string.Join(", ", Spokes.Select(s => $"{s.Role}={s.Node.Label}"))}";
}
