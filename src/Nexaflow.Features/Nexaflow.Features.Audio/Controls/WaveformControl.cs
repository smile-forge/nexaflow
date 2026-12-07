using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Rendering;
using Avalonia.Automation.Peers;

namespace Nexaflow.Features.Audio.Controls;

/// <summary>
/// Draws a static peak-envelope waveform (mirrored about the mid-line) that doubles as a seek bar: the portion left of
/// <see cref="Progress"/> uses <see cref="PlayedBrush"/>, the rest <see cref="UnplayedBrush"/>, with a playhead at the boundary.
/// Pressing it seeks there, and dragging scrubs — <see cref="SeekRequested"/> carries the 0..1 position under the pointer for the
/// press and for every move while the button is held, the pointer captured so a drag past either end still lands on it. Colours
/// come from the caller (theme tokens). The envelope geometry is cached and rebuilt only when the peaks or size change; only the
/// clip moves as playback advances.
/// </summary>
public sealed class WaveformControl : Control, ICustomHitTest
{
    public static readonly StyledProperty<IReadOnlyList<float>?> PeaksProperty =
        AvaloniaProperty.Register<WaveformControl, IReadOnlyList<float>?>(nameof(Peaks));

    public static readonly StyledProperty<double> ProgressProperty =
        AvaloniaProperty.Register<WaveformControl, double>(nameof(Progress));

    public static readonly StyledProperty<IBrush?> PlayedBrushProperty =
        AvaloniaProperty.Register<WaveformControl, IBrush?>(nameof(PlayedBrush));

    public static readonly StyledProperty<IBrush?> UnplayedBrushProperty =
        AvaloniaProperty.Register<WaveformControl, IBrush?>(nameof(UnplayedBrush));

    static WaveformControl() =>
        AffectsRender<WaveformControl>(PeaksProperty, ProgressProperty, PlayedBrushProperty, UnplayedBrushProperty);

    public WaveformControl() => Cursor = new Cursor(StandardCursorType.Hand);

    /// <summary>The whole strip is the seek bar — its silent stretches too, where nothing is drawn for a press to land on.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    /// <summary>Peak envelope (0..1 per bucket), left→right.</summary>
    public IReadOnlyList<float>? Peaks
    {
        get => GetValue(PeaksProperty);
        set => SetValue(PeaksProperty, value);
    }

    /// <summary>Playback progress 0..1; splits played vs unplayed and positions the playhead.</summary>
    public double Progress
    {
        get => GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public IBrush? PlayedBrush
    {
        get => GetValue(PlayedBrushProperty);
        set => SetValue(PlayedBrushProperty, value);
    }

    public IBrush? UnplayedBrush
    {
        get => GetValue(UnplayedBrushProperty);
        set => SetValue(UnplayedBrushProperty, value);
    }

    /// <summary>Raised when the user presses or drags along the waveform, carrying the 0..1 position under the pointer.</summary>
    public event EventHandler<double>? SeekRequested;

    private Geometry? _cache;
    private object? _cacheKey;
    private Size _cacheSize;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        Seek(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!ReferenceEquals(e.Pointer.Captured, this)) return;
        Seek(e);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!ReferenceEquals(e.Pointer.Captured, this)) return;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void Seek(PointerEventArgs e)
    {
        if (Bounds.Width <= 0) return;
        RequestSeek(e.GetPosition(this).X / Bounds.Width);
    }

    /// <summary>Asks for the playhead at <paramref name="fraction"/> of the track, kept within it.</summary>
    internal void RequestSeek(double fraction) => SeekRequested?.Invoke(this, Math.Clamp(fraction, 0, 1));

    /// <summary>To UI Automation and a screen reader the waveform is what it does: a slider whose value is the playhead.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new WaveformAutomationPeer(this);

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var peaks = Peaks;
        if (peaks is not { Count: > 0 }) return;

        var geo = EnvelopeGeometry(peaks, Bounds.Size);
        double progX = Math.Clamp(Progress, 0, 1) * w;

        if (UnplayedBrush is { } unplayed && progX < w)
            using (context.PushClip(new Rect(progX, 0, w - progX, h)))
                context.DrawGeometry(unplayed, null, geo);

        if (PlayedBrush is { } played)
        {
            if (progX > 0)
                using (context.PushClip(new Rect(0, 0, progX, h)))
                    context.DrawGeometry(played, null, geo);
            context.DrawRectangle(played, null, new Rect(Math.Max(0, progX - 0.5), 0, 1, h));
        }
    }

    private Geometry EnvelopeGeometry(IReadOnlyList<float> peaks, Size size)
    {
        if (_cache is not null && ReferenceEquals(_cacheKey, peaks) && _cacheSize == size)
            return _cache;

        double w = size.Width, mid = size.Height / 2;
        int n = peaks.Count;
        double Step(int i) => n == 1 ? 0 : (double)i / (n - 1) * w;
        float P(int i) => Math.Clamp(peaks[i], 0f, 1f);

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(0, mid - P(0) * mid), isFilled: true);
            for (int i = 1; i < n; i++)
                ctx.LineTo(new Point(Step(i), mid - P(i) * mid));
            for (int i = n - 1; i >= 0; i--)
                ctx.LineTo(new Point(Step(i), mid + P(i) * mid));
            ctx.EndFigure(isClosed: true);
        }

        _cache = geo;
        _cacheKey = peaks;
        _cacheSize = size;
        return geo;
    }
}
