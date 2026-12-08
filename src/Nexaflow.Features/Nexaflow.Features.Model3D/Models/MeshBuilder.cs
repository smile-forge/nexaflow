using System.Numerics;

namespace Nexaflow.Features.Model3D.Models;

/// <summary>One corner of a triangle as a loader reads it: where it is, its normal if the file gives one, and where it samples a texture.</summary>
public readonly record struct MeshVertex(Vector3 Position, Vector3? Normal, Vector2 TexCoord);

/// <summary>
/// Gathers one mesh's triangles as a loader reads them and makes the <see cref="SceneMesh"/> the stage draws. Corners that share a
/// position, normal and texture coordinate become one vertex. A corner whose normal the file left out, or gave as zero, takes its
/// triangle's own normal, so every triangle is lit: a file with no normals at all is drawn flat, facet by facet.
/// </summary>
public sealed class MeshBuilder
{
    private readonly List<float> _vertices = [];
    private readonly List<uint> _indices = [];
    private readonly Dictionary<(Vector3 Position, Vector3 Normal, Vector2 TexCoord), uint> _seen = [];
    private SceneBounds _bounds = SceneBounds.Empty;

    public int TriangleCount => _indices.Count / 3;

    public int VertexCount => _vertices.Count / SceneMesh.Stride;

    public void AddTriangle(in MeshVertex a, in MeshVertex b, in MeshVertex c)
    {
        var face = FaceNormal(a.Position, b.Position, c.Position);
        _indices.Add(VertexOf(a, face));
        _indices.Add(VertexOf(b, face));
        _indices.Add(VertexOf(c, face));
    }

    public SceneMesh Build(SceneColour colour, SceneTexture? texture) => new([.. _vertices], [.. _indices], colour, texture, _bounds);

    /// <summary>
    /// A mesh the file has already indexed (Assimp's), taken as it is, with no vertex looked up twice. A vertex with no normal, or a zero
    /// one, takes the area-weighted normal of the triangles around it.
    /// </summary>
    public static SceneMesh FromIndexed(IReadOnlyList<Vector3> positions, IReadOnlyList<Vector3>? normals, IReadOnlyList<Vector2>? texCoords,
                                        IReadOnlyList<int> triangles, SceneColour colour, SceneTexture? texture)
    {
        var count = positions.Count;
        var made = MadeNormals(positions, normals, triangles);

        var vertices = new float[count * SceneMesh.Stride];
        var bounds = SceneBounds.Empty;
        for (var i = 0; i < count; i++)
        {
            var p = positions[i];
            var n = made?[i] ?? Vector3.Normalize(normals![i]);
            var uv = texCoords is not null && i < texCoords.Count ? texCoords[i] : Vector2.Zero;
            var at = i * SceneMesh.Stride;
            vertices[at] = p.X; vertices[at + 1] = p.Y; vertices[at + 2] = p.Z;
            vertices[at + 3] = n.X; vertices[at + 4] = n.Y; vertices[at + 5] = n.Z;
            vertices[at + 6] = uv.X; vertices[at + 7] = uv.Y;
            bounds = bounds.Include(p);
        }

        var indices = new uint[triangles.Count - (triangles.Count % 3)];
        for (var i = 0; i < indices.Length; i++) indices[i] = (uint)triangles[i];
        return new SceneMesh(vertices, indices, colour, texture, bounds);
    }

    /// <summary>Every vertex's normal when any one of them needs making, else null; one given by the file is kept.</summary>
    private static Vector3[]? MadeNormals(IReadOnlyList<Vector3> positions, IReadOnlyList<Vector3>? normals, IReadOnlyList<int> triangles)
    {
        bool Given(int i) => normals is not null && i < normals.Count && normals[i].LengthSquared() > 1e-12f;

        var count = positions.Count;
        var all = true;
        for (var i = 0; i < count && all; i++) all = Given(i);
        if (all) return null;

        var made = new Vector3[count];
        for (var t = 0; t + 2 < triangles.Count; t += 3)
        {
            int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
            var weighted = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);  // its length is twice the area
            made[a] += weighted; made[b] += weighted; made[c] += weighted;
        }
        for (var i = 0; i < count; i++)
            made[i] = Given(i) ? Vector3.Normalize(normals![i])
                    : made[i].LengthSquared() > 0 ? Vector3.Normalize(made[i])
                    : Vector3.UnitZ;
        return made;
    }

    /// <summary>The unit normal of the triangle's front, counter-clockwise; up the Z axis for a triangle with no area.</summary>
    public static Vector3 FaceNormal(Vector3 a, Vector3 b, Vector3 c)
    {
        var cross = Vector3.Cross(b - a, c - a);
        return cross.LengthSquared() > 0 ? Vector3.Normalize(cross) : Vector3.UnitZ;
    }

    private uint VertexOf(in MeshVertex corner, Vector3 face)
    {
        var normal = corner.Normal is { } given && given.LengthSquared() > 1e-12f ? Vector3.Normalize(given) : face;
        var key = (corner.Position, normal, corner.TexCoord);
        if (_seen.TryGetValue(key, out var index)) return index;

        index = (uint)VertexCount;
        _vertices.AddRange([corner.Position.X, corner.Position.Y, corner.Position.Z, normal.X, normal.Y, normal.Z, corner.TexCoord.X, corner.TexCoord.Y]);
        _bounds = _bounds.Include(corner.Position);
        _seen[key] = index;
        return index;
    }
}
