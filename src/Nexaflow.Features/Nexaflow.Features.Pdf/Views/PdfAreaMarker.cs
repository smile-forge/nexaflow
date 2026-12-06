using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Nexaflow.Features.Pdf.Views;

/// <summary>
/// A frame drawn over part of the pages while something offered about it is open — the image Edit image is for — so the reader sees what
/// it acts on before choosing. Drawn in the theme's accent over whatever the page shows there, in the pages' own coordinates; never hit.
/// It goes with the next press or key anywhere in the window, which is what puts the ribbon offering it away.
/// </summary>
public sealed class PdfAreaMarker : Control
{
    private Rect? _area;
    private TopLevel? _watched;

    public PdfAreaMarker() => IsHitTestVisible = false;

    /// <summary>Frames <paramref name="area"/>, in the pages' coordinates, until the next press or key.</summary>
    public void Show(Rect area)
    {
        _area = area;
        InvalidateVisual();
        Watch();
    }

    /// <summary>Frames nothing.</summary>
    public void Hide()
    {
        if (_area is null) return;
        _area = null;
        InvalidateVisual();
        Unwatch();
    }

    public override void Render(DrawingContext context)
    {
        if (_area is not { } area || !this.TryFindResource("AccentBrush", ActualThemeVariant, out var found) || found is not ISolidColorBrush accent)
            return;

        context.DrawRectangle(new ImmutableSolidColorBrush(accent.Color, 0.15), new ImmutablePen(new ImmutableSolidColorBrush(accent.Color), 2), area);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Hide();
        base.OnDetachedFromVisualTree(e);
    }

    private void Watch()
    {
        if (_watched is not null || TopLevel.GetTopLevel(this) is not { } window) return;
        _watched = window;
        window.AddHandler(PointerPressedEvent, Dismissed, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(KeyDownEvent, Dismissed, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void Unwatch()
    {
        if (_watched is not { } window) return;
        window.RemoveHandler(PointerPressedEvent, Dismissed);
        window.RemoveHandler(KeyDownEvent, Dismissed);
        _watched = null;
    }

    private void Dismissed(object? sender, RoutedEventArgs e) => Hide();
}
