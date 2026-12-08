using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;
using Nexaflow.Features.Model3D.Viewing;
using Nexaflow.Localization;

namespace Nexaflow.Features.Model3D.Controls;

/// <summary>
/// A cube turned as the model is turned, in the stage's corner, with its faces named Front, Back, Left, Right, Top and Bottom. It shows
/// which way the camera faces. Clicking a face glides the camera round to look straight at the model from that side, framed to fill the
/// stage. The model stands on Z, so Front is the side facing −Y and Top looks down Z.
/// </summary>
public sealed class ViewCube : Control, ICustomHitTest
{
    public static readonly StyledProperty<StageCamera?> CameraProperty =
        AvaloniaProperty.Register<ViewCube, StageCamera?>(nameof(Camera));

    public static readonly StyledProperty<IBrush?> FaceBrushProperty =
        AvaloniaProperty.Register<ViewCube, IBrush?>(nameof(FaceBrush));

    public static readonly StyledProperty<IBrush?> HoverBrushProperty =
        AvaloniaProperty.Register<ViewCube, IBrush?>(nameof(HoverBrush));

    public static readonly StyledProperty<IBrush?> EdgeBrushProperty =
        AvaloniaProperty.Register<ViewCube, IBrush?>(nameof(EdgeBrush));

    public static readonly StyledProperty<IBrush?> LabelBrushProperty =
        AvaloniaProperty.Register<ViewCube, IBrush?>(nameof(LabelBrush));

    public static readonly StyledProperty<IBrush?> HoverLabelBrushProperty =
        AvaloniaProperty.Register<ViewCube, IBrush?>(nameof(HoverLabelBrush));

    /// <summary>The six faces: the way out of each, the corners round it, the camera's up while looking at it, and its name.</summary>
    private static readonly Side[] Sides =
    [
        new(-Vector3.UnitY, [0, 1, 5, 4], Vector3.UnitZ, "Model3D.ViewCube.Front"),
        new(Vector3.UnitY,  [3, 2, 6, 7], Vector3.UnitZ, "Model3D.ViewCube.Back"),
        new(-Vector3.UnitX, [0, 3, 7, 4], Vector3.UnitZ, "Model3D.ViewCube.Left"),
        new(Vector3.UnitX,  [1, 2, 6, 5], Vector3.UnitZ, "Model3D.ViewCube.Right"),
        new(Vector3.UnitZ,  [4, 5, 6, 7], Vector3.UnitY, "Model3D.ViewCube.Top"),
        new(-Vector3.UnitZ, [0, 1, 2, 3], Vector3.UnitY, "Model3D.ViewCube.Bottom"),
    ];

    /// <summary>The cube's corners: bottom four (z = −1) counter-clockwise from front-left, then the top four above them.</summary>
    private static readonly Vector3[] Corners =
    [
        new(-1, -1, -1), new(1, -1, -1), new(1, 1, -1), new(-1, 1, -1),
        new(-1, -1, 1),  new(1, -1, 1),  new(1, 1, 1),  new(-1, 1, 1),
    ];

    private int _hovered = -1;
    private Cursor? _hand;

    static ViewCube()
    {
        AffectsRender<ViewCube>(FaceBrushProperty, HoverBrushProperty, EdgeBrushProperty, LabelBrushProperty, HoverLabelBrushProperty);
    }

    public StageCamera? Camera { get => GetValue(CameraProperty); set => SetValue(CameraProperty, value); }

    public IBrush? FaceBrush { get => GetValue(FaceBrushProperty); set => SetValue(FaceBrushProperty, value); }

    /// <summary>The face under the pointer, which a click looks at.</summary>
    public IBrush? HoverBrush { get => GetValue(HoverBrushProperty); set => SetValue(HoverBrushProperty, value); }

    public IBrush? EdgeBrush { get => GetValue(EdgeBrushProperty); set => SetValue(EdgeBrushProperty, value); }

    public IBrush? LabelBrush { get => GetValue(LabelBrushProperty); set => SetValue(LabelBrushProperty, value); }

    public IBrush? HoverLabelBrush { get => GetValue(HoverLabelBrushProperty); set => SetValue(HoverLabelBrushProperty, value); }

    /// <summary>
    /// The camera direction and up that clicking the face named <paramref name="key"/> looks along: toward the model, into that face.
    /// </summary>
    public static (Vector3 Direction, Vector3 Up) LookAt(string key)
    {
        var side = Sides.Single(s => s.Name == key);
        return (-side.Outward, side.Up);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != CameraProperty) return;

