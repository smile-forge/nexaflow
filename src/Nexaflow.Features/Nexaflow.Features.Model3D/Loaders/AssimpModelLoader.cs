using System.IO;
using System.Numerics;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Localization;
using SharpAssimp;
using SharpAssimp.Configs;
using AssimpMaterial = SharpAssimp.Material;
using Nexaflow.IO.Common;

namespace Nexaflow.Features.Model3D.Loaders;

/// <summary>
/// The mesh loader for every format but glTF, backed by the native Assimp library (via SharpAssimp). Assimp imports dozens of formats;
/// this loader claims the genuine 3D-model ones: the plain meshes (STL, OBJ with its .mtl, 3DS, PLY) and the long tail (FBX, 3MF, AMF,
/// Collada, Blender, DirectX X and many more). Assimp triangulates, makes normals where the file has none (smooth across edges gentler than
/// <see cref="SmoothingAngle"/>), welds vertices and bakes node transforms. Meshes, diffuse colours and diffuse textures come through;
/// animations, cameras, lights and rigs are reported, not rendered.
/// </summary>
/// <remarks>
/// Registered after the glTF loader, so glTF/glb keep SharpGLTF's reader. Ambiguous or non-mesh formats Assimp also lists (e.g.
/// <c>.xml</c>, <c>.raw</c>, <c>.uc</c>, motion-capture <c>.bvh</c>) are deliberately left out so they don't take over other file types.
/// The native binary ships for win-x64/x86; elsewhere the import throws and the viewer shows a friendly error rather than crashing.
/// </remarks>
public sealed class AssimpModelLoader : IModelLoader
{
    /// <summary>The widest angle, in degrees, between two faces that a made normal smooths across; a sharper edge stays sharp.</summary>
    public const float SmoothingAngle = 66f;

    private static readonly SceneColour White = new(0xFF, 0xFF, 0xFF);

    public string Name => "Assimp (STL/OBJ/FBX/3MF/Collada/…)";

    // Curated from Assimp's import list: real 3D-model formats minus glTF/glb (the dedicated loader's) and minus generic,
    // animation-only or ambiguous ones.
    public IReadOnlyList<string> SupportedExtensions { get; } =
    [
        ".stl", ".obj", ".3ds", ".ply",
        ".3d", ".3mf", ".ac", ".ac3d", ".acc", ".amf", ".ase", ".b3d", ".blend", ".bsp", ".cob", ".dae",
        ".dxf", ".enff", ".fbx", ".hmp", ".ifc", ".ifczip", ".iqm", ".irr", ".irrmesh", ".lwo", ".lws",
        ".lxo", ".md2", ".md3", ".md5mesh", ".mdc", ".mdl", ".mesh", ".ms3d", ".ndo", ".nff", ".off",
        ".ogex", ".pmx", ".q3o", ".q3s", ".sib", ".smd", ".ter", ".vrm", ".x", ".x3d", ".x3db", ".xgl",
        ".zae", ".zgl",
    ];

    public bool CanLoad(string path) =>
        SupportedExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public LoadedModel Load(string path, IReadOnlyList<SceneColour> palette)
    {
        using var context = new AssimpContext();
        context.SetConfig(new NormalSmoothingAngleConfig(SmoothingAngle));
        const PostProcessSteps steps = PostProcessSteps.Triangulate
                                       | PostProcessSteps.GenerateSmoothNormals
                                       | PostProcessSteps.JoinIdenticalVertices
                                       | PostProcessSteps.PreTransformVertices;
        var scene = Path.GetExtension(path).Equals(".ifczip", StringComparison.OrdinalIgnoreCase)
            ? ImportIfcZip(context, path, steps)
            : context.ImportFile(path, steps);

        var meshes = new List<SceneMesh>();
        var materials = new List<ModelMaterial>();
        var hasBones = false;

        if (scene is { MeshCount: > 0 })
        {
            var source = scene.Materials;
            // Resolve a display colour per source material with the shared tinting rule (so materials the file left the same colour
            // become individually visible).
            var described = source.Select(Describe).ToList();
            var resolved = CategoricalTinting.Resolve(
                described.Select(d => (d.Colour, d.TexturePath is not null)).ToList(), palette);

            var pictures = new SceneTexture?[source.Count]; // read once per material, shared by its meshes
            var read = new bool[source.Count];
            var used = new bool[source.Count];

            foreach (var mesh in scene.Meshes)
            {
                var triangles = Triangles(mesh);
                if (mesh.VertexCount == 0 || triangles.Count == 0) continue;
                hasBones |= mesh.HasBones;

                var index = mesh.MaterialIndex >= 0 && mesh.MaterialIndex < source.Count ? mesh.MaterialIndex : -1;
                SceneTexture? texture = null;
                if (index >= 0)
                {
                    used[index] = true;
                    if (!read[index]) { pictures[index] = Picture(scene, described[index].TexturePath, path); read[index] = true; }
                    texture = pictures[index];
                }

                // A picture is drawn as it is (OBJ's convention); without one, the material's resolved colour.
                var colour = texture is not null ? White : (index >= 0 ? resolved[index] : null) ?? SceneColour.Untinted;
                meshes.Add(MeshBuilder.FromIndexed(
                    mesh.Vertices,
                    mesh.HasNormals ? mesh.Normals : null,
                    texture is not null && mesh.HasTextureCoords(0) ? TexCoords(mesh) : null,
                    triangles, colour, texture));
            }

            // Inspector: one row per material actually used, with its resolved colour.
            for (var i = 0; i < source.Count; i++)
            {
                if (!used[i]) continue;
                materials.Add(new ModelMaterial(
                    string.IsNullOrWhiteSpace(source[i].Name) ? Str.Format("Model3D.Inspector.MaterialFallbackFormat", materials.Count + 1) : source[i].Name,
                    resolved[i], described[i].TextureLabel));
            }
        }

        return new LoadedModel
        {
            Scene = new ModelScene(meshes),
            FormatName = Path.GetExtension(path).TrimStart('.').ToUpperInvariant(),
            Materials = materials,
            UnsupportedElements = DescribeUnsupported(scene, hasBones),
        };
    }

