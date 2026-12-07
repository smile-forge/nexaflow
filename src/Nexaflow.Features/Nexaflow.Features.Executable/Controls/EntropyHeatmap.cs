using System;
using System.Collections.Generic;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Nexaflow.IO.Pe;
using Nexaflow.Localization;

namespace Nexaflow.Features.Executable.Controls;

/// <summary>
/// A horizontal strip showing entropy across the whole file, one column per sample.
/// <para>
/// Drawn rather than charted because the shape is the message: a uniform mid band is ordinary code,
/// a flat low run is padding, and a solid high block is compressed or encrypted data. A packed
/// binary is recognisable here at a glance, before any number is read.
/// </para>
/// <para>
/// Colours come from feature-owned theme tokens bound to its brushes, so a theme retunes the ramp without this control knowing
/// anything about it. The literals are last-resort fallbacks for a theme that somehow supplies none. The sample under the pointer
/// is named in its tooltip and outlined, and a press on it — or Enter on the one the arrow keys moved to — opens its bytes.
/// </para>
/// </summary>
public sealed class EntropyHeatmap : Control
{
    public static readonly StyledProperty<IReadOnlyList<double>?> BucketsProperty =
        AvaloniaProperty.Register<EntropyHeatmap, IReadOnlyList<double>?>(nameof(Buckets));

    public static readonly StyledProperty<IBrush?> LowBrushProperty =
        AvaloniaProperty.Register<EntropyHeatmap, IBrush?>(nameof(LowBrush));

    public static readonly StyledProperty<IBrush?> MidBrushProperty =
        AvaloniaProperty.Register<EntropyHeatmap, IBrush?>(nameof(MidBrush));

    public static readonly StyledProperty<IBrush?> HighBrushProperty =
        AvaloniaProperty.Register<EntropyHeatmap, IBrush?>(nameof(HighBrush));

    public static readonly StyledProperty<IBrush?> ThresholdBrushProperty =
        AvaloniaProperty.Register<EntropyHeatmap, IBrush?>(nameof(ThresholdBrush));

    /// <summary>What outlines the sample under the pointer, or the one the keyboard is on.</summary>
    public static readonly StyledProperty<IBrush?> MarkBrushProperty =
        AvaloniaProperty.Register<EntropyHeatmap, IBrush?>(nameof(MarkBrush));

    /// <summary>
    /// Invoked with the zero-based sample index when the strip is clicked. The strip is a map of the
    /// file, so a click on a suspicious band should be able to go straight to those bytes.
    /// </summary>
    public static readonly StyledProperty<ICommand?> BucketCommandProperty =
        AvaloniaProperty.Register<EntropyHeatmap, ICommand?>(nameof(BucketCommand));

    /// <summary>Per-column brushes, rebuilt only when the ramp changes rather than per paint.</summary>
    private IBrush[]? _ramp;

    /// <summary>The sample under the pointer, or the one the arrow keys moved to; -1 for none.</summary>
    private int _marked = -1;

    static EntropyHeatmap()
    {
        AffectsRender<EntropyHeatmap>(BucketsProperty, ThresholdBrushProperty, MarkBrushProperty);
        FocusableProperty.OverrideDefaultValue<EntropyHeatmap>(true);
    }

    public EntropyHeatmap()
    {
        Cursor = new Cursor(StandardCursorType.Cross);
    }

    public IReadOnlyList<double>? Buckets
    {
        get => GetValue(BucketsProperty);
        set => SetValue(BucketsProperty, value);
    }

    public IBrush? LowBrush
    {
        get => GetValue(LowBrushProperty);
        set => SetValue(LowBrushProperty, value);
    }

    public IBrush? MidBrush
    {
        get => GetValue(MidBrushProperty);
        set => SetValue(MidBrushProperty, value);
    }

    public IBrush? HighBrush
    {
        get => GetValue(HighBrushProperty);
        set => SetValue(HighBrushProperty, value);
    }

    public IBrush? ThresholdBrush
    {
        get => GetValue(ThresholdBrushProperty);
        set => SetValue(ThresholdBrushProperty, value);
    }

    public IBrush? MarkBrush
    {
        get => GetValue(MarkBrushProperty);
        set => SetValue(MarkBrushProperty, value);
    }

    public ICommand? BucketCommand
    {
        get => GetValue(BucketCommandProperty);
        set => SetValue(BucketCommandProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == LowBrushProperty || change.Property == MidBrushProperty || change.Property == HighBrushProperty)
        {
            _ramp = null;
            InvalidateVisual();
        }
        else if (change.Property == BucketsProperty)
        {
            Mark(-1);
        }
    }

    /// <summary>
    /// A bare control has no part in UI automation unless it says so — invisible to a screen reader, and to a UI test looking it
    /// up by automation id. An image is what it is.
    /// </summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new HeatmapAutomationPeer(this);

