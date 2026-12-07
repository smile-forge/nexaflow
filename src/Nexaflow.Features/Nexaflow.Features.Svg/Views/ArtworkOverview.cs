using Avalonia;
using Avalonia.Media;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

namespace Nexaflow.Features.Svg.Views;

/// <summary>
/// What the pan/zoom surface's overview shows while the drawing is zoomed past the window: the drawing itself, small, so the box of what
/// the view shows sits over the part of the art it is — not over a blank outline. The artwork never changes once loaded, so neither does
/// this.
/// </summary>
internal sealed class ArtworkOverview(SvgArtworkImage image) : IPanZoomOverview
{
    public void Draw(DrawingContext context, OverviewPlacement placement) =>
        context.DrawImage(image, placement.Of(new Rect(image.Size)));

    event EventHandler? IPanZoomOverview.Changed
    {
        add { }
        remove { }
    }
}
