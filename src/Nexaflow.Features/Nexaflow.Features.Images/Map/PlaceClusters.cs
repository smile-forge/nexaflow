namespace Nexaflow.Features.Images.Map;

/// <summary>Places near enough on screen to be one pin: where the pin goes, and which places it stands for.</summary>
public sealed record PlaceCluster(double X, double Y, IReadOnlyList<int> Members);

/// <summary>
/// Places gathered into pins for the zoom they are seen at: each square of the screen <c>cell</c> pixels across holds one pin, at
/// the middle of the places in it — so a thousand photos of one city are one pin with its count from afar, and come apart as the map
/// is zoomed in on them.
/// </summary>
public static class PlaceClusters
{
    /// <param name="places">Where each place is, in the map's own units.</param>
    /// <param name="scale">Screen pixels to one of the map's units, at the zoom the map is seen at.</param>
    /// <param name="cell">How far apart, in screen pixels, two pins stay.</param>
    public static IReadOnlyList<PlaceCluster> Of(IReadOnlyList<(double X, double Y)> places, double scale, double cell)
    {
        if (places.Count == 0 || scale <= 0 || cell <= 0) return [];
        double unit = cell / scale;
        return places.Select((p, i) => (p, i))
                     .GroupBy(x => ((long)Math.Floor(x.p.X / unit), (long)Math.Floor(x.p.Y / unit)))
                     .Select(g => new PlaceCluster(g.Average(x => x.p.X), g.Average(x => x.p.Y), [.. g.Select(x => x.i)]))
                     .ToList();
    }
}
