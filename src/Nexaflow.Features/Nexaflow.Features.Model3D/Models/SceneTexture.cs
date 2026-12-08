namespace Nexaflow.Features.Model3D.Models;

/// <summary>
/// A picture a mesh is painted with, held as the file stored it (PNG, JPEG, …). The model has no image codec: the view decodes it for the
/// GPU, and a picture it cannot decode leaves the mesh in its material's colour.
/// </summary>
/// <param name="Name">What the file calls it: a path for a separate file, the image's name for an embedded one.</param>
/// <param name="Encoded">The image file's bytes.</param>
public sealed class SceneTexture(string name, byte[] encoded)
{
    public string Name { get; } = name;

    public ReadOnlyMemory<byte> Encoded { get; } = encoded;
}
