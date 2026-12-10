using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nexaflow.Features.UsbProbe.AudioTools.Controls;

/// <summary>
/// One channel's level, as a meter draws it: the RMS level filled along a track, and the peak as a mark at its end — the
/// loudness heard, and how close the loudest sample came to the top. Both are fractions of the scale, 0 to 1.
/// </summary>
/// <remarks>It hard-codes no colour: the track, the fill and the peak mark are brushes the host gives theme tokens.</remarks>
public sealed class AudioLevelBar : Control
{
    public static readonly StyledProperty<double> RmsProperty = AvaloniaProperty.Register<AudioLevelBar, double>(nameof(Rms));
    public static readonly StyledProperty<double> PeakProperty = AvaloniaProperty.Register<AudioLevelBar, double>(nameof(Peak));
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<AudioLevelBar, IBrush?>(nameof(Track));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<AudioLevelBar, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<IBrush?> PeakBrushProperty = AvaloniaProperty.Register<AudioLevelBar, IBrush?>(nameof(PeakBrush));

    static AudioLevelBar() => AffectsRender<AudioLevelBar>(RmsProperty, PeakProperty, TrackProperty, FillProperty, PeakBrushProperty);

    /// <summary>The RMS level, as a fraction of the scale.</summary>
    public double Rms { get => GetValue(RmsProperty); set => SetValue(RmsProperty, value); }

    /// <summary>The peak level, as a fraction of the scale.</summary>
    public double Peak { get => GetValue(PeakProperty); set => SetValue(PeakProperty, value); }

    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public IBrush? PeakBrush { get => GetValue(PeakBrushProperty); set => SetValue(PeakBrushProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(0, 8);

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        double radius = size.Height / 2;
        if (Track is { } track) context.DrawRectangle(track, null, new Rect(size), radius, radius);

        double rms = Math.Clamp(Rms, 0, 1) * size.Width;
        if (rms > 0 && Fill is { } fill) context.DrawRectangle(fill, null, new Rect(0, 0, rms, size.Height), radius, radius);

        double peak = Math.Clamp(Peak, 0, 1) * size.Width;
        if (peak > 0 && (PeakBrush ?? Fill) is { } mark)
            context.FillRectangle(mark, new Rect(Math.Max(0, peak - 2), 0, 2, size.Height));
    }
}
