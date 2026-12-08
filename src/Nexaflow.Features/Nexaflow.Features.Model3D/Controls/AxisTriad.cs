using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Features.Model3D.Viewing;

namespace Nexaflow.Features.Model3D.Controls;

/// <summary>
/// The world's three axes as the camera sees them, in the stage's corner: X red, Y green, Z blue, each named at its tip, the nearer
/// drawn over the farther. It turns as the model turns, so the green axis the Alt + right-drag spins about is always in sight.
/// </summary>
public sealed class AxisTriad : Control
{
    public static readonly StyledProperty<StageCamera?> CameraProperty =
        AvaloniaProperty.Register<AxisTriad, StageCamera?>(nameof(Camera));

    public static readonly StyledProperty<IBrush?> XBrushProperty = AvaloniaProperty.Register<AxisTriad, IBrush?>(nameof(XBrush));
    public static readonly StyledProperty<IBrush?> YBrushProperty = AvaloniaProperty.Register<AxisTriad, IBrush?>(nameof(YBrush));
    public static readonly StyledProperty<IBrush?> ZBrushProperty = AvaloniaProperty.Register<AxisTriad, IBrush?>(nameof(ZBrush));

    static AxisTriad()
    {
        IsHitTestVisibleProperty.OverrideDefaultValue<AxisTriad>(false);
        AffectsRender<AxisTriad>(XBrushProperty, YBrushProperty, ZBrushProperty);
    }

    public StageCamera? Camera { get => GetValue(CameraProperty); set => SetValue(CameraProperty, value); }

    public IBrush? XBrush { get => GetValue(XBrushProperty); set => SetValue(XBrushProperty, value); }
    public IBrush? YBrush { get => GetValue(YBrushProperty); set => SetValue(YBrushProperty, value); }
    public IBrush? ZBrush { get => GetValue(ZBrushProperty); set => SetValue(ZBrushProperty, value); }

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

        var (right, up) = CameraMath.Frame(camera.Pose);
        var toViewer = -Vector3.Normalize(camera.Pose.LookDirection);
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);
        var length = Math.Min(Bounds.Width, Bounds.Height) * 0.34;
        var size = Math.Max(8, Bounds.Width / 7);

        var axes = new[] { (Vector3.UnitX, "X", XBrush), (Vector3.UnitY, "Y", YBrush), (Vector3.UnitZ, "Z", ZBrush) };
        foreach (var (axis, name, brush) in axes.OrderBy(a => Vector3.Dot(a.Item1, toViewer)))
        {
            if (brush is null) continue;
            var tip = centre + new Point(Vector3.Dot(axis, right) * length, -Vector3.Dot(axis, up) * length);
            context.DrawLine(new Pen(brush, 2, lineCap: PenLineCap.Round), centre, tip);

            var label = new FormattedText(name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, size, brush);
            var outward = tip - centre;
            var reach = Math.Max(1, Math.Sqrt((outward.X * outward.X) + (outward.Y * outward.Y)));
            var at = tip + new Point(outward.X / reach * size * 0.7, outward.Y / reach * size * 0.7);
            context.DrawText(label, at - new Point(label.Width / 2, label.Height / 2));
        }
    }
}
