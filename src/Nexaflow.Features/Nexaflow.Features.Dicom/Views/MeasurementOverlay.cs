using System.Collections.Specialized;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using Nexaflow.Features.Dicom.Models;
using Nexaflow.Interaction.Viewport;

namespace Nexaflow.Features.Dicom.Views;

/// <summary>
/// The annotations of the frame shown, drawn over the image in screen space: each point is carried from the image's pixels through the
/// pan/zoom surface's view, so a line is one width and a label one size however far the image is zoomed. The shape being drawn is drawn
/// too, out to where the pointer is, until it has all its points. It takes no input — the stage under it does.
/// </summary>
public sealed class MeasurementOverlay : Control
{
    private const double StrokeWidth = 1.5, DotRadius = 2.5, LabelOffset = 6, LabelSize = 11.5;

    /// <summary>Where the surface the image is on is drawn — its view as shown, frame by frame while a zoom glides — so the
    /// annotations move with the image rather than ahead of it.</summary>
    public static readonly StyledProperty<PanZoomView> ViewProperty =
        AvaloniaProperty.Register<MeasurementOverlay, PanZoomView>(nameof(View), new PanZoomView(1, 0, 0));

    /// <summary>The frame's committed annotations; a collection that changes is drawn again as it does.</summary>
    public static readonly StyledProperty<IEnumerable<Measurement>?> MeasurementsProperty =
        AvaloniaProperty.Register<MeasurementOverlay, IEnumerable<Measurement>?>(nameof(Measurements));

    /// <summary>The points of the shape being drawn.</summary>
    public static readonly StyledProperty<IReadOnlyList<ImagePoint>?> PendingProperty =
        AvaloniaProperty.Register<MeasurementOverlay, IReadOnlyList<ImagePoint>?>(nameof(Pending));

    /// <summary>The tool drawing it — the shape its points make.</summary>
    public static readonly StyledProperty<MeasurementTool> PendingToolProperty =
        AvaloniaProperty.Register<MeasurementOverlay, MeasurementTool>(nameof(PendingTool));

    /// <summary>Where the pointer is over the image, the shape being drawn previewed out to it; null while it is not over the image.</summary>
    public static readonly StyledProperty<ImagePoint?> PreviewProperty =
        AvaloniaProperty.Register<MeasurementOverlay, ImagePoint?>(nameof(Preview));

    /// <summary>The colour of the lines and the labels alike — white washes out over bright regions, so a theme token picks it.</summary>
    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<MeasurementOverlay, IBrush?>(nameof(Stroke));

    private INotifyCollectionChanged? _watched;
    private Pen? _pen;

    static MeasurementOverlay()
    {
        AffectsRender<MeasurementOverlay>(ViewProperty, MeasurementsProperty, PendingProperty, PendingToolProperty, PreviewProperty, StrokeProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<MeasurementOverlay>(false);
    }

    public PanZoomView View
    {
        get => GetValue(ViewProperty);
        set => SetValue(ViewProperty, value);
    }

    public IEnumerable<Measurement>? Measurements
    {
        get => GetValue(MeasurementsProperty);
        set => SetValue(MeasurementsProperty, value);
    }

    public IReadOnlyList<ImagePoint>? Pending
    {
        get => GetValue(PendingProperty);
        set => SetValue(PendingProperty, value);
    }

    public MeasurementTool PendingTool
    {
        get => GetValue(PendingToolProperty);
        set => SetValue(PendingToolProperty, value);
    }

    public ImagePoint? Preview
    {
        get => GetValue(PreviewProperty);
        set => SetValue(PreviewProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == MeasurementsProperty)
        {
            if (_watched is not null) _watched.CollectionChanged -= OnMeasurementsChanged;
            _watched = change.NewValue as INotifyCollectionChanged;
            if (_watched is not null) _watched.CollectionChanged += OnMeasurementsChanged;
        }
        else if (change.Property == StrokeProperty)
        {
            _pen = null;
        }
    }

    private void OnMeasurementsChanged(object? sender, NotifyCollectionChangedEventArgs e) => InvalidateVisual();

    /// <summary>The face labels are written in — the surrounding text's.</summary>
    public static readonly StyledProperty<FontFamily> FontFamilyProperty =
        TextElement.FontFamilyProperty.AddOwner<MeasurementOverlay>();

    public FontFamily FontFamily
    {
        get => GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Stroke is not { } stroke) return;
        var pen = _pen ??= new Pen(stroke, StrokeWidth);

        if (Measurements is { } measurements)
            foreach (var m in measurements)
                Draw(context, m.Tool, m.Points, m.Label, stroke, pen);

        if (Pending is { Count: > 0 } pending)
        {
            IReadOnlyList<ImagePoint> points = Preview is { } at ? [.. pending, at] : pending;
            Draw(context, PendingTool, points, null, stroke, pen);
        }
    }

    private void Draw(DrawingContext context, MeasurementTool tool, IReadOnlyList<ImagePoint> imagePoints, string? label, IBrush stroke, Pen pen)
    {
        if (imagePoints.Count == 0) return;
        var p = new Point[imagePoints.Count];
        for (var i = 0; i < p.Length; i++) p[i] = OnScreen(imagePoints[i]);

        switch (tool)
        {
            case MeasurementTool.Length when p.Length >= 2:
                context.DrawLine(pen, p[0], p[1]);
                Label(context, new Point((p[0].X + p[1].X) / 2, (p[0].Y + p[1].Y) / 2), label, stroke);
                break;

            case MeasurementTool.Angle when p.Length >= 2:
                context.DrawLine(pen, p[0], p[1]);
                if (p.Length >= 3)
                {
                    context.DrawLine(pen, p[1], p[2]);
                    Label(context, p[1], label, stroke);
                }
                break;

            case MeasurementTool.Rectangle when p.Length >= 2:
                context.DrawRectangle(null, pen, Spanning(p[0], p[1]));
                Label(context, p[1], label, stroke);
                break;

            case MeasurementTool.Ellipse when p.Length >= 2:
                context.DrawEllipse(null, pen, Spanning(p[0], p[1]));
                Label(context, p[1], label, stroke);
                break;

            default:
                foreach (var dot in p) context.DrawEllipse(stroke, null, dot, DotRadius, DotRadius);
                break;
        }
    }

    private void Label(DrawingContext context, Point at, string? text, IBrush brush)
    {
        if (string.IsNullOrEmpty(text)) return;
        var face = new Typeface(FontFamily, FontStyle.Normal, FontWeight.SemiBold);
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, LabelSize, brush);
        context.DrawText(formatted, new Point(at.X + LabelOffset, at.Y + LabelOffset));
    }

    /// <summary>The box two opposite corners span, whichever way round they were placed.</summary>
    private static Rect Spanning(Point a, Point b) =>
        new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private Point OnScreen(ImagePoint point)
    {
        var view = View;
        return new Point(point.X * view.Scale + view.X, point.Y * view.Scale + view.Y);
    }
}
