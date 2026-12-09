using Nexaflow.Services.Initiatives.Graph.Model;

namespace Nexaflow.Features.ProductManager.Graph.ViewModels;

/// <summary>
/// A binary edge on the canvas, drawn between its two nodes' centres wherever they are — so it follows them as they ease
/// into place without keeping any position of its own.
/// </summary>
public sealed class GraphEdgeViewModel(GraphEdge model, GraphNodeViewModel from, GraphNodeViewModel to)
{
    public GraphEdge Model { get; } = model;
    public GraphNodeViewModel From { get; } = from;
    public GraphNodeViewModel To { get; } = to;

    /// <summary>Hidden when either end is hidden by the zoom — an edge to nowhere reads as noise.</summary>
    public bool LodVisible { get; set; } = true;

    public string Relationship => Model.Relationship;
    public double Confidence => Model.Confidence;

    /// <summary>An inferred (name-resolved) edge is drawn dashed and fainter; an extracted one (confidence 1) solid.</summary>
    public bool IsInferred => Model.Confidence < 0.999;

    /// <summary>Opacity scales with confidence, so weak guesses read as tentative.</summary>
    public double StrokeOpacity => 0.2 + (0.6 * Model.Confidence);
}
