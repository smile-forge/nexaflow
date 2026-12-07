using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// A picture's depths laid along a strip, its nearest part at the left and its farthest at the right: at each step of distance
/// a bar as tall as the share of the picture lying there. A band or a marker over it is then set against what the picture
/// holds — the person, the street behind them, the sky — rather than against bare numbers.
/// </summary>
public sealed class DepthStrip : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> SharesProperty = AvaloniaProperty.Register<DepthStrip, IReadOnlyList<double>?>(nameof(Shares));
    public static readonly StyledProperty<IBrush?> BackgroundProperty = AvaloniaProperty.Register<DepthStrip, IBrush?>(nameof(Background));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<DepthStrip, IBrush?>(nameof(Fill));

    static DepthStrip() => AffectsRender<DepthStrip>(SharesProperty, BackgroundProperty, FillProperty);

    /// <summary>The share of the picture at each step of distance, nearest first, the fullest 1; none until the depth is known.</summary>
    public IReadOnlyList<double>? Shares
    {
        get => GetValue(SharesProperty);
        set => SetValue(SharesProperty, value);
    }

    /// <summary>The strip itself.</summary>
    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    /// <summary>The bars.</summary>
    public IBrush? Fill
    {
        get => GetValue(FillProperty);
        set => SetValue(FillProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        double width = Bounds.Width, height = Bounds.Height;
        if (width <= 0 || height <= 0) return;
        if (Background is { } background) context.DrawRectangle(background, null, new Rect(0, 0, width, height), 3, 3);
        if (Shares is not { Count: > 0 } shares || Fill is null) return;
        double step = width / shares.Count, tallest = height - 4;
        var bars = new StreamGeometry();
        using (var draw = bars.Open())
            for (int i = 0; i < shares.Count; i++)
            {
                double tall = Math.Clamp(shares[i], 0, 1) * tallest;
                if (tall < 0.5) continue;
                double left = i * step, top = height - 2 - tall;
                draw.BeginFigure(new Point(left, height - 2), true);
                draw.LineTo(new Point(left, top));
                draw.LineTo(new Point(left + step, top));
                draw.LineTo(new Point(left + step, height - 2));
                draw.EndFigure(true);
            }
        context.DrawGeometry(Fill, null, bars);
    }
}
