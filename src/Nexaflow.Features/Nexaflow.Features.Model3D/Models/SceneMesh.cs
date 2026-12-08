namespace Nexaflow.Features.Model3D.Models;

/// <summary>
/// One drawable part of a model: triangles in world space that share one material. It holds interleaved vertices (position, normal and
/// texture coordinate, <see cref="Stride"/> floats each) and the triangles' indices into them. A loader builds it off the UI thread through
/// <see cref="MeshBuilder"/>, and nothing changes it after that, so the view uploads it to the GPU as it is. The wireframe draws its
/// edges, which are worked out the first time they are asked for and then kept.
/// </summary>
public sealed class SceneMesh
{
    /// <summary>Floats per vertex: x, y, z, then the normal's x, y, z, then u, v.</summary>
    public const int Stride = 8;

    /// <summary>Where in a vertex the normal starts.</summary>
    public const int NormalOffset = 3;

    /// <summary>Where in a vertex the texture coordinate starts.</summary>
    public const int TexCoordOffset = 6;

    private readonly float[] _vertices;
    private readonly uint[] _indices;
    private uint[]? _edges;

    internal SceneMesh(float[] vertices, uint[] indices, SceneColour colour, SceneTexture? texture, SceneBounds bounds)
    {
        _vertices = vertices;
        _indices = indices;
        Colour = colour;
        Texture = texture;
        Bounds = bounds;
    }

    public ReadOnlySpan<float> Vertices => _vertices;

    public ReadOnlySpan<uint> Indices => _indices;

    public int VertexCount => _vertices.Length / Stride;

    public int TriangleCount => _indices.Length / 3;

    /// <summary>The colour it is drawn in. With a <see cref="Texture"/> the picture is multiplied by it, so white shows the picture as it is.</summary>
    public SceneColour Colour { get; }

    /// <summary>The picture it is painted with, if its material names one the file holds or points to.</summary>
    public SceneTexture? Texture { get; }

    public SceneBounds Bounds { get; }

    /// <summary>
    /// Every edge of its triangles once, as pairs of vertex indices: what the wireframe draws. An edge two triangles share is drawn once.
    /// Built on first use and kept, so a mesh never shown as a wireframe never pays for it.
    /// </summary>
    public ReadOnlySpan<uint> Edges => _edges ??= EdgesOf(_indices);

    private static uint[] EdgesOf(uint[] indices)
    {
        var seen = new HashSet<ulong>(indices.Length);
        var edges = new List<uint>(indices.Length * 2);
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            Add(indices[i], indices[i + 1]);
            Add(indices[i + 1], indices[i + 2]);
            Add(indices[i + 2], indices[i]);
        }
        return [.. edges];

        void Add(uint a, uint b)
        {
            var (low, high) = a < b ? (a, b) : (b, a);
            if (!seen.Add(((ulong)low << 32) | high)) return;
            edges.Add(low);
            edges.Add(high);
        }
    }
}
