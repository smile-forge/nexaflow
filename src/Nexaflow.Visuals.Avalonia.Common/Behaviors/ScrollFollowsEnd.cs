using Avalonia;
using Avalonia.Controls;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// Keeps a <see cref="ScrollViewer"/> at its end while what it shows grows — a reply being written, a log
/// being appended to — as long as the reader was at the end when it grew. Scrolled back to read something
/// earlier, they are left where they are. Switch it on with <c>beh:ScrollFollowsEnd.IsEnabled="True"</c>.
/// </summary>
public static class ScrollFollowsEnd
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollViewer, bool>("IsEnabled", typeof(ScrollFollowsEnd));

    public static void SetIsEnabled(AvaloniaObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(AvaloniaObject element) => element.GetValue(IsEnabledProperty);

    static ScrollFollowsEnd() => IsEnabledProperty.Changed.AddClassHandler<ScrollViewer>(OnIsEnabledChanged);

    private static void OnIsEnabledChanged(ScrollViewer viewer, AvaloniaPropertyChangedEventArgs e)
    {
        viewer.ScrollChanged -= OnScrollChanged;
        if (e.GetNewValue<bool>()) viewer.ScrollChanged += OnScrollChanged;
    }

    private static void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentDelta.Y <= 0 || sender is not ScrollViewer viewer) return;

        // Where the end was before this growth: the reader was following it if the viewport reached it.
        var endBefore = viewer.Extent.Height - e.ExtentDelta.Y;
        if (viewer.Offset.Y + viewer.Viewport.Height >= endBefore - 1)
            viewer.ScrollToEnd();
    }
}
