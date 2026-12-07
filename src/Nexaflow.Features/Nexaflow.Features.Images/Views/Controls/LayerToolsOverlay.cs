using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;
using Nexaflow.Features.Images.ViewModels;
using SkiaSharp;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// The Paint and Move tools' hands on the edit canvas, over the editing chrome while either is out: the brush's outline at the
/// pointer and its strokes — a pen's pressure taken from each point it reports, the points between two moves included — the
/// eyedropper's and the fill's clicks, a layer dragged, and the transform's frame with its handles. Laid out at the canvas's size,
/// as the chrome is; what it reports is in canvas pixels.
/// </summary>
public sealed class LayerToolsOverlay : Control, ICustomHitTest
{
    private const double HandleSize = 9;
    private const double GrabReach = 8;
    private const double RotateReach = 26;

    private static readonly Cursor Arrow = new(StandardCursorType.Arrow), Cross = new(StandardCursorType.Cross), Move = new(StandardCursorType.SizeAll),
                                   Hidden = new(StandardCursorType.None), Hand = new(StandardCursorType.Hand),
                                   NorthWestSouthEast = new(StandardCursorType.TopLeftCorner), NorthEastSouthWest = new(StandardCursorType.TopRightCorner),
                                   NorthSouth = new(StandardCursorType.SizeNorthSouth), WestEast = new(StandardCursorType.SizeWestEast);

    private enum Drag
    {
        None,
        Stroke,
        Move,
        Handle,
    }

    private ArtistViewModel? _viewer;
    private double _zoom = 1;
    private Point? _pointer;
    private Drag _drag;

    public LayerToolsOverlay()
    {
        Focusable = true;
        IsHitTestVisible = false;
    }

    /// <summary>The surface's zoom, so the chrome keeps one size on screen.</summary>
    public double Zoom
    {
        get => _zoom;
        set { _zoom = Math.Max(0.01, value); InvalidateVisual(); }
    }

    public void Attach(ArtistViewModel viewer)
    {
        _viewer = viewer;
        viewer.PropertyChanged += OnChanged;
        viewer.Editor.PropertyChanged += OnChanged;
        viewer.Painting.PropertyChanged += OnChanged;
        viewer.Arranging.PropertyChanged += OnChanged;
        Follow();
    }

    public void Detach()
    {
        if (_viewer is null) return;
        Finish(cancelled: true, null);
        _viewer.PropertyChanged -= OnChanged;
        _viewer.Editor.PropertyChanged -= OnChanged;
        _viewer.Painting.PropertyChanged -= OnChanged;
        _viewer.Arranging.PropertyChanged -= OnChanged;
        _viewer = null;
        Follow();
    }

