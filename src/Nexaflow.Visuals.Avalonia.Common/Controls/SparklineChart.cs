using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// A lightweight history sparkline drawn directly in <see cref="Render"/>. Feed it a sequence of
/// values (oldest → newest) and a <see cref="Maximum"/>; it draws a filled line graph that fills its
/// layout bounds. Colours come from the caller (bind to theme brushes) — the control hard-codes none.
/// Used for live CPU / memory history in the Processes feature; reusable anywhere a tiny trend line fits.
/// </summary>
public class SparklineChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> ValuesProperty =
        AvaloniaProperty.Register<SparklineChart, IReadOnlyList<double>?>(nameof(Values));

    public static readonly StyledProperty<double> MaximumProperty =
        AvaloniaProperty.Register<SparklineChart, double>(nameof(Maximum), 100.0);

    public static readonly StyledProperty<IBrush?> StrokeProperty =
        AvaloniaProperty.Register<SparklineChart, IBrush?>(nameof(Stroke), Brushes.Gray);

    public static readonly StyledProperty<IBrush?> FillProperty =
        AvaloniaProperty.Register<SparklineChart, IBrush?>(nameof(Fill));

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<SparklineChart, double>(nameof(StrokeThickness), 1.5);

    static SparklineChart() => AffectsRender<SparklineChart>(ValuesProperty, MaximumProperty, StrokeProperty, FillProperty, StrokeThicknessProperty);

    /// <summary>History values, oldest first. Reassign a new list each tick to repaint.</summary>
    public IReadOnlyList<double>? Values
    {
        get => GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    /// <summary>Value mapped to the top of the chart (default 100).</summary>
    public double Maximum
    {
        get => GetValue(MaximumProperty);
        set => SetValue(MaximumProperty, value);
    }

    public IBrush? Stroke
    {
        get => GetValue(StrokeProperty);
        set => SetValue(StrokeProperty, value);
    }

    /// <summary>Optional area fill under the line; null draws the line only.</summary>
    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var values = Values;
        if (values is not { Count: > 1 }) return;

        var max = Maximum > 0 ? Maximum : 1;
        var n = values.Count;
        var dx = w / (n - 1);

        double X(int i) => i * dx;
        double Y(double v) => h - Math.Clamp(v / max, 0, 1) * h;

        if (Fill is { } fill)
        {
            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(0, h), isFilled: true);
                ctx.LineTo(new Point(0, Y(values[0])), isStroked: false);
                for (var i = 1; i < n; i++)
                    ctx.LineTo(new Point(X(i), Y(values[i])), isStroked: false);
                ctx.LineTo(new Point(w, h), isStroked: false);
                ctx.EndFigure(isClosed: true);
            }
            context.DrawGeometry(fill, null, area);
        }

        if (Stroke is { } stroke)
        {
            var line = new StreamGeometry();
            using (var ctx = line.Open())
            {
                ctx.BeginFigure(new Point(0, Y(values[0])), isFilled: false);
                for (var i = 1; i < n; i++)
                    ctx.LineTo(new Point(X(i), Y(values[i])));
                ctx.EndFigure(isClosed: false);
            }
            context.DrawGeometry(null, new Pen(stroke, StrokeThickness, lineJoin: PenLineJoin.Round), line);
        }
    }
}
