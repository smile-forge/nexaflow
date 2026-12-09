using System.Collections.Specialized;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Rendering;
using Nexaflow.Features.ProductManager.Graph.ViewModels;

namespace Nexaflow.Features.ProductManager.Graph.Views;

/// <summary>
/// The graph's neighbourhood, drawn in one pass: edges, then hyperedges (a connector glyph with a spoke to each endpoint),
/// then the nodes — filled with their community's swatch, sized by kind — and their labels. It lives in a
/// <c>PanZoomSurface</c>, drawn in the layout's own coordinates (centred on the origin, so negative too), which the surface
/// moves and scales.
/// <para>
/// One control rather than an element per node and per edge: a neighbourhood is up to 700 nodes and several times as many
/// edges, and each frame of a re-layout moves all of them. Here a frame is one paint. Nodes ease toward where the layout
/// put them a frame at a time, and a node a re-focus revealed grows in from small.
/// </para>
/// <para>
/// What is drawn and where is the view-model's (<see cref="GraphViewModel"/>); what a click means — select, re-focus — is too.
/// This only says which node a click landed on.
/// </para>
/// </summary>
public sealed class GraphCanvas : Control, ICustomHitTest
{
    public static readonly StyledProperty<GraphViewModel?> SceneProperty =
        AvaloniaProperty.Register<GraphCanvas, GraphViewModel?>(nameof(Scene));

    /// <summary>How far a press may wander and still be a click on a node rather than the start of a pan.</summary>
    private const double ClickSlop = 4;

    /// <summary>The share of the way to its target a node covers each frame.</summary>
    private const double Ease = 0.22;

    /// <summary>How long a revealed node takes to grow in.</summary>
    private static readonly TimeSpan GrowIn = TimeSpan.FromMilliseconds(280);

    private static readonly Typeface LabelFace = new(FontFamily.Default);
    private const double LabelSize = 11;

    private static readonly ImmutableDashStyle EdgeDash = new([3.0, 2.5], 0);
    private static readonly ImmutableDashStyle SpokeDash = new([2.0, 2.0], 0);

    private readonly Dictionary<string, IImmutableBrush> _brushes = [];
    private readonly Dictionary<(int Opacity, bool Dashed), IPen> _edgePens = [];
    private readonly Dictionary<GraphNodeViewModel, FormattedText> _labels = [];
    private readonly Dictionary<GraphNodeViewModel, TimeSpan?> _growing = [];

    private bool _frameAsked;
    private TimeSpan _lastFrame;
    private bool _easing;
    private Point? _pressedAt;
    private GraphNodeViewModel? _pressedNode;
    private GraphNodeViewModel? _hovered;

    public GraphCanvas()
    {
        ClipToBounds = false;
        ActualThemeVariantChanged += (_, _) => Retheme();
    }

    /// <summary>The neighbourhood drawn.</summary>
    public GraphViewModel? Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    /// <summary>A node was clicked (pressed and released without a pan).</summary>
    public event EventHandler<GraphNodeViewModel>? NodeClicked;

    /// <summary>Something drawn moved or changed — for an overview drawn from the same scene.</summary>
    public event EventHandler? Painted;

