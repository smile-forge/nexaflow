using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace Nexaflow.Features.WindowsFileSystem.Behaviors;

/// <summary>
/// Washes the row a drag is over, so a drop says where it will land by pointing at it rather than by spelling the path
/// out.
/// <para>
/// One wash exists at a time — moving it is what the caller does on every hover, and <see cref="Clear"/> takes it down
/// when the drag leaves or lands. Drawn on the adorner layer, so no host has to leave room for it and no shared row style
/// has to learn about dragging.
/// </para>
/// </summary>
public sealed class DropTargetHighlight
{
    private Control? _row;
    private Border? _wash;

    /// <summary>Moves the wash onto <paramref name="row"/>, or clears it when that is null.</summary>
    public void Show(Control? row)
    {
        if (row is null) { Clear(); return; }
        if (ReferenceEquals(row, _row)) return;

        Clear();
        if (AdornerLayer.GetAdornerLayer(row) is not { } layer) return;

        // The pair the app already uses to say "this is what is acted on": the text-selection wash, the selected row's edge.
        _wash = new Border { CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), IsHitTestVisible = false };
        _wash.Bind(Border.BackgroundProperty, row.GetResourceObservable("AccentSubtleBrush"));
        _wash.Bind(Border.BorderBrushProperty, row.GetResourceObservable("AccentBrush"));
        AdornerLayer.SetAdornedElement(_wash, row);
        layer.Children.Add(_wash);
        _row = row;
    }

    public void Clear()
    {
        if (_wash is not null && _row is not null && AdornerLayer.GetAdornerLayer(_row) is { } layer)
            layer.Children.Remove(_wash);
        _wash = null;
        _row  = null;
    }
}