    /// <summary>Hit everywhere while it takes the pointer, so a stroke can begin anywhere on the canvas.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        Follow();
        InvalidateVisual();
    }

    // Takes the pointer only while the Paint or Move tool is out; otherwise presses go to the chrome beneath.
    private void Follow()
    {
        bool active = _viewer is { IsEditing: true } viewer && (viewer.Editor.IsPaintTool || viewer.Editor.IsMoveTool);
        IsHitTestVisible = active;
        Cursor = !active ? null : _viewer!.Editor.IsMoveTool ? Move : _viewer.Painting.PaintsWithTip ? Hidden : Cross;
    }

    private SKMatrix? ToCanvas => _viewer?.Canvas?.DocumentToCanvas;

    // A point on the layout to canvas pixels.
    private SKPoint? OnCanvas(Point at)
        => ToCanvas is { } toLayout && toLayout.TryInvert(out var toCanvas) ? toCanvas.MapPoint(new SKPoint((float)at.X, (float)at.Y)) : null;

    private Point OnLayout(SKPoint at) => ToCanvas is { } m ? Av(m.MapPoint(at)) : Av(at);

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Transparent;

    // ── Drawing ─────────────────────────────────────────────────────────────

    public override void Render(DrawingContext context)
    {
        if (!IsHitTestVisible || _viewer is not { } viewer) return;
        double px = 1 / _zoom;

        if (viewer.Editor.IsPaintTool && viewer.Painting.PaintsWithTip && _pointer is { } pointer && ToCanvas is { } toLayout)
        {
            // The tip's outline at the pointer, light over dark so it shows on any picture.
            double radius = viewer.Painting.Size / 2 * Math.Sqrt(Math.Abs(toLayout.ScaleX * toLayout.ScaleY - toLayout.SkewX * toLayout.SkewY));
            radius = Math.Max(radius, 2 * px);
            context.DrawEllipse(null, new Pen(Brush("BgBrush"), 3 * px), pointer, radius, radius);
            context.DrawEllipse(null, new Pen(Brush("TextBrush"), px), pointer, radius, radius);
        }

        if (viewer.Editor.IsMoveTool && viewer.Arranging.Frame is { } frame)
        {
            var corners = frame.Corners.Select(OnLayout).ToArray();
            var accent = Brush("AccentBrush");
            var onAccent = Brush("OnAccentBrush");
            context.DrawGeometry(null, new Pen(accent, 1.5 * px), Outline(corners, filled: false));
            var topMiddle = Mid(corners[0], corners[1]);
            var rotate = RotateHandle(frame);
            context.DrawLine(new Pen(accent, px), topMiddle, rotate);
            double h = HandleSize * px;
            var handlePen = new Pen(onAccent, px);
            foreach (var (_, at) in ScaleHandles(corners))
                context.DrawRectangle(accent, handlePen, new Rect(at.X - h / 2, at.Y - h / 2, h, h));
            context.DrawEllipse(accent, handlePen, rotate, h / 2, h / 2);
        }
    }

    private static StreamGeometry Outline(Point[] corners, bool filled)
    {
        var outline = new StreamGeometry();
        using var draw = outline.Open();
        draw.BeginFigure(corners[0], filled);
        foreach (var corner in corners[1..]) draw.LineTo(corner);
        draw.EndFigure(true);
        return outline;
    }

    private Point RotateHandle(ArrangeFrame frame)
    {
        var corners = frame.Corners.Select(OnLayout).ToArray();
        var top = Mid(corners[0], corners[1]);
        var centre = OnLayout(frame.Centre);
        var up = new Vector(top.X - centre.X, top.Y - centre.Y);
        double length = up.Length;
        var unit = length > 0 ? up / length : new Vector(0, -1);
        return top + unit * (RotateReach / _zoom);
    }

    private static IEnumerable<(ArrangeHandle Handle, Point At)> ScaleHandles(Point[] c)
    {
        yield return (ArrangeHandle.TopLeft, c[0]);
        yield return (ArrangeHandle.Top, Mid(c[0], c[1]));
        yield return (ArrangeHandle.TopRight, c[1]);
        yield return (ArrangeHandle.Right, Mid(c[1], c[2]));
        yield return (ArrangeHandle.BottomRight, c[2]);
        yield return (ArrangeHandle.Bottom, Mid(c[2], c[3]));
        yield return (ArrangeHandle.BottomLeft, c[3]);
        yield return (ArrangeHandle.Left, Mid(c[3], c[0]));
    }

    private static Point Mid(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    // What of the frame is under the pointer: a handle, the body, or nothing.
    private ArrangeHandle HandleAt(ArrangeFrame frame, Point at)
    {
        double reach = GrabReach / _zoom;
        if (Distance(RotateHandle(frame), at) <= reach) return ArrangeHandle.Rotate;
        var corners = frame.Corners.Select(OnLayout).ToArray();
        foreach (var (handle, point) in ScaleHandles(corners))
            if (Distance(point, at) <= reach) return handle;
        return Outline(corners, filled: true).FillContains(at) ? ArrangeHandle.Body : ArrangeHandle.None;
    }

    // ── Pointer ─────────────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed || _viewer is not { } viewer || OnCanvas(point.Position) is not { } at) return;
        Focus();
        if (viewer.Editor.IsPaintTool)
        {
            var painting = viewer.Painting;
            bool picks = painting.IsEyedropper || painting.PaintsWithTip && e.KeyModifiers.HasFlag(KeyModifiers.Alt);
            if (picks) painting.PickAt(at);
            else if (painting.IsFill) painting.FillAt(at);
            else if (painting.BeginStroke(at, Pressure(e.Pointer, point)))
            {
                _drag = Drag.Stroke;
                e.Pointer.Capture(this);
            }
        }
        else if (viewer.Editor.IsMoveTool)
        {
            var arranging = viewer.Arranging;
            if (arranging.Frame is { } frame)
            {
                var handle = HandleAt(frame, point.Position);
                if (handle == ArrangeHandle.None) return;
                arranging.BeginHandle(handle, at);
                _drag = Drag.Handle;
                e.Pointer.Capture(this);
            }
            else if (arranging.BeginMove(at))
            {
                _drag = Drag.Move;
                e.Pointer.Capture(this);
            }
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _pointer = e.GetPosition(this);
        if (_viewer is { } viewer && OnCanvas(_pointer.Value) is { } at)
        {
            switch (_drag)
            {
                case Drag.Stroke:
                    // Every point the pointer reported since the last move, each with its pressure.
                    foreach (var point in e.GetIntermediatePoints(this))
                        if (OnCanvas(point.Position) is { } along) viewer.Painting.ContinueStroke(along, Pressure(e.Pointer, point));
                    break;
                case Drag.Move:
                    viewer.Arranging.ContinueMove(at);
                    break;
                case Drag.Handle:
                    viewer.Arranging.DragHandle(at, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
                    break;
                default:
                    if (viewer.Editor.IsMoveTool && viewer.Arranging.Frame is { } frame) Cursor = CursorFor(HandleAt(frame, _pointer.Value));
                    break;
            }
        }
        InvalidateVisual();
    }

    private static Cursor CursorFor(ArrangeHandle handle) => handle switch
    {
        ArrangeHandle.TopLeft or ArrangeHandle.BottomRight => NorthWestSouthEast,
        ArrangeHandle.TopRight or ArrangeHandle.BottomLeft => NorthEastSouthWest,
        ArrangeHandle.Top or ArrangeHandle.Bottom          => NorthSouth,
        ArrangeHandle.Left or ArrangeHandle.Right          => WestEast,
        ArrangeHandle.Rotate                               => Hand,
        ArrangeHandle.Body                                 => Move,
        _                                                  => Arrow,
    };

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        Finish(cancelled: false, e.Pointer);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        Finish(cancelled: false, null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_drag == Drag.None) _pointer = null;
        InvalidateVisual();
    }

    private void Finish(bool cancelled, IPointer? pointer)
    {
        var drag = _drag;
        _drag = Drag.None;
        if (pointer is not null && ReferenceEquals(pointer.Captured, this)) pointer.Capture(null);
        if (_viewer is not { } viewer) return;
        switch (drag)
        {
            case Drag.Stroke when cancelled: viewer.Painting.CancelStroke(); break;
            case Drag.Stroke:                viewer.Painting.EndStroke(); break;
            case Drag.Move:                  viewer.Arranging.EndMove(); break;
            case Drag.Handle:                viewer.Arranging.EndHandle(); break;
        }
    }

    /// <summary>How hard a pen presses at <paramref name="point"/>; a mouse or a finger, which report none, press fully.</summary>
    private static float Pressure(IPointer pointer, PointerPoint point)
        => pointer.Type == PointerType.Pen ? Math.Clamp(point.Properties.Pressure, 0f, 1f) : 1f;

    private static Point Av(SKPoint p) => new(p.X, p.Y);
}
