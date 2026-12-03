using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>One node fed to a <see cref="SunburstControl"/>. Colour-agnostic: the caller supplies the
/// arc <see cref="Fill"/> and an optional <see cref="StatusFill"/> drawn as a small bar near the arc's
/// outer edge. Label colour is auto-chosen (black/white) for contrast against the fill.</summary>
public sealed class SunburstNode
{
    public required string Id { get; init; }
    public string Label { get; init; } = string.Empty;
    public double Weight { get; init; } = 1;
    public IBrush Fill { get; init; } = Brushes.Gray;
    public IBrush? StatusFill { get; init; }
    public bool HasChildren { get; init; }
    public IReadOnlyList<SunburstNode> Children { get; init; } = [];
}

/// <summary>Right-click payload: the node id and the screen point, in pixels, to place a context menu.</summary>
public sealed record SunburstRightClick(string Id, PixelPoint Screen);

/// <summary>
/// A zoomable two-layer sunburst drawn in <see cref="Render"/>. The focused node is the centre disc,
/// its children the inner ring, grandchildren the outer ring — contiguous, bordered cells. Labels run
/// radially, centred, in a contrast colour. Navigating animates: arcs tween between layouts keyed by node
/// id, so the clicked node expands toward the centre and parent entries fade/grow into the freed space.
/// </summary>
public sealed class SunburstControl : Control
{
    public static readonly StyledProperty<SunburstNode?> RootProperty =
        AvaloniaProperty.Register<SunburstControl, SunburstNode?>(nameof(Root));

    public static readonly StyledProperty<IBrush?> StrokeBrushProperty =
        AvaloniaProperty.Register<SunburstControl, IBrush?>(nameof(StrokeBrush), Brushes.White);

    public SunburstNode? Root { get => GetValue(RootProperty); set => SetValue(RootProperty, value); }

    /// <summary>The cell border colour (defaults to white).</summary>
    public IBrush? StrokeBrush { get => GetValue(StrokeBrushProperty); set => SetValue(StrokeBrushProperty, value); }

    public event EventHandler? CentreClicked;
    public event EventHandler<string>? ArcClicked;
    public event EventHandler<SunburstRightClick>? ArcRightClicked;

    private const double R0 = 0.30, R1 = 0.66, R2 = 1.0;     // contiguous, wide rings (fractions of rMax)
    private const double DurationMs = 380;

