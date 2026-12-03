using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Nexaflow.Visuals.Avalonia.Common.Controls;

/// <summary>
/// One line that keeps its end in view. A child wider than the panel is laid against its right edge, so the start goes
/// off the left and fades there — for text that grows as it is written or spoken, where the newest words are the ones
/// to read. A child that fits sits at the left, as it would anywhere else.
/// </summary>
public sealed class TailClip : Decorator
{
    /// <summary>How far in from the left edge the start of a line that does not fit fades out.</summary>
    public static readonly StyledProperty<double> FadeWidthProperty =
        AvaloniaProperty.Register<TailClip, double>(nameof(FadeWidth), 24.0);

    private IBrush? _fade;
    private double _fadeEdge = -1;

    static TailClip() => AffectsArrange<TailClip>(FadeWidthProperty);

    public TailClip() => ClipToBounds = true;

    public double FadeWidth
    {
        get => GetValue(FadeWidthProperty);
        set => SetValue(FadeWidthProperty, value);
    }

    /// <summary>The line does not fit: its start is off the left edge.</summary>
    public bool IsOverflowing { get; private set; }

    /// <summary>The child as wide as it wants, however narrow the panel: it is the arrange that decides what shows.</summary>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Child is null) return default;
        Child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        var wanted = Child.DesiredSize;
        return new Size(Math.Min(wanted.Width, availableSize.Width), wanted.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Child is null) return finalSize;
        var width = Child.DesiredSize.Width;
        IsOverflowing = width > finalSize.Width;
        Child.Arrange(new Rect(IsOverflowing ? finalSize.Width - width : 0, 0, width, finalSize.Height));
        OpacityMask = IsOverflowing && finalSize.Width > 0 ? Fade(Math.Min(1, FadeWidth / finalSize.Width)) : null;
        return finalSize;
    }

    /// <summary>An alpha ramp from nothing at the left edge to whole at <paramref name="edge"/> of the width — kept while
    /// the width holds, since the line is laid again with every word.</summary>
    private IBrush Fade(double edge)
    {
        if (_fade is not null && _fadeEdge == edge) return _fade;
        var brush = new LinearGradientBrush
        {
            StartPoint    = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint      = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Color.FromArgb(255, 0, 0, 0), edge) },
        };
        _fadeEdge = edge;
        return _fade = brush.ToImmutable();
    }
}
