using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Nexaflow.Features.Images.Editing.Rendering;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// A picture's tones drawn as a histogram, black at the left and white at the right: its luminance as a filled shape, with red,
/// green and blue as lines over it, each as tall as the share of the picture at that level. It is scaled to the fullest level
/// short of the two ends, so a spike of pure black or white — which the clip marks report — does not flatten the rest.
/// </summary>
public sealed class ToneChart : Control
{
    /// <summary>Room left inside the chart's edges.</summary>
    private const double Inset = 2;

    public static readonly StyledProperty<ToneHistogram?> HistogramProperty = AvaloniaProperty.Register<ToneChart, ToneHistogram?>(nameof(Histogram));
    public static readonly StyledProperty<IBrush?> BackgroundProperty = AvaloniaProperty.Register<ToneChart, IBrush?>(nameof(Background));
    public static readonly StyledProperty<IBrush?> LuminanceFillProperty = AvaloniaProperty.Register<ToneChart, IBrush?>(nameof(LuminanceFill));
    public static readonly StyledProperty<IBrush?> RedStrokeProperty = AvaloniaProperty.Register<ToneChart, IBrush?>(nameof(RedStroke));
    public static readonly StyledProperty<IBrush?> GreenStrokeProperty = AvaloniaProperty.Register<ToneChart, IBrush?>(nameof(GreenStroke));
    public static readonly StyledProperty<IBrush?> BlueStrokeProperty = AvaloniaProperty.Register<ToneChart, IBrush?>(nameof(BlueStroke));

    static ToneChart() => AffectsRender<ToneChart>(HistogramProperty, BackgroundProperty, LuminanceFillProperty, RedStrokeProperty, GreenStrokeProperty, BlueStrokeProperty);

    /// <summary>The tones drawn; none until a frame is read.</summary>
    public ToneHistogram? Histogram
    {
        get => GetValue(HistogramProperty);
        set => SetValue(HistogramProperty, value);
    }

    /// <summary>The chart itself.</summary>
    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    /// <summary>The luminance's shape.</summary>
    public IBrush? LuminanceFill
    {
        get => GetValue(LuminanceFillProperty);
        set => SetValue(LuminanceFillProperty, value);
    }

    /// <summary>The red channel's line.</summary>
    public IBrush? RedStroke
    {
        get => GetValue(RedStrokeProperty);
        set => SetValue(RedStrokeProperty, value);
    }

    /// <summary>The green channel's line.</summary>
    public IBrush? GreenStroke
    {
        get => GetValue(GreenStrokeProperty);
        set => SetValue(GreenStrokeProperty, value);
    }

    /// <summary>The blue channel's line.</summary>
    public IBrush? BlueStroke
    {
        get => GetValue(BlueStrokeProperty);
        set => SetValue(BlueStrokeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        if (Background is { } background) context.DrawRectangle(background, null, new Rect(size), 3, 3);
        if (Histogram is not { Pixels: > 0 } tones) return;

        double tallest = Tallest(tones);
        if (tallest <= 0) return;
        var plot = new Rect(Inset, Inset, size.Width - 2 * Inset, size.Height - 2 * Inset);
        if (plot.Width <= 0 || plot.Height <= 0) return;

        using (context.PushOpacity(0.55))
            context.DrawGeometry(LuminanceFill, null, Shape(tones.Luminance, plot, tallest, closed: true));
        using (context.PushOpacity(0.9))
        {
            Line(context, RedStroke, tones.Red, plot, tallest);
            Line(context, GreenStroke, tones.Green, plot, tallest);
            Line(context, BlueStroke, tones.Blue, plot, tallest);
        }
    }

    /// <summary>The fullest level short of the ends, across every series; the ends themselves where nothing else holds any.</summary>
    private static double Tallest(ToneHistogram tones)
    {
        int tallest = 0, atEnds = 0;
        Take(tones.Luminance);
        Take(tones.Red);
        Take(tones.Green);
        Take(tones.Blue);
        return tallest > 0 ? tallest : atEnds;

        void Take(ReadOnlySpan<int> series)
        {
            for (int level = 1; level < series.Length - 1; level++) tallest = Math.Max(tallest, series[level]);
            atEnds = Math.Max(atEnds, Math.Max(series[0], series[^1]));
        }
    }

    private static void Line(DrawingContext context, IBrush? stroke, ReadOnlySpan<int> series, Rect plot, double tallest)
    {
        if (stroke is null) return;
        context.DrawGeometry(null, new Pen(stroke, 1.25, lineJoin: PenLineJoin.Round), Shape(series, plot, tallest, closed: false));
    }

    /// <summary>A series as a line across the plot — closed down to its foot, as a shape to fill.</summary>
    private static StreamGeometry Shape(ReadOnlySpan<int> series, Rect plot, double tallest, bool closed)
    {
        var geometry = new StreamGeometry();
        using (var draw = geometry.Open())
        {
            double step = plot.Width / (ToneHistogram.Levels - 1);
            Point At(int level, int count) => new(plot.Left + level * step, plot.Bottom - Math.Min(1, count / tallest) * plot.Height);
            draw.BeginFigure(closed ? new Point(plot.Left, plot.Bottom) : At(0, series[0]), closed);
            for (int level = closed ? 0 : 1; level < series.Length; level++) draw.LineTo(At(level, series[level]));
            if (closed) draw.LineTo(new Point(plot.Right, plot.Bottom));
            draw.EndFigure(closed);
        }
        return geometry;
    }
}
