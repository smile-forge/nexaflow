using Avalonia.Media;
using Nexaflow.Markdown.Layout;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>An ink, as the brush Avalonia paints with — immutable once made, so any thread may lay with it and any draw with it.</summary>
/// <param name="reach">
/// Where an ink made to mask with reaches (<see cref="ILayoutMedium.MaskInk"/>): Avalonia masks a layer of the size it is told, so the
/// mask carries the area it was made for. Empty for every other ink.
/// </param>
public sealed class AvaloniaInk(IBrush brush, LayoutRect reach) : LayoutInk
{
    public AvaloniaInk(IBrush brush) : this(brush, LayoutRect.Empty)
    {
    }

    public IBrush Brush { get; } = brush;

    /// <summary>The area a mask made of this ink covers — empty where it is no mask.</summary>
    public LayoutRect Reach { get; } = reach;

    public override LayoutColor Color => Brush is ISolidColorBrush { Color: var color }
        ? new LayoutColor(color.A, color.R, color.G, color.B)
        : default;

    public override bool Solid => Brush is ISolidColorBrush;
}
