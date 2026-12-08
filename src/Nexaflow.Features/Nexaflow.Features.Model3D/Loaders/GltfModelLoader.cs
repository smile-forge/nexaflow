using System.IO;
using System.Numerics;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Localization;
using SharpGLTF.Geometry;
using SharpGLTF.Schema2;
using GltfMaterial = SharpGLTF.Schema2.Material;

namespace Nexaflow.Features.Model3D.Loaders;

/// <summary>
/// Loads glTF / glb through SharpGLTF. SharpGLTF evaluates the scene graph into world-space triangles, applying node transforms and
/// repeating instanced parts, and these are grouped one mesh per material. Base colour is reproduced: the factor, and the base-colour
/// texture where the file carries a picture the view can decode. Richer glTF content (animations, cameras other than the one opened from,
/// lights, skins, the rest of PBR) is reported as not rendered.
/// </summary>
public sealed class GltfModelLoader : IModelLoader
{
    public string Name => "glTF";

    public IReadOnlyList<string> SupportedExtensions { get; } = [".gltf", ".glb"];

    public bool CanLoad(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public LoadedModel Load(string path, IReadOnlyList<SceneColour> palette)
    {
        var model = ModelRoot.Load(path);
        var scene = model.DefaultScene ?? (model.LogicalScenes.Count > 0 ? model.LogicalScenes[0] : null);

        var meshes = new List<SceneMesh>();
        var materials = new List<ModelMaterial>();

        if (scene is not null)
        {
            // Group triangles by source material (keyed by logical index; -1 = no material), so each material becomes one mesh.
            var described = new Dictionary<int, Described>();
            var buckets = new Dictionary<int, MeshBuilder>();
            foreach (var (a, b, c, material) in scene.EvaluateTriangles())
            {
                var key = material?.LogicalIndex ?? -1;
                if (!buckets.TryGetValue(key, out var builder))
                {
                    buckets[key] = builder = new MeshBuilder();
                    described[key] = Describe(material);
                }
                var set = described[key].TexCoordSet;
                builder.AddTriangle(Corner(a, set), Corner(b, set), Corner(c, set));
            }

            // Resolve a display colour per material with the shared tinting rule, then build a mesh each.
            var ordered = buckets.Keys.ToList();
            var resolved = CategoricalTinting.Resolve(
                ordered.Select(k => (described[k].Colour, described[k].TextureName is not null)).ToList(), palette);

            for (var i = 0; i < ordered.Count; i++)
            {
                var builder = buckets[ordered[i]];
                if (builder.VertexCount == 0) continue;

                var about = described[ordered[i]];
                var drawn = about.Texture is not null ? about.Colour ?? new SceneColour(0xFF, 0xFF, 0xFF) : resolved[i] ?? SceneColour.Untinted;
                meshes.Add(builder.Build(drawn, about.Texture));
                materials.Add(new ModelMaterial(
                    string.IsNullOrWhiteSpace(about.Name) ? Str.Format("Model3D.Inspector.MaterialFallbackFormat", materials.Count + 1) : about.Name,
                    resolved[i], about.TextureName));
            }
        }

        var initialView = ExtractCamera(model);
        var isGlb = Path.GetExtension(path).Equals(".glb", StringComparison.OrdinalIgnoreCase);
        return new LoadedModel
        {
            Scene = new ModelScene(meshes),
            FormatName = isGlb ? "glTF (GLB)" : "glTF",
            Materials = materials,
            UnsupportedElements = DescribeUnsupported(model, usedCamera: initialView is not null),
            InitialView = initialView,
        };
    }

    private static MeshVertex Corner(IVertexBuilder vertex, int texCoordSet)
    {
        var geometry = vertex.GetGeometry();
        Vector3? normal = geometry.TryGetNormal(out var n) ? n : null;
        var material = vertex.GetMaterial();
        var uv = texCoordSet < material.MaxTextCoords ? material.GetTexCoord(texCoordSet) : Vector2.Zero;
        return new MeshVertex(geometry.GetPosition(), normal, uv);
    }

    /// <summary>The first node with a camera becomes the authored view: glTF cameras look down local -Z with +Y up, so the world
    /// position, look and up come from the node's world matrix.</summary>
    private static ModelCameraView? ExtractCamera(ModelRoot model)
    {
        foreach (var node in model.LogicalNodes)
        {
            if (node.Camera is null) continue;
            var m = node.WorldMatrix; // translation in M41..M43; basis rows M11.. / M21.. / M31..
            var look = new Vector3(-m.M31, -m.M32, -m.M33);
            if (look.LengthSquared() < 1e-12f) continue;
            var up = new Vector3(m.M21, m.M22, m.M23);
            up = up.LengthSquared() < 1e-12f ? Vector3.UnitY : Vector3.Normalize(up);
            return new ModelCameraView(new Vector3(m.M41, m.M42, m.M43), Vector3.Normalize(look), up);
        }
        return null;
    }

    /// <summary>What a glTF material shows: its name, base colour factor, and its base-colour texture with the coordinate set it samples.
    /// The shared tinter decides the colour of an untextured one.</summary>
    private static Described Describe(GltfMaterial? material)
    {
        if (material?.FindChannel("BaseColor") is not { } channel) return new Described(material?.Name ?? string.Empty, null, null, null, 0);

        var factor = channel.Color; // RGBA, linear 0..1
        var colour = SceneColour.FromLinear(factor.X, factor.Y, factor.Z);
        if (channel.Texture?.PrimaryImage is not { } image) return new Described(material.Name ?? string.Empty, colour, null, null, 0);

        var name = string.IsNullOrWhiteSpace(image.Name) ? Str.Get("Model3D.Inspector.EmbeddedTexture") : image.Name;
        var content = image.Content;
        // A picture the view can decode is drawn; a GPU-compressed one (DDS, KTX2) leaves the mesh in its base colour.
        var drawable = content.IsPng || content.IsJpg || content.IsWebp;
        var texture = drawable ? new SceneTexture(name, content.Content.ToArray()) : null;
        return new Described(material.Name ?? string.Empty, colour, name, texture, channel.TextureCoordinate);
    }

    private static IReadOnlyList<string> DescribeUnsupported(ModelRoot model, bool usedCamera)
    {
        var list = new List<string>();
        if (model.LogicalAnimations.Count > 0) list.Add(Str.Format("Model3D.Inspector.Omission.AnimationsFormat", model.LogicalAnimations.Count));
        if (model.LogicalCameras.Count > 0 && !usedCamera) list.Add(Str.Format("Model3D.Inspector.Omission.CamerasFormat", model.LogicalCameras.Count));
        if (model.LogicalSkins.Count > 0) list.Add(Str.Format("Model3D.Inspector.Omission.SkinsFormat", model.LogicalSkins.Count));
        if (model.LogicalPunctualLights.Count > 0) list.Add(Str.Format("Model3D.Inspector.Omission.PunctualLightsFormat", model.LogicalPunctualLights.Count));
        if (model.LogicalImages.Count > 0) list.Add(Str.Format("Model3D.Inspector.Omission.TextureImagesFormat", model.LogicalImages.Count));
        return list;
    }

    private sealed record Described(string Name, SceneColour? Colour, string? TextureName, SceneTexture? Texture, int TexCoordSet);
}
