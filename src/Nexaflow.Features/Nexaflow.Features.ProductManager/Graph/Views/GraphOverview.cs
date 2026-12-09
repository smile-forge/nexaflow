using Avalonia;
using Avalonia.Media;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

namespace Nexaflow.Features.ProductManager.Graph.Views;

/// <summary>
/// What the graph's overview shows: each node drawn, a dot in its community's colour, where it is — so the corner map reads
/// as the neighbourhood's shape, with the box of what the viewport shows over it.
/// </summary>
internal sealed class GraphOverview : IPanZoomOverview, IDisposable
{
    private readonly GraphCanvas _canvas;

    public GraphOverview(GraphCanvas canvas)
    {
        _canvas = canvas;
        _canvas.Painted += OnPainted;
    }

    public event EventHandler? Changed;

    public void Draw(DrawingContext context, OverviewPlacement placement)
    {
        if (_canvas.Scene is not { } scene) return;
        foreach (var n in scene.Nodes)
            context.FillRectangle(_canvas.Brush(n.SwatchKey), placement.Of(new Rect(n.X, n.Y, n.Size, n.Size), minSize: 2));
    }

    private void OnPainted(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose() => _canvas.Painted -= OnPainted;
}