    /// <summary>Painting a transparent backdrop is what makes the whole strip hit-testable, including the empty space above a short bar.</summary>
    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        RenderStrip(context);
    }

    // ── Pointer ───────────────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

        if (SampleAt(e.GetPosition(this).X) is not { } index) return;

        Focus();
        Mark(index);
        Open(index);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (SampleAt(e.GetPosition(this).X) is { } index) Mark(index);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (!IsFocused) Mark(-1);
    }

    // ── Keyboard: a sample to a press, the strip walked by the arrows ────────

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);

        int count = Buckets?.Count ?? 0;
        if (count == 0) return;

        int at = Math.Max(_marked, 0);
        switch (e.Key)
        {
            case Key.Left:     Mark(Math.Max(0, at - 1));                     break;
            case Key.Right:    Mark(Math.Min(count - 1, _marked < 0 ? 0 : at + 1)); break;
            case Key.PageUp:   Mark(Math.Max(0, at - Math.Max(1, count / 16)));  break;
            case Key.PageDown: Mark(Math.Min(count - 1, at + Math.Max(1, count / 16))); break;
            case Key.Home:     Mark(0);                                       break;
            case Key.End:      Mark(count - 1);                               break;
            case Key.Enter or Key.Space when _marked >= 0: Open(_marked);     break;
            default: return;
        }
        e.Handled = true;
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        if (!IsPointerOver) Mark(-1);
    }

    private int? SampleAt(double x)
    {
        int count = Buckets?.Count ?? 0;
        if (count == 0 || Bounds.Width <= 0) return null;
        return Math.Clamp((int)(x / Bounds.Width * count), 0, count - 1);
    }

    private void Open(int index)
    {
        if (BucketCommand is { } command && command.CanExecute(index)) command.Execute(index);
    }

    private void Mark(int index)
    {
        if (index == _marked) return;
        _marked = index;

        var buckets = Buckets;
        ToolTip.SetTip(this, index >= 0 && buckets is not null && index < buckets.Count
            ? Str.Format("Executable.Entropy.SampleTipFormat", index + 1, buckets.Count, buckets[index]) +
              (BucketCommand is null ? "" : "\n" + Str.Get("Executable.Entropy.OpenTip"))
            : null);
        InvalidateVisual();
    }

    // ── Painting ──────────────────────────────────────────────────────────────

    /// <summary>Draws the strip itself: one column per sample, height and colour both driven by
    /// entropy so the two reinforce each other.</summary>
    private void RenderStrip(DrawingContext context)
    {
        var buckets = Buckets;
        double width = Bounds.Width, height = Bounds.Height;
        if (buckets is null || buckets.Count == 0 || width <= 0 || height <= 0) return;

        var ramp = _ramp ??= BuildRamp();

        // One rectangle per column, snapped so a 512-sample strip in a 400px panel has no seams.
        double columnWidth = width / buckets.Count;
        for (int i = 0; i < buckets.Count; i++)
        {
            double value = Math.Clamp(buckets[i] / 8.0, 0, 1);
            var brush = ramp[Math.Clamp((int)(value * (ramp.Length - 1)), 0, ramp.Length - 1)];

            double x     = i * columnWidth;
            double right = Math.Min(width, (i + 1) * columnWidth);
            double bar   = Math.Max(1, height * value);
            context.FillRectangle(brush, new Rect(x, height - bar, Math.Max(1, right - x), bar));
        }

        // The packing threshold, so "above this line is suspicious" is visible without a legend.
        if (ThresholdBrush is { } marker)
        {
            double y = height - height * (PeEntropy.PackedThreshold / 8.0);
            context.FillRectangle(marker, new Rect(0, y, width, 1));
        }

        // The sample a press would open.
        if (_marked >= 0 && _marked < buckets.Count && MarkBrush is { } mark)
        {
            double x = _marked * columnWidth;
            context.DrawRectangle(null, new ImmutablePen(mark.ToImmutable(), 1),
                                  new Rect(x + 0.5, 0.5, Math.Max(2, columnWidth) - 1, height - 1));
        }
    }

    private IBrush[] BuildRamp()
    {
        var low  = ColorOf(LowBrush,  Color.FromRgb(0x2F, 0x6F, 0xB5));
        var mid  = ColorOf(MidBrush,  Color.FromRgb(0xC9, 0xA2, 0x27));
        var high = ColorOf(HighBrush, Color.FromRgb(0xC4, 0x46, 0x3A));

        const int steps = 64;
        var ramp = new IBrush[steps];
        for (int i = 0; i < steps; i++)
        {
            double t = i / (double)(steps - 1);
            var colour = t < 0.5 ? Lerp(low, mid, t * 2) : Lerp(mid, high, (t - 0.5) * 2);
            ramp[i] = new ImmutableSolidColorBrush(colour);
        }
        return ramp;
    }

    private static Color ColorOf(IBrush? brush, Color fallback)
        => brush is ISolidColorBrush solid ? solid.Color : fallback;

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t),
        (byte)(a.G + (b.G - a.G) * t),
        (byte)(a.B + (b.B - a.B) * t));

    private sealed class HeatmapAutomationPeer(EntropyHeatmap owner) : ControlAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}