    /// <summary>
    /// An IFCZIP's model, read from the IFC file inside it: the Assimp the viewer ships finds no member in any IFCZIP — one 7-Zip wrote
    /// as much as any other — so the archive is opened here and its IFC handed over as the text it is.
    /// </summary>
    [LocalDiskOnly("the model was copied to this disk before the loader was handed its path, and the zip is that copy")]
    private static Scene ImportIfcZip(AssimpContext context, string path, PostProcessSteps steps)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(path);
        var ifc = zip.Entries.FirstOrDefault(entry => entry.FullName.EndsWith(".ifc", StringComparison.OrdinalIgnoreCase))
                  ?? throw new InvalidDataException(Str.Get("Model3D.Load.IfcZipHoldsNoIfc"));
        using var model = new MemoryStream();
        using (var member = ifc.Open()) member.CopyTo(model);
        model.Position = 0;
        return context.ImportFileFromStream(model, steps, "ifc");
    }

    private static List<int> Triangles(Mesh mesh)
    {
        var triangles = new List<int>(mesh.FaceCount * 3);
        foreach (var face in mesh.Faces)
            if (face.IndexCount == 3)
                triangles.AddRange(face.Indices);
        return triangles;
    }

    /// <summary>The first coordinate set, with v flipped: Assimp counts it from the picture's bottom, the stage from its top.</summary>
    private static List<Vector2> TexCoords(Mesh mesh) =>
        mesh.TextureCoordinateChannels[0].Select(uv => new Vector2(uv.X, 1f - uv.Y)).ToList();

    /// <summary>
    /// The diffuse picture a material names: one embedded in the file (<c>*0</c>, or a name the file's own textures carry) when it is
    /// stored compressed (PNG, JPEG, …), else a file beside the model. Null when there is none the view could draw.
    /// </summary>
    [LocalDiskOnly("the model was copied to this disk before Assimp read it by its path, and a picture it names is read from beside that copy")]
    private static SceneTexture? Picture(Scene scene, string? named, string modelPath)
    {
        if (string.IsNullOrWhiteSpace(named)) return null;

        if (scene.GetEmbeddedTexture(named) is { } embedded)
            return embedded is { IsCompressed: true, HasCompressedData: true } ? new SceneTexture(named, embedded.CompressedData) : null;

        var folder = Path.GetDirectoryName(modelPath) ?? string.Empty;
        foreach (var candidate in new[] { Path.Combine(folder, named), Path.Combine(folder, Path.GetFileName(named)) })
        {
            try
            {
                if (File.Exists(candidate)) return new SceneTexture(named, File.ReadAllBytes(candidate));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // A picture that cannot be read leaves the mesh in its colour; the model itself still opens.
            }
        }
        return null;
    }

    /// <summary>An Assimp material's diffuse colour, and the diffuse texture it names. The shared tinter decides the final display colour.</summary>
    private static (SceneColour? Colour, string? TexturePath, string? TextureLabel) Describe(AssimpMaterial material)
    {
        SceneColour? colour = null;
        if (material.HasColorDiffuse)
        {
            var c = material.ColorDiffuse; // RGBA 0..1; alpha ignored so a 0-alpha material isn't invisible
            colour = SceneColour.FromUnit(c.X, c.Y, c.Z);
        }
        if (!material.HasTextureDiffuse) return (colour, null, null);

        var path = material.TextureDiffuse.FilePath;
        return (colour, path, string.IsNullOrWhiteSpace(path) ? Str.Get("Model3D.Inspector.Texture") : path);
    }

    private static IReadOnlyList<string> DescribeUnsupported(Scene? scene, bool hasBones)
    {
        var list = new List<string>();
        if (scene is null) return list;
        if (scene.Animations.Count > 0) list.Add(Str.Format("Model3D.Inspector.Omission.AnimationsFormat", scene.Animations.Count));
        if (scene.Cameras.Count > 0) list.Add(Str.Format("Model3D.Inspector.Omission.CamerasFormat", scene.Cameras.Count));
        if (scene.Lights.Count > 0) list.Add(Str.Format("Model3D.Inspector.Omission.LightsFormat", scene.Lights.Count));
        if (hasBones) list.Add(Str.Get("Model3D.Inspector.Omission.SkeletalRig"));
        return list;
    }
}
