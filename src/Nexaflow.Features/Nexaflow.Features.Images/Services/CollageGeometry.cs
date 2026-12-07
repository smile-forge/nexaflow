using Nexaflow.Interaction.Viewport;

namespace Nexaflow.Features.Images.Services;

/// <summary>
/// What the collage canvas is, as opposed to how a pan/zoom canvas behaves: fixed-footprint cards
/// scattered across an unbounded surface, and the scale range that keeps them findable.
/// <para>
/// The behaviour — cursor-anchored zoom, the drag, the overview and its inverse mapping — is the shared pan/zoom
/// surface, which the scratchpad's corkboard and markdown graph diagrams sit on too. What is left here is the two
/// things only the collage knows: how big a card is, and where the cards are.
/// </para>
/// </summary>
public static class CollageGeometry
{
    /// <summary>Collage card footprint — mirrors the card template's size.</summary>
    public const double CardW = 170, CardH = 150;

    /// <summary>How far the canvas may be zoomed. The floor stops a big collage being shrunk to
    /// nothing; the ceiling stops a thumbnail filling the screen as a blur.</summary>
    public const double MinScale = 0.2, MaxScale = 5.0;

    /// <summary>The union of every card's footprint, or null when there are no cards.</summary>
    public static CanvasBounds? ContentBounds(IEnumerable<(double X, double Y)> cards)
        => PanZoomGeometry.Bounds(cards.Select(c => (c.X, c.Y, CardW, CardH)));

    /// <summary>The view that centres the whole collage in a viewport, at scale 1.</summary>
    public static PanZoomView CentreOn(CanvasBounds content, double viewW, double viewH)
        => PanZoomGeometry.CentreOn(content, viewW, viewH);

    /// <summary>
    /// Where each of <paramref name="count"/> cards lies and how it is tilted: a loose square grid packed tighter than a card so
    /// neighbours overlap, each card nudged and turned by a draw from a fixed seed — so the same set scatters the same way every time
    /// it is shown, in this viewer or another.
    /// </summary>
    public static IReadOnlyList<CollageCard> Scatter(int count)
    {
        const double spacingX = 135, spacingY = 120, nudge = 60, turn = 26;   // turned up to ±13°
        int cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(count)));
        var draw = new Random(2027);
        var cards = new CollageCard[count];
        for (int i = 0; i < count; i++)
        {
            int row = i / cols, col = i % cols;
            double x = col * spacingX + (draw.NextDouble() - 0.5) * nudge;
            double y = row * spacingY + (draw.NextDouble() - 0.5) * nudge;
            cards[i] = new CollageCard(x, y, (draw.NextDouble() - 0.5) * turn);
        }
        return cards;
    }
}
/// <summary>Where a card lies on the collage — its top-left corner — and how far it is turned about its middle, in degrees.</summary>
public readonly record struct CollageCard(double X, double Y, double Tilt);
