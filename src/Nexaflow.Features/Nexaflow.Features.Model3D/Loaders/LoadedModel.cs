using System.Numerics;
using Nexaflow.Features.Model3D.Models;

namespace Nexaflow.Features.Model3D.Loaders;

/// <summary>A material described for the inspector panel: its name plus what can be shown of it (diffuse colour, texture reference).
/// Both are optional: many meshes carry only a colour, and some only a texture.</summary>
public sealed record ModelMaterial(string Name, SceneColour? DiffuseColor = null, string? Texture = null);

/// <summary>An authored camera viewpoint read from the file (only glTF carries one). The stage looks from <see cref="Position"/> along
/// the unit <see cref="LookDirection"/>, and the viewer works out the framing distance from the model's bounds. It is both the opening
/// view and the one Reset view returns to.</summary>
public sealed record ModelCameraView(Vector3 Position, Vector3 LookDirection, Vector3 UpDirection);

/// <summary>
/// The result of loading a 3D file: the <see cref="ModelScene"/> the stage draws, plus the metadata the footer and inspector show. An
/// <see cref="IModelLoader"/> builds it off the UI thread, and nothing changes it after, so it crosses to the UI thread as it is.
/// </summary>
public sealed class LoadedModel
{
    /// <summary>The geometry. Holds no mesh if the file held no renderable one.</summary>
    public required ModelScene Scene { get; init; }

    /// <summary>The format as the footer and the assistant name it (e.g. "STL", "glTF").</summary>
    public required string FormatName { get; init; }

    public int TriangleCount => Scene.TriangleCount;

    public int VertexCount => Scene.VertexCount;

    /// <summary>Distinct renderable meshes (≈ "polygon groups").</summary>
    public int MeshCount => Scene.Meshes.Count;

    public IReadOnlyList<ModelMaterial> Materials { get; init; } = [];

    /// <summary>Things the file declares that this viewer does not render: glTF animations, cameras, lights, skins; 3DS cameras; etc.
    /// They are listed in the inspector so the user knows what is left out.</summary>
    public IReadOnlyList<string> UnsupportedElements { get; init; } = [];

    /// <summary>The file's authored camera, if any (glTF only). Null means the viewer frames the model itself. It becomes the opening view
    /// and the one Reset view returns to.</summary>
    public ModelCameraView? InitialView { get; init; }
}
