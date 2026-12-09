using Nexaflow.Services.Initiatives.Graph.Model;

namespace Nexaflow.Features.ProductManager.Graph.Model;

/// <summary>
/// Which theme colour stands for what on the graph, as resource keys a view resolves: a community's swatch from the
/// categorical <c>Swatch.*</c> bank (colour encodes community; shape and size encode kind), and a hyperedge's glyph by its
/// relationship. Colours repeat past the bank's size — adjacent communities rarely collide, and the Segments rail tells
/// them apart.
/// </summary>
public static class GraphPalette
{
    /// <summary>The order communities take the bank's colours in: chosen so neighbouring ids land on distinct hues.</summary>
    private static readonly string[] CommunityKeys =
    [
        "Swatch.Blue", "Swatch.Orange", "Swatch.Green", "Swatch.Purple", "Swatch.Pink", "Swatch.Cyan",
        "Swatch.Amber", "Swatch.Teal", "Swatch.Lime", "Swatch.Red", "Swatch.Yellow", "Swatch.Slate",
    ];

    /// <summary>The swatch a community's nodes and its rail row are drawn in; none, or a negative id, takes the first.</summary>
    public static string CommunityKey(int? community) =>
        community is int c && c >= 0 ? CommunityKeys[c % CommunityKeys.Length] : CommunityKeys[0];

    /// <summary>The colour of a hyperedge's connector glyph and spokes.</summary>
    public static string GlyphKey(string relationship) => relationship switch
    {
        HyperRelationship.Calls     => "Swatch.Cyan",
        HyperRelationship.Signature => "Swatch.Purple",
        HyperRelationship.Annotated => "Swatch.Amber",
        _                           => "AccentBrush",
    };
}
