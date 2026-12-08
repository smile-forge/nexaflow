using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Nexaflow.Features.Audio.Controls;

/// <summary>
/// Draws the spectrum analyser bars directly in <see cref="Render"/>. Feed it band magnitudes (0..1, low→high frequency) via
/// <see cref="Bands"/> — a new array each tick repaints it; each bar is filled with a vertical gradient from <see cref="LowBrush"/>
/// (bottom) to <see cref="HighBrush"/> (top). Colours come from the caller (theme tokens) — the control hard-codes none, and draws
/// nothing until it has them.
/// </summary>
public sealed class SpectrumAnalyzerControl : Control
{
    public static readonly StyledProperty<IReadOnlyList<float>?> BandsProperty =
        AvaloniaProperty.Register<SpectrumAnalyzerControl, IReadOnlyList<float>?>(nameof(Bands));

    public static readonly StyledProperty<IBrush?> LowBrushProperty =
        AvaloniaProperty.Register<SpectrumAnalyzerControl, IBrush?>(nameof(LowBrush));

    public static readonly StyledProperty<IBrush?> HighBrushProperty =
        AvaloniaProperty.Register<SpectrumAnalyzerControl, IBrush?>(nameof(HighBrush));

    static SpectrumAnalyzerControl() => AffectsRender<SpectrumAnalyzerControl>(BandsProperty, LowBrushProperty, HighBrushProperty);

    /// <summary>Band magnitudes 0..1, low frequency first. Reassign each tick to repaint.</summary>
    public IReadOnlyList<float>? Bands
    {
        get => GetValue(BandsProperty);
        set => SetValue(BandsProperty, value);
    }

    /// <summary>Colour at the base of each bar.</summary>
    public IBrush? LowBrush
    {
        get => GetValue(LowBrushProperty);
        set => SetValue(LowBrushProperty, value);
    }

    /// <summary>Colour at the top of each bar.</summary>
    public IBrush? HighBrush
    {
        get => GetValue(HighBrushProperty);
        set => SetValue(HighBrushProperty, value);
    }

    private IBrush? _barBrush;
    private Color _cachedLow, _cachedHigh;

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var bands = Bands;
        if (bands is not { Count: > 0 } || BarBrush() is not { } brush) return;

        int n = bands.Count;
        double gap = n > 64 ? 1 : 2;
        double barW = (w - gap * (n - 1)) / n;
        if (barW < 1) { barW = w / n; gap = 0; }

        for (int i = 0; i < n; i++)
        {
            double bh = Math.Clamp(bands[i], 0f, 1f) * h;
            if (bh < 1) continue;
            context.DrawRectangle(brush, null, new Rect(i * (barW + gap), h - bh, barW, bh));
        }
    }

    /// <summary>One immutable top→bottom gradient — relative to each bar, so every bar shades from its own base to its own top —
    /// reused across bars and frames, rebuilt only when the colours change.</summary>
    private IBrush? BarBrush()
    {
        if (LowBrush is not ISolidColorBrush low || HighBrush is not ISolidColorBrush high) return null;

        if (_barBrush is null || low.Color != _cachedLow || high.Color != _cachedHigh)
        {
            _barBrush = new ImmutableLinearGradientBrush(
                [new ImmutableGradientStop(0, high.Color), new ImmutableGradientStop(1, low.Color)],
                startPoint: new RelativePoint(0, 0, RelativeUnit.Relative),
                endPoint:   new RelativePoint(0, 1, RelativeUnit.Relative));
            _cachedLow  = low.Color;
            _cachedHigh = high.Color;
        }
        return _barBrush;
    }
}
