namespace Nexaflow.Features.Model3D.Models;

/// <summary>The model as the stage draws it: its meshes in world space, the box around them all, and how much geometry they hold.</summary>
public sealed class ModelScene
{
    public ModelScene(IReadOnlyList<SceneMesh> meshes)
    {
        Meshes = meshes;
        foreach (var mesh in meshes)
        {
            Bounds = Bounds.Union(mesh.Bounds);
            TriangleCount += mesh.TriangleCount;
            VertexCount += mesh.VertexCount;
        }
    }

    public static ModelScene Empty { get; } = new([]);

    public IReadOnlyList<SceneMesh> Meshes { get; }

    public SceneBounds Bounds { get; } = SceneBounds.Empty;

    public int TriangleCount { get; }

    public int VertexCount { get; }
}