        if (change.OldValue is StageCamera old) old.Moved -= OnCameraMoved;
        if (change.NewValue is StageCamera camera) camera.Moved += OnCameraMoved;
        InvalidateVisual();
    }

    private void OnCameraMoved(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        if (Camera is not { HasHome: true } camera) return;

        var edge = EdgeBrush is { } edgeBrush ? new Pen(edgeBrush, 1) : null;
        foreach (var (index, polygon, facing) in Visible(camera.Pose))
        {
            var hovered = index == _hovered;
            context.DrawGeometry(hovered ? HoverBrush : FaceBrush, edge, Outline(polygon));
            if (facing < 0.35) continue;   // a face seen edge-on has no room for its name

            var label = new FormattedText(Str.Get(Sides[index].Name), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                                          Typeface.Default, Math.Max(8, Bounds.Width / 9), hovered ? HoverLabelBrush : LabelBrush);
            var middle = new Point(polygon.Average(p => p.X), polygon.Average(p => p.Y));
            context.DrawText(label, middle - new Point(label.Width / 2, label.Height / 2));
        }
    }

    /// <summary>The cube's area takes the pointer; the corner of the stage around it is left to the stage.</summary>
    public bool HitTest(Point point) => Camera is { HasHome: true } camera && FaceAt(camera.Pose, point) >= 0;

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        Hover(Camera is { HasHome: true } camera ? FaceAt(camera.Pose, e.GetPosition(this)) : -1);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        Hover(-1);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Camera is not { HasHome: true } camera || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        var face = FaceAt(camera.Pose, e.GetPosition(this));
        if (face < 0) return;

        camera.GlideToSide(-Sides[face].Outward, Sides[face].Up);
        e.Handled = true;
    }

    private void Hover(int face)
    {
        if (face == _hovered) return;
        _hovered = face;
        Cursor = face >= 0 ? _hand ??= new Cursor(StandardCursorType.Hand) : null;
        InvalidateVisual();
    }

    /// <summary>The front-most face under <paramref name="point"/>, or −1.</summary>
    private int FaceAt(CameraPose pose, Point point)
    {
        foreach (var (index, polygon, _) in Visible(pose).Reverse())
            if (Contains(polygon, point)) return index;
        return -1;
    }

    /// <summary>The faces turned toward the viewer, farthest first, each as its outline on the control and how squarely it faces.</summary>
    private IEnumerable<(int Index, Point[] Polygon, double Facing)> Visible(CameraPose pose)
    {
        var (right, up) = CameraMath.Frame(pose);
        var toViewer = -Vector3.Normalize(pose.LookDirection);
        var scale = Math.Min(Bounds.Width, Bounds.Height) * 0.27;
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);

        Point Project(Vector3 corner) => centre + new Point(Vector3.Dot(corner, right) * scale, -Vector3.Dot(corner, up) * scale);

        return Sides
            .Select((side, index) => (Index: index, Facing: (double)Vector3.Dot(side.Outward, toViewer), Side: side))
            .Where(f => f.Facing > 1e-3)
            .OrderBy(f => f.Facing)
            .Select(f => (f.Index, f.Side.Corners.Select(c => Project(Corners[c])).ToArray(), f.Facing))
            .ToList();
    }

    private static StreamGeometry Outline(Point[] polygon)
    {
        var geometry = new StreamGeometry();
        using var draw = geometry.Open();
        draw.BeginFigure(polygon[0], isFilled: true);
        for (var i = 1; i < polygon.Length; i++) draw.LineTo(polygon[i]);
        draw.EndFigure(isClosed: true);
        return geometry;
    }

    /// <summary>Whether a point is inside a convex outline, whichever way round its corners run.</summary>
    private static bool Contains(Point[] polygon, Point point)
    {
        var sign = 0;
        for (var i = 0; i < polygon.Length; i++)
        {
            var (a, b) = (polygon[i], polygon[(i + 1) % polygon.Length]);
            var cross = ((b.X - a.X) * (point.Y - a.Y)) - ((b.Y - a.Y) * (point.X - a.X));
            if (Math.Abs(cross) < 1e-9) continue;
            var side = Math.Sign(cross);
            if (sign == 0) sign = side;
            else if (side != sign) return false;
        }
        return sign != 0;
    }

    /// <summary>The cube to UI Automation: a group named for what it is, which a click on one of its faces drives.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new CubePeer(this);

    private sealed class CubePeer(ViewCube owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;

        protected override string GetNameCore() => Str.Get("Model3D.ViewCube.Name");

        protected override string? GetHelpTextCore() => Str.Get("Model3D.ViewCube.Tip");

        protected override bool IsControlElementCore() => true;

        protected override bool IsContentElementCore() => true;
    }

    private sealed record Side(Vector3 Outward, int[] Corners, Vector3 Up, string Name);
}
