using Nexaflow.Features.Model3D.Models;

namespace Nexaflow.Features.Model3D.Loaders;

/// <summary>
/// The shared material-colouring decision every loader uses, so all formats separate their materials the same way. Textured materials
/// keep their own colour. Among the untextured ones, the file's authored colours are kept only when they are <i>already all distinct</i>.
/// Otherwise every untextured material is tinted from the categorical palette in order, so materials the file left the same colour (e.g.
/// an FBX where every material defaults to grey) become individually visible.
/// </summary>
internal static class CategoricalTinting
{
    /// <summary>Display colour per material (index-aligned to <paramref name="materials"/>). Null means "no colour", and the caller
    /// falls back to <see cref="SceneColour.Untinted"/>.</summary>
    public static SceneColour?[] Resolve(IReadOnlyList<(SceneColour? Colour, bool HasTexture)> materials, IReadOnlyList<SceneColour> palette)
    {
        var result = new SceneColour?[materials.Count];

        var untextured = Enumerable.Range(0, materials.Count).Where(i => !materials[i].HasTexture).ToList();
        var authored = untextured.Where(i => materials[i].Colour is not null)
                                 .Select(i => materials[i].Colour!.Value).ToList();

        // Keep authored colours only if every untextured material has one and they're all different.
        var allDistinct = authored.Count == untextured.Count && authored.Distinct().Count() == authored.Count;
        var tint = palette.Count > 0 && untextured.Count > 0 && !allDistinct;

        var next = 0;
        for (var i = 0; i < materials.Count; i++)
        {
            if (materials[i].HasTexture) { result[i] = materials[i].Colour; continue; }
            result[i] = tint ? palette[next++ % palette.Count] : materials[i].Colour;
        }

        return result;
    }
}