    /// <summary>The whole plane is the canvas's: what it draws is wherever the layout put it, outside its own bounds included.</summary>
    public bool HitTest(Point point) => true;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SceneProperty) return;

        if (change.OldValue is GraphViewModel old)
        {
            old.LayoutChanged -= OnLayoutChanged;
            old.SceneChanged -= OnSceneChanged;
            old.Nodes.CollectionChanged -= OnNodesChanged;
        }
        _labels.Clear();
        _growing.Clear();
        if (change.NewValue is GraphViewModel scene)
        {
            scene.LayoutChanged += OnLayoutChanged;
            scene.SceneChanged += OnSceneChanged;
            scene.Nodes.CollectionChanged += OnNodesChanged;
        }
        Repaint();
    }

    private void OnLayoutChanged(bool fresh) => StartEasing();

    private void OnSceneChanged() => Repaint();

    private void OnNodesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset) _growing.Clear();
        if (e.OldItems is { } gone) foreach (GraphNodeViewModel n in gone) { _growing.Remove(n); _labels.Remove(n); }
        if (e.NewItems is { } come) foreach (GraphNodeViewModel n in come) if (n.IsNew) _growing[n] = null;
        if (_growing.Count > 0) StartEasing();
        Repaint();
    }

    private void Repaint()
    {
        InvalidateVisual();
        Painted?.Invoke(this, EventArgs.Empty);
    }

    // ── Easing into place, a frame at a time ─────────────────────────────────

    private void StartEasing()
    {
        _easing = true;
        AskForFrame();
    }

    private void AskForFrame()
    {
        if (_frameAsked || TopLevel.GetTopLevel(this) is not { } top) return;
        _frameAsked = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan now)
    {
        _frameAsked = false;
        _lastFrame = now;
        if (Scene is not { } scene) return;

        var moving = false;
        if (_easing)
        {
            double furthest = 0;
            foreach (var n in scene.Nodes)
            {
                double dx = n.Tx - n.X, dy = n.Ty - n.Y;
                n.X += dx * Ease;
                n.Y += dy * Ease;
                furthest = Math.Max(furthest, Math.Abs(dx) + Math.Abs(dy));
            }
            if (furthest < 0.5)
            {
                foreach (var n in scene.Nodes) { n.X = n.Tx; n.Y = n.Ty; }
                _easing = false;
            }
            moving = _easing;
        }

        foreach (var node in _growing.Keys.ToList())
        {
            var started = _growing[node] ??= now;
            if (now - started >= GrowIn) _growing.Remove(node);
        }
        moving |= _growing.Count > 0;

        Repaint();
        if (moving) AskForFrame();
    }

    /// <summary>How grown a revealed node is: from a fifth of its size up to whole, overshooting a little as it lands.</summary>
    private double GrowthOf(GraphNodeViewModel node)
    {
        if (!_growing.TryGetValue(node, out var started)) return 1;
        if (started is not { } at) return 0.2;
        var t = Math.Clamp((_lastFrame - at).TotalMilliseconds / GrowIn.TotalMilliseconds, 0, 1);
        // Back ease out (amplitude 0.3): f(t) = 1 − g(1 − t), g(u) = u³ − a·u·sin(πu).
        var u = 1 - t;
        var eased = 1 - (u * u * u - 0.3 * u * Math.Sin(Math.PI * u));
        return 0.2 + 0.8 * eased;
    }

    // ── Painting ─────────────────────────────────────────────────────────────

    public override void Render(DrawingContext context)
    {
        if (Scene is not { } scene) return;

        var muted = Brush("TextMutedBrush");
        foreach (var e in scene.Edges)
        {
            if (!e.LodVisible) continue;
            context.DrawLine(EdgePen(muted, e.StrokeOpacity, e.IsInferred),
                new Point(e.From.CenterX, e.From.CenterY), new Point(e.To.CenterX, e.To.CenterY));
        }

        var ground = Brush("BgBrush");
        if (scene.ShowHyperEdges)
            foreach (var h in scene.HyperEdges)
            {
                if (!h.LodVisible) continue;
                var glyph = Brush(h.GlyphKey);
                using (context.PushOpacity(h.StrokeOpacity))
                {
                    var centre = new Point(h.CenterX, h.CenterY);
                    var spoke = new ImmutablePen(glyph, 1, SpokeDash);
                    foreach (var s in h.Spokes) context.DrawLine(spoke, centre, new Point(s.Node.CenterX, s.Node.CenterY));
                    context.DrawEllipse(glyph, new ImmutablePen(ground, 1), centre, 5.5, 5.5);
                }
            }

        var outline = new ImmutablePen(ground, 1);
        var text = Brush("TextBrush");
        var accent = Brush("AccentBrush");
        foreach (var n in scene.Nodes)
        {
            if (!n.LodVisible) continue;
            var growth = GrowthOf(n);
            var size = n.Size * growth;
            var box = new Rect(n.CenterX - size / 2, n.CenterY - size / 2, size, size);
            var radius = Math.Min(7, size / 2);

            context.DrawRectangle(Brush(n.SwatchKey), outline, box, radius, radius);

            if (ReferenceEquals(n, scene.SelectedNode) || ReferenceEquals(n, _hovered))
            {
                var ring = box.Inflate(3);
                var pen = new ImmutablePen(ReferenceEquals(n, scene.SelectedNode) ? accent : text,
                                           ReferenceEquals(n, scene.SelectedNode) ? 2 : 1);
                context.DrawRectangle(null, pen, ring, radius + 3, radius + 3);
            }

            if (growth < 1) continue;
            var label = LabelOf(n, text);
            context.DrawText(label, new Point(n.X + n.Size + 4, n.CenterY - label.Height / 2));
        }
    }

    private FormattedText LabelOf(GraphNodeViewModel node, IBrush brush)
    {
        if (_labels.TryGetValue(node, out var label)) return label;
        label = new FormattedText(node.Label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelFace, LabelSize, brush);
        _labels[node] = label;
        return label;
    }

    private IPen EdgePen(IBrush stroke, double opacity, bool dashed)
    {
        var level = (int)Math.Round(Math.Clamp(opacity, 0, 1) * 20);   // twenty steps of opacity is finer than the eye reads
        if (_edgePens.TryGetValue((level, dashed), out var pen)) return pen;

        var colour = stroke is ISolidColorBrush solid ? solid.Color : Colors.Gray;
        pen = new ImmutablePen(new ImmutableSolidColorBrush(colour, level / 20.0), 1.4, dashed ? EdgeDash : null);
        _edgePens[(level, dashed)] = pen;
        return pen;
    }

    /// <summary>A theme resource, in the theme shown — kept until the theme changes.</summary>
    internal IImmutableBrush Brush(string key)
    {
        if (_brushes.TryGetValue(key, out var brush)) return brush;
        brush = this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush b ? b.ToImmutable() : Brushes.Gray;
        _brushes[key] = brush;
        return brush;
    }

    private void Retheme()
    {
        _brushes.Clear();
        _edgePens.Clear();
        _labels.Clear();
        Repaint();
    }

    // ── Pointing ─────────────────────────────────────────────────────────────

    /// <summary>The node under <paramref name="at"/> (in the canvas's coordinates), the topmost first; its label counts as it.</summary>
    public GraphNodeViewModel? NodeAt(Point at)
    {
        if (Scene is not { } scene) return null;
        for (var i = scene.Nodes.Count - 1; i >= 0; i--)
        {
            var n = scene.Nodes[i];
            if (!n.LodVisible) continue;
            if (new Rect(n.X, n.Y, n.Size, n.Size).Inflate(2).Contains(at)) return n;
            if (_labels.TryGetValue(n, out var label)
                && new Rect(n.X + n.Size + 4, n.CenterY - label.Height / 2, label.Width, label.Height).Contains(at)) return n;
        }
        return null;
    }

    private GraphHyperEdgeViewModel? GlyphAt(Point at)
    {
        if (Scene is not { ShowHyperEdges: true } scene) return null;
        foreach (var h in scene.HyperEdges)
        {
            double dx = at.X - h.CenterX, dy = at.Y - h.CenterY;
            if (h.LodVisible && dx * dx + dy * dy <= 36) return h;
        }
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressedNode = NodeAt(e.GetPosition(this));
        _pressedAt = TopLevel.GetTopLevel(this) is { } top ? e.GetPosition(top) : null;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        var node = _pressedNode;
        var from = _pressedAt;
        _pressedNode = null;
        _pressedAt = null;
        if (node is null || from is not { } start || TopLevel.GetTopLevel(this) is not { } top) return;

        var moved = e.GetPosition(top) - start;
        if (Math.Abs(moved.X) + Math.Abs(moved.Y) > ClickSlop) return;   // it was a pan
        NodeClicked?.Invoke(this, node);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var at = e.GetPosition(this);
        var node = NodeAt(at);
        var glyph = node is null ? GlyphAt(at) : null;

        Cursor = node is null ? null : new Cursor(StandardCursorType.Hand);
        ToolTip.SetTip(this, node?.Label ?? glyph?.Tooltip);
        if (ReferenceEquals(node, _hovered)) return;
        _hovered = node;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ToolTip.SetTip(this, null);
        if (_hovered is null) return;
        _hovered = null;
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _easing = false;
        _growing.Clear();
    }
}