    private static readonly IImmutableSolidColorBrush Black = new ImmutableSolidColorBrush(Colors.Black);
    private static readonly IImmutableSolidColorBrush White = new ImmutableSolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF4));
    private static readonly Typeface Regular = new(new FontFamily("Segoe UI"), FontStyle.Normal, FontWeight.Normal);
    private static readonly Typeface SemiBold = new(new FontFamily("Segoe UI"), FontStyle.Normal, FontWeight.SemiBold);

    private sealed class Arc
    {
        public required string Id;
        public int Ring;
        public double F0, F1, RIn, ROut, Alpha = 1;
        public required IBrush Fill;
        public IBrush? Status;
        public string Label = string.Empty;
        public bool HasChildren;
    }

    private List<Arc> _to = [];
    private List<Arc> _from = [];
    private List<Arc> _displayed = [];
    private string? _centerId;
    private bool _animating;
    private bool _frameAsked;
    private readonly Stopwatch _clock = new();
    private Point _centre;
    private double _rMax;

    static SunburstControl()
    {
        FocusableProperty.OverrideDefaultValue<SunburstControl>(false);
        AffectsRender<SunburstControl>(StrokeBrushProperty);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == RootProperty) RootChanged();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        StopAnim();
    }

    private void RootChanged()
    {
        var root = Root;
        var layout = root is null ? [] : Layout(root);
        var newCenter = root?.Id;

        if (_to.Count == 0 || newCenter == _centerId || _displayed.Count == 0)
        {
            _to = _from = _displayed = layout;
            _centerId = newCenter;
            StopAnim();
            InvalidateVisual();
            return;
        }

        _from = _displayed;
        _to = layout;
        _centerId = newCenter;
        StartAnim();
    }

    private void StartAnim()
    {
        _animating = true;
        _clock.Restart();
        AskForFrame();
    }

    private void StopAnim()
    {
        _animating = false;
        _clock.Reset();
    }

    private void AskForFrame()
    {
        if (_frameAsked || TopLevel.GetTopLevel(this) is not { } top) return;
        _frameAsked = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan _)
    {
        _frameAsked = false;
        if (!_animating) return;

        InvalidateVisual();
        if (_clock.Elapsed.TotalMilliseconds >= DurationMs)
        {
            _from = _displayed = _to;
            StopAnim();
            return;
        }
        AskForFrame();
    }

    // ── Layout ────────────────────────────────────────────────────────────────

    private static List<Arc> Layout(SunburstNode root)
    {
        var arcs = new List<Arc>
        {
            new() { Id = root.Id, Ring = 0, F0 = 0, F1 = 1, RIn = 0, ROut = R0,
                    Fill = root.Fill, Label = root.Label, HasChildren = root.HasChildren }
        };
        LayoutRing(root.Children, 0, 1, 1, arcs);
        return arcs;
    }

    private static void LayoutRing(IReadOnlyList<SunburstNode> nodes, double f0, double f1, int ring, List<Arc> arcs)
    {
        if (nodes.Count == 0 || ring > 2) return;
        var (rIn, rOut) = ring == 1 ? (R0, R1) : (R1, R2);
        var total = nodes.Sum(n => Math.Max(n.Weight, 0.0001));
        var f = f0;
        foreach (var n in nodes)
        {
            var span = (f1 - f0) * Math.Max(n.Weight, 0.0001) / total;
            var a = f; var b = f + span; f = b;
            arcs.Add(new Arc { Id = n.Id, Ring = ring, F0 = a, F1 = b, RIn = rIn, ROut = rOut,
                Fill = n.Fill, Status = n.StatusFill, Label = n.Label, HasChildren = n.HasChildren });
            LayoutRing(n.Children, a, b, ring + 1, arcs);
        }
    }

    // ── Render ────────────────────────────────────────────────────────────────

    public override void Render(DrawingContext context)
    {
        var bounds = Bounds.Size;
        context.FillRectangle(Brushes.Transparent, new Rect(bounds)); // hit-test backdrop
        var size = Math.Min(bounds.Width, bounds.Height);
        if (size <= 0) return;
        _centre = new Point(bounds.Width / 2, bounds.Height / 2);
        _rMax = size / 2 - 2;

        var pen = StrokeBrush is { } stroke ? new ImmutablePen(stroke.ToImmutable(), 1) : null;

        var frame = _animating
            ? Interpolate(_from, _to, EaseOutCubic(Math.Min(1, _clock.Elapsed.TotalMilliseconds / DurationMs)))
            : _to;
        _displayed = frame;

        foreach (var arc in frame)
        {
            if (arc.Alpha <= 0.01) continue;
            if (arc.Alpha < 0.999)
            {
                using (context.PushOpacity(arc.Alpha)) DrawArc(context, arc, pen);
            }
            else DrawArc(context, arc, pen);
        }

        if (!_animating)
            foreach (var arc in frame)
                if (arc.Ring == 0) DrawCentreLabel(context, arc);
                else DrawRadialLabel(context, arc);
    }

    private void DrawArc(DrawingContext context, Arc arc, IPen? pen)
    {
        var riPx = arc.RIn * _rMax;
        var roPx = arc.ROut * _rMax;
        DrawBand(context, riPx, roPx, arc.F0, arc.F1, arc.Fill, pen);

        if (arc is { Status: not null, Ring: > 0 })
        {
            var outer = roPx - 3.5;
            var inner = outer - 4;
            if (inner > riPx + 1)
            {
                var pad = (arc.F1 - arc.F0) * 0.2;
                DrawBand(context, inner, outer, arc.F0 + pad, arc.F1 - pad, arc.Status!, null);
            }
        }
    }

    private void DrawBand(DrawingContext context, double ri, double ro, double f0, double f1, IBrush fill, IPen? pen)
    {
        if (f1 - f0 >= 0.9999)   // full circle: draw a disc / annulus, never split (a split leaves a seam)
        {
            if (ri <= 0.5) { context.DrawEllipse(fill, pen, _centre, ro, ro); return; }
            var ring = new StreamGeometry();
            using (var rc = ring.Open())
            {
                rc.SetFillRule(FillRule.EvenOdd);   // the inner circle a hole, with no radial seam
                CircleFigure(rc, ro, SweepDirection.Clockwise);
                CircleFigure(rc, ri, SweepDirection.CounterClockwise);
            }
            context.DrawGeometry(fill, pen, ring);
            return;
        }
        if (f1 - f0 < 1e-5) return;

        var o0 = Polar(ro, f0); var o1 = Polar(ro, f1);
        var i1 = Polar(ri, f1); var i0 = Polar(ri, f0);
        var large = (f1 - f0) > 0.5;

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(i0, isFilled: true);
            ctx.LineTo(o0);
            ctx.ArcTo(o1, new Size(ro, ro), 0, large, SweepDirection.Clockwise);
            ctx.LineTo(i1);
            if (ri > 0.01) ctx.ArcTo(i0, new Size(ri, ri), 0, large, SweepDirection.CounterClockwise);
            ctx.EndFigure(isClosed: true);
        }
        context.DrawGeometry(fill, pen, geo);
    }

    private Point Polar(double r, double frac)
    {
        var theta = -Math.PI / 2 + frac * 2 * Math.PI;
        return new Point(_centre.X + r * Math.Cos(theta), _centre.Y + r * Math.Sin(theta));
    }

    private void CircleFigure(StreamGeometryContext ctx, double r, SweepDirection dir)
    {
        var top = new Point(_centre.X, _centre.Y - r);
        var bottom = new Point(_centre.X, _centre.Y + r);
        ctx.BeginFigure(top, isFilled: true);
        ctx.ArcTo(bottom, new Size(r, r), 0, true, dir);
        ctx.ArcTo(top, new Size(r, r), 0, true, dir);
        ctx.EndFigure(isClosed: true);
    }

    private void DrawCentreLabel(DrawingContext context, Arc arc)
    {
        if (string.IsNullOrWhiteSpace(arc.Label)) return;
        var ft = Text(arc.Label, 13, SemiBold, R0 * _rMax * 1.7, Contrast(arc.Fill));
        context.DrawText(ft, new Point(_centre.X - ft.Width / 2, _centre.Y - ft.Height / 2));
    }

    private void DrawRadialLabel(DrawingContext context, Arc arc)
    {
        if (string.IsNullOrWhiteSpace(arc.Label)) return;
        var fmid = (arc.F0 + arc.F1) / 2;
        var rmid = (arc.RIn + arc.ROut) / 2 * _rMax;
        var ringWidth = (arc.ROut - arc.RIn) * _rMax;
        var thickness = (arc.F1 - arc.F0) * 2 * Math.PI * rmid;
        if (thickness < 11 || ringWidth < 24) return;

        var ft = Text(arc.Label, 11, Regular, ringWidth - 12, Contrast(arc.Fill));
        var degrees = -90 + fmid * 360 + (fmid > 0.5 ? 180 : 0);   // radial, flipped on the left so it reads upright
        var c = Polar(rmid, fmid);
        var about = Matrix.CreateTranslation(-c.X, -c.Y) * Matrix.CreateRotation(Matrix.ToRadians(degrees)) * Matrix.CreateTranslation(c.X, c.Y);
        using (context.PushTransform(about))
            context.DrawText(ft, new Point(c.X - ft.Width / 2, c.Y - ft.Height / 2));   // centre the ACTUAL glyphs at the centroid
    }

    private static FormattedText Text(string s, double size, Typeface typeface, double maxWidth, IBrush brush) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush)
        { MaxTextWidth = Math.Max(1, maxWidth), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };

    private static IBrush Contrast(IBrush fill)
    {
        var c = (fill as ISolidColorBrush)?.Color ?? Colors.Gray;
        var luminance = 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;
        return luminance > 150 ? Black : White;
    }

    // ── Interpolation ───────────────────────────────────────────────────────────

    private static double EaseOutCubic(double t) => 1 - Math.Pow(1 - t, 3);
    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static List<Arc> Interpolate(List<Arc> from, List<Arc> to, double t)
    {
        var fromById = new Dictionary<string, Arc>();
        foreach (var a in from) fromById[a.Id] = a;
        var toIds = new HashSet<string>(to.Select(a => a.Id));
        var result = new List<Arc>(to.Count + from.Count);

        foreach (var ta in to)
            result.Add(fromById.TryGetValue(ta.Id, out var fa) ? Tween(fa, ta, t, 1) : Tween(Collapsed(ta), ta, t, t));

        foreach (var fa in from)
            if (!toIds.Contains(fa.Id))
                result.Add(Tween(fa, Collapsed(fa), t, 1 - t));

        return result;
    }

    private static Arc Collapsed(Arc a)
    {
        var mid = (a.F0 + a.F1) / 2;
        return new Arc { Id = a.Id, Ring = a.Ring, F0 = mid, F1 = mid, RIn = a.RIn, ROut = a.ROut,
            Fill = a.Fill, Status = a.Status, Label = a.Label, HasChildren = a.HasChildren };
    }

    private static Arc Tween(Arc a, Arc b, double t, double alpha) => new()
    {
        Id = b.Id, Ring = b.Ring,
        F0 = Lerp(a.F0, b.F0, t), F1 = Lerp(a.F1, b.F1, t),
        RIn = Lerp(a.RIn, b.RIn, t), ROut = Lerp(a.ROut, b.ROut, t),
        Fill = b.Fill, Status = b.Status, Label = b.Label, HasChildren = b.HasChildren, Alpha = alpha
    };

    // ── Hit-testing (against the at-rest layout) ─────────────────────────────────

    /// <summary>The node drawn at <paramref name="p"/>, a point in the control's own coordinates, as it is at rest.</summary>
    internal string? HitTest(Point p)
    {
        var dx = p.X - _centre.X; var dy = p.Y - _centre.Y;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        var frac = (Math.Atan2(dy, dx) + Math.PI / 2) / (2 * Math.PI);
        frac -= Math.Floor(frac);

        foreach (var a in _to)
        {
            if (dist < a.RIn * _rMax || dist > a.ROut * _rMax) continue;
            if (a.Ring == 0 || (frac >= a.F0 && frac < a.F1)) return a.Id;
        }
        return null;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        Cursor = HitTest(e.GetPosition(this)) is null ? Cursor.Default : new Cursor(StandardCursorType.Hand);
        base.OnPointerMoved(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        var at = e.GetPosition(this);
        if (HitTest(at) is { } id)
        {
            if (e.InitialPressMouseButton == MouseButton.Left)
            {
                if (_to.FirstOrDefault(a => a.Ring == 0)?.Id == id) CentreClicked?.Invoke(this, EventArgs.Empty);
                else ArcClicked?.Invoke(this, id);
            }
            else if (e.InitialPressMouseButton == MouseButton.Right)
            {
                ArcRightClicked?.Invoke(this, new SunburstRightClick(id, this.PointToScreen(at)));
            }
        }
        base.OnPointerReleased(e);
    }
}
