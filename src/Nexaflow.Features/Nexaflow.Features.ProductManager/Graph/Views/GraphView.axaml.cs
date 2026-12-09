using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Nexaflow.Features.ProductManager.Graph.ViewModels;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Visuals.Avalonia.Common.Viewing;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

namespace Nexaflow.Features.ProductManager.Graph.Views;

/// <summary>
/// Draws a <see cref="GraphViewModel"/>: the Graph viewer. What is here is what only a view knows — where the camera stands.
/// A fresh neighbourhood is framed on its focus, scaled so the furthest node shows; a node clicked glides to the middle while
/// its neighbourhood grows around it; the zoom the reader leaves it at decides which node kinds are drawn. Loads the graph
/// the first time the page is shown.
/// </summary>
[ViewFor(typeof(GraphViewModel))]
public partial class GraphView : UserControl, IDisposable
{
    /// <summary>How long the camera takes to bring a clicked node to the middle, or to frame the neighbourhood again.</summary>
    private static readonly TimeSpan Glide = TimeSpan.FromMilliseconds(260);

    /// <summary>The margin, in screen pixels, a framing leaves round the neighbourhood.</summary>
    private const double FrameMargin = 40;

    private GraphViewModel? _model;
    private readonly GraphOverview _overview;
    private bool _framed;

    public GraphView()
    {
        InitializeComponent();
        _overview = new GraphOverview(Canvas);
        Surface.Overview = _overview;

        Canvas.NodeClicked += OnNodeClicked;
        Surface.PropertyChanged += (_, e) =>
        {
            if (e.Property == PanZoomSurface.ShownViewProperty) _model?.ApplyLod(Surface.ShownView.Scale);
            else if (e.Property == BoundsProperty && !_framed) Frame(glide: false);
        };
        Loaded += OnFirstLoaded;
    }

    public GraphView(GraphViewModel model) : this() => DataContext = model;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null) _model.LayoutChanged -= OnLayoutChanged;
        _model = DataContext as GraphViewModel;
        if (_model is not null) _model.LayoutChanged += OnLayoutChanged;
    }

    private async void OnFirstLoaded(object? sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        if (_model is { IsLoaded: false } model) await model.LoadAsync();
        Frame(glide: false);
    }

    /// <summary>A fresh neighbourhood is framed; an expanding one keeps the camera where it is, and only says where it now reaches.</summary>
    private void OnLayoutChanged(bool fresh)
    {
        Surface.Extent = Reach();
        if (fresh) Frame(glide: false);
    }

    private void ResetView_Click(object? sender, RoutedEventArgs e) => Frame(glide: true);

    /// <summary>A click on a node selects it; one that is not the focus first glides to the middle, so the eye stays on it while
    /// its neighbourhood opens round it.</summary>
    private void OnNodeClicked(object? sender, GraphNodeViewModel node)
    {
        if (_model is null) return;
        if (node.Id != _model.FocusNodeId && Surface.Bounds is { Width: > 0, Height: > 0 } box)
        {
            var scale = Surface.View.Scale;
            Surface.MoveTo(new PanZoomView(scale, box.Width / 2 - node.CenterX * scale, box.Height / 2 - node.CenterY * scale), Glide);
        }
        _model.SelectedNode = node;
    }

    /// <summary>
    /// The focus in the middle, at the scale that shows the node furthest from it — not the neighbourhood's bounding box, so
    /// Root and every re-focus put the node they are about dead centre.
    /// </summary>
    private void Frame(bool glide)
    {
        if (_model is not { } model || model.Nodes.Count == 0 || Surface.Bounds is not { Width: > 0, Height: > 0 } box) return;

        var focus = model.Nodes.FirstOrDefault(n => n.Id == model.FocusNodeId) ?? model.Nodes[0];
        double fx = focus.Tx + focus.Size / 2, fy = focus.Ty + focus.Size / 2;

        var reach = 1.0;
        foreach (var n in model.Nodes)
        {
            double dx = n.Tx + n.Size / 2 - fx, dy = n.Ty + n.Size / 2 - fy;
            reach = Math.Max(reach, Math.Sqrt(dx * dx + dy * dy) + n.Size);
        }

        var scale = Math.Clamp((Math.Min(box.Width, box.Height) / 2 - FrameMargin) / reach, Surface.MinScale, Surface.MaxScale);
        var view = new PanZoomView(scale, box.Width / 2 - fx * scale, box.Height / 2 - fy * scale);
        Surface.Extent = Reach();
        if (glide) Surface.MoveTo(view, Glide);
        else Surface.RestoreView(view);
        model.ApplyLod(scale);
        _framed = true;
    }

    /// <summary>Where the neighbourhood reaches, at the places the layout put its nodes — what the overview and Fit reckon with.</summary>
    private CanvasBounds? Reach()
    {
        if (_model is not { Nodes.Count: > 0 } model) return null;
        return PanZoomGeometry.Bounds(model.Nodes.Select(n => (n.Tx, n.Ty, n.Size + 120, n.Size)));   // a label's width beside each
    }

    /// <summary>The page closed.</summary>
    public void Dispose()
    {
        if (_model is not null) _model.LayoutChanged -= OnLayoutChanged;
        Canvas.NodeClicked -= OnNodeClicked;
        Surface.Overview = null;
        _overview.Dispose();
        Canvas.Scene = null;
        _model = null;
    }
}
