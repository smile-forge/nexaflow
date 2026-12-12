using Avalonia;
using Avalonia.Controls;


namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// A border so many device pixels thick on each side, whatever the display's scale — set with <c>beh:DevicePixels.Border="0,1,0,0"</c>
/// in place of <see cref="Border.BorderThickness"/>. A rule of one layout unit is a pixel and a half at 150%, which layout rounding
/// draws as two: a hairline that thickens with the scale and pushes what stands under it a pixel further down. Worked out again when the
/// window moves to a display of another scale.
/// </summary>
public static class DevicePixels
{
    public static readonly AttachedProperty<Thickness?> BorderProperty =
        AvaloniaProperty.RegisterAttached<Border, Thickness?>("Border", typeof(DevicePixels));

    /// <summary>The window's scale being followed, so the border is worked out again when it changes.</summary>
    private static readonly AttachedProperty<IDisposable?> FollowedProperty =
        AvaloniaProperty.RegisterAttached<Border, IDisposable?>("Followed", typeof(DevicePixels));

    public static void SetBorder(AvaloniaObject element, Thickness? value) => element.SetValue(BorderProperty, value);

    public static Thickness? GetBorder(AvaloniaObject element) => element.GetValue(BorderProperty);

    static DevicePixels() => BorderProperty.Changed.AddClassHandler<Border>(OnBorderChanged);

    /// <summary>A thickness in device pixels as layout units at a display's scale.</summary>
    internal static Thickness InLayout(Thickness pixels, double scaling) =>
        new(pixels.Left / scaling, pixels.Top / scaling, pixels.Right / scaling, pixels.Bottom / scaling);

    private static void OnBorderChanged(Border border, AvaloniaPropertyChangedEventArgs e)
    {
        border.AttachedToVisualTree -= OnAttached;
        border.DetachedFromVisualTree -= OnDetached;
        Unfollow(border);
        if (e.GetNewValue<Thickness?>() is null) return;

        border.AttachedToVisualTree += OnAttached;
        border.DetachedFromVisualTree += OnDetached;
        Follow(border);
    }

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Border border) Follow(border);
    }

    private static void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Border border) Unfollow(border);
    }

    private static void Follow(Border border)
    {
        Unfollow(border);
        var top = TopLevel.GetTopLevel(border);
        Apply(border, top);
        if (top is null) return;

        border.SetValue(FollowedProperty, new ScaleFollowed(top, (_, _) => Apply(border, top)));
    }

    private static void Unfollow(Border border)
    {
        border.GetValue(FollowedProperty)?.Dispose();
        border.ClearValue(FollowedProperty);
    }

    private static void Apply(Border border, TopLevel? top)
    {
        if (GetBorder(border) is { } pixels) border.BorderThickness = InLayout(pixels, top?.RenderScaling ?? 1);
    }

    /// <summary>A window's scale followed until it is let go.</summary>
    private sealed class ScaleFollowed : IDisposable
    {
        private readonly TopLevel _top;
        private readonly EventHandler _rescaled;

        public ScaleFollowed(TopLevel top, EventHandler rescaled)
        {
            _top = top;
            _rescaled = rescaled;
            top.ScalingChanged += rescaled;
        }

        public void Dispose() => _top.ScalingChanged -= _rescaled;
    }
}
