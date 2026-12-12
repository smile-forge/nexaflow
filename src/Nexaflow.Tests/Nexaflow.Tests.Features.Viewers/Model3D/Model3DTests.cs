using Nexaflow.IO.Common;
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Features.Model3D.ViewModels;
using Nexaflow.Tests.Fixtures;
using SharpAssimp;

namespace Nexaflow.Tests.Features.Model3D;

/// <summary>
/// The Model3D feature loads every mesh format through Assimp and glTF through SharpGLTF into a toolkit-free scene, through the loader
/// registry, reporting triangle/vertex/material stats, and surfaces those plus view-manipulation tools to the AI.
/// </summary>
[TestClass]
public class Model3DTests
{
    /// <summary>Bytes standing for a picture: the loader carries one as the file stored it, and only the view decodes it.</summary>
    private static readonly byte[] Checker = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4];

    private static string Sample(string name) => Path.Combine(TestSampleData.Path("model3d"), name);

    [TestMethod]
    [CoversNode("model3d-loaders")]
    public void Registry_RoutesEachExtensionToALoader()
    {
        var registry = new ModelLoaderRegistry();

        Assert.IsInstanceOfType(registry.LoaderFor(Sample("tetra.stl")), typeof(AssimpModelLoader));
        Assert.IsInstanceOfType(registry.LoaderFor(Sample("tetra.obj")), typeof(AssimpModelLoader));
        Assert.IsInstanceOfType(registry.LoaderFor("part.3ds"), typeof(AssimpModelLoader));
        Assert.IsInstanceOfType(registry.LoaderFor("scan.ply"), typeof(AssimpModelLoader));
        Assert.IsInstanceOfType(registry.LoaderFor(Sample("triangle.gltf")), typeof(GltfModelLoader));
        Assert.IsInstanceOfType(registry.LoaderFor("model.glb"), typeof(GltfModelLoader));
        Assert.IsInstanceOfType(registry.LoaderFor("model.fbx"), typeof(AssimpModelLoader));
        Assert.IsInstanceOfType(registry.LoaderFor("part.3mf"), typeof(AssimpModelLoader));
        Assert.IsInstanceOfType(registry.LoaderFor("part.amf"), typeof(AssimpModelLoader));
        Assert.IsInstanceOfType(registry.LoaderFor("scene.dae"), typeof(AssimpModelLoader));
        Assert.IsNull(registry.LoaderFor("model.unknownformat"));
    }

    [TestMethod]
    [CoversNode("model3d-loaders")]
    public void AssimpLoader_RoundTripsFbxAnd3mf_WithGeometry()
    {
        // Round-trip the OBJ fixture through Assimp to each format, then load it back via the Assimp loader.
        foreach (var format in new[] { "fbx", "3mf" })
        {
            var path = Path.Combine(TestTemp.Root, $"nexaflow_test_{Guid.NewGuid():N}.{format}");
            using (var context = new AssimpContext())
            {
                var scene = context.ImportFile(Sample("tetra.obj"), PostProcessSteps.Triangulate);
                Assert.IsTrue(context.ExportFile(scene, path, format), $"Assimp exported {format} to round-trip.");
            }

            try
            {
                var loaded = new AssimpModelLoader().Load(path, CategoricalPalette.Fallback);
                Assert.AreEqual(format.ToUpperInvariant(), loaded.FormatName);
                Assert.IsTrue(loaded.TriangleCount > 0, $"{format} mesh has triangles");
                Assert.IsTrue(loaded.VertexCount > 0, $"{format} mesh has vertices");
                Assert.IsTrue(loaded.Scene.Meshes.Count > 0, $"{format} produced renderable geometry");
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }

    [TestMethod]
    [CoversNode("model3d-loaders")]
    [CoversNode("model3d-inspection")]
    public void TheMeshFormats_ReadStlAndObj_WithGeometryAndTheirFormatNamed()
    {
        var registry = new ModelLoaderRegistry();
        var palette = CategoricalPalette.Fallback;

        var stl = registry.LoaderFor(Sample("tetra.stl"))!.Load(Sample("tetra.stl"), palette);
        Assert.AreEqual("STL", stl.FormatName);
        Assert.AreEqual(4, stl.TriangleCount, "tetrahedron has four facets");
        Assert.IsTrue(stl.VertexCount > 0);

        var obj = registry.LoaderFor(Sample("tetra.obj"))!.Load(Sample("tetra.obj"), palette);
        Assert.AreEqual("OBJ", obj.FormatName);
        Assert.AreEqual(4, obj.TriangleCount);
        Assert.IsTrue(obj.VertexCount > 0);
    }

    [TestMethod]
    [CoversNode("model3d-loaders")]
    public void EveryVertex_IsLit_EvenWhereTheFileGivesItNoNormal()
    {
        // The STL fixture writes every facet normal as 0 0 0; the glTF fixture has no normals at all.
        foreach (var name in new[] { "tetra.stl", "triangle.gltf" })
        {
            var loaded = new ModelLoaderRegistry().LoaderFor(Sample(name))!.Load(Sample(name), CategoricalPalette.Fallback);
            foreach (var mesh in loaded.Scene.Meshes)
                for (var at = 0; at < mesh.Vertices.Length; at += SceneMesh.Stride)
                {
                    var normal = new Vector3(mesh.Vertices[at + 3], mesh.Vertices[at + 4], mesh.Vertices[at + 5]);
                    Assert.AreEqual(1, normal.Length(), 1e-4, $"{name}: a vertex with no normal would be drawn black");
                }
        }
    }

    [TestMethod]
    [CoversNode("model3d-loaders")]
    public void AFileThatWritesNoNormals_IsDrawnFacetByFacet()
    {
        // The STL fixture writes every facet normal as 0 0 0, so the importer welds its corners into four; drawn smooth across them, the
        // tetrahedron would look rounded. Each triangle's three corners must carry that triangle's own normal.
        var mesh = new AssimpModelLoader().Load(Sample("tetra.stl"), CategoricalPalette.Fallback).Scene.Meshes.Single();

        Vector3 Normal(uint vertex)
        {
            var at = (int)vertex * SceneMesh.Stride + SceneMesh.NormalOffset;
            return new Vector3(mesh.Vertices[at], mesh.Vertices[at + 1], mesh.Vertices[at + 2]);
        }

        for (var t = 0; t < mesh.Indices.Length; t += 3)
        {
            var (a, b, c) = (mesh.Indices[t], mesh.Indices[t + 1], mesh.Indices[t + 2]);
            Assert.AreEqual(1, Vector3.Dot(Normal(a), Normal(b)), 1e-5, "a facet's corners share its normal");
            Assert.AreEqual(1, Vector3.Dot(Normal(a), Normal(c)), 1e-5, "a facet's corners share its normal");
        }
        Assert.AreEqual(12, mesh.VertexCount, "so no corner is shared between two facets");
    }

    [TestMethod]
    [CoversNode("model3d-loaders")]
    public async Task ASmoothSurface_KeepsItsNormals_AndItsSize()
    {
        var file = new Model3DFile(Sample("torus.obj"), VirtualFileSystem.Instance, new ModelLoaderRegistry());
        await file.ReadAsync(CategoricalPalette.Fallback);
        Assert.IsNull(file.Failure, file.Failure);

        var mesh = file.Model!.Scene.Meshes.Single();
        Assert.AreEqual(32 * 16 * 2, mesh.TriangleCount, "two triangles per quad, 32 round the ring by 16 round the tube");
        Assert.AreEqual(32 * 16, mesh.VertexCount, "each corner shared by the six triangles round it, its normal with it");
        Assert.AreEqual("2.70 × 2.70 × 0.700", file.DimensionsText.Replace(',', '.'), "ring 1 and tube 0.35");

        // Smooth: the corners of one triangle face different ways, as the surface curves under it.
        var (a, b) = (Normal(mesh, mesh.Indices[0]), Normal(mesh, mesh.Indices[1]));
        Assert.IsTrue(Vector3.Dot(a, b) < 0.999f, "the file's own vertex normals are kept, not flattened to the facet's");
    }

    [TestMethod]
    [CoversNode("model3d-loaders")]
    public void ABinaryStl_IsReadWithItsFacetNormals()
    {
        var loaded = new ModelLoaderRegistry().LoaderFor(Sample("cube.stl"))!.Load(Sample("cube.stl"), CategoricalPalette.Fallback);
        var mesh = loaded.Scene.Meshes.Single();

        Assert.AreEqual("STL", loaded.FormatName);
        Assert.AreEqual(12, loaded.TriangleCount, "two triangles a side");
        Assert.AreEqual(24, mesh.VertexCount, "each side's four corners its own, carrying that side's normal");
        Assert.AreEqual(Vector3.One, loaded.Scene.Bounds.Size, "the unit cube");
        for (var t = 0; t < mesh.Indices.Length; t += 3)
        {
            var n = Normal(mesh, mesh.Indices[t]);
            Assert.AreEqual(1, Math.Abs(n.X) + Math.Abs(n.Y) + Math.Abs(n.Z), 1e-5, "each facet faces straight out along an axis");
            Assert.AreEqual(n, Normal(mesh, mesh.Indices[t + 2]), "and all its corners with it");
        }
    }

    [TestMethod]
    [CoversNode("model3d-loaders")]
    [CoversNode("model3d-textures")]
    public void AGltfScene_KeepsEachMaterial_ItsPicture_AndItsCamera()
    {
        var loaded = new GltfModelLoader().Load(Sample("scene.gltf"), CategoricalPalette.Fallback);

        CollectionAssert.AreEqual(new[] { "Painted", "Plain" }, loaded.Materials.Select(m => m.Name).ToArray());
        Assert.AreEqual("checker", loaded.Materials[0].Texture, "the inspector names the picture");
        Assert.AreEqual(SceneColour.FromLinear(0.1f, 0.3f, 0.8f), loaded.Materials[1].DiffuseColor, "and gives the plain one its colour");

        var painted = loaded.Scene.Meshes.Single(m => m.Texture is not null);
        var plain = loaded.Scene.Meshes.Single(m => m.Texture is null);
        Assert.AreEqual(new SceneColour(0xFF, 0xFF, 0xFF), painted.Colour, "a picture with no factor is drawn as it is");
        Assert.AreEqual(loaded.Materials[1].DiffuseColor, plain.Colour);
        CollectionAssert.AreEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, painted.Texture!.Encoded.Slice(0, 4).ToArray(), "the PNG itself, for the view to decode");

        var corner = Enumerable.Range(0, painted.VertexCount).Single(i => painted.Vertices[i * SceneMesh.Stride] == 0 && painted.Vertices[(i * SceneMesh.Stride) + 1] == 0);
        Assert.AreEqual(new Vector2(0, 1), new Vector2(painted.Vertices[(corner * SceneMesh.Stride) + 6], painted.Vertices[(corner * SceneMesh.Stride) + 7]),
                        "the quad's origin corner samples the picture's bottom-left, as the file says");

        Assert.IsNotNull(loaded.InitialView, "the file's camera is where it opens");
        Assert.AreEqual(new Vector3(1.25f, -4f, 0.5f), loaded.InitialView!.Position);
        Assert.IsTrue(Vector3.Dot(loaded.InitialView.LookDirection, Vector3.UnitY) > 0.9999f, "looking along +Y");
        Assert.IsTrue(Vector3.Dot(loaded.InitialView.UpDirection, Vector3.UnitZ) > 0.9999f, "standing on Z");
        Assert.AreEqual(1, loaded.UnsupportedElements.Count, "the camera it opens from is not listed as left out; the picture's PBR is");
        StringAssert.Contains(loaded.UnsupportedElements[0], "1 texture image");
    }

    [TestMethod]
    [CoversNode("model3d-inspection")]
    public void AGltfWithALightAndAnAnimation_DrawsItsMesh_AndNamesBothAsNotRendered()
    {
        var loaded = new GltfModelLoader().Load(Sample("lit.gltf"), CategoricalPalette.Fallback);

        Assert.AreEqual(1, loaded.Scene.Meshes.Count, "the triangle is drawn");
        CollectionAssert.AreEqual(new[] { "1 animation(s)", "1 punctual light(s)" }, loaded.UnsupportedElements.ToArray());
    }

    private static Vector3 Normal(SceneMesh mesh, uint vertex)
    {
        var at = ((int)vertex * SceneMesh.Stride) + SceneMesh.NormalOffset;
        return new Vector3(mesh.Vertices[at], mesh.Vertices[at + 1], mesh.Vertices[at + 2]);
    }

    [TestMethod]
    [CoversNode("model3d-loaders")]
    public void GltfLoader_ReadsEmbeddedTriangle_AndItsMaterial()
    {
        var loaded = new GltfModelLoader().Load(Sample("triangle.gltf"), CategoricalPalette.Fallback);

        Assert.AreEqual("glTF", loaded.FormatName);
        Assert.AreEqual(1, loaded.TriangleCount);
        Assert.AreEqual(3, loaded.VertexCount);

        Assert.AreEqual(1, loaded.Materials.Count);
        Assert.AreEqual("Red", loaded.Materials[0].Name);
        Assert.IsNotNull(loaded.Materials[0].DiffuseColor, "base colour parsed from the glTF material");
        Assert.AreEqual(loaded.Materials[0].DiffuseColor, loaded.Scene.Meshes.Single().Colour, "and the mesh is drawn in it");
    }

    [TestMethod]
    [CoversNode("model3d-textures")]
    public void AnObjsMap_IsCarriedToItsMesh_WithItsCoordinates()
    {
        var folder = TestTemp.CreateSubdirectory("model3d-texture").FullName;
        File.WriteAllBytes(Path.Combine(folder, "checker.png"), Checker);
        File.WriteAllText(Path.Combine(folder, "quad.mtl"), "newmtl painted\nKd 0.5 0.5 0.5\nmap_Kd checker.png\n");
        File.WriteAllText(Path.Combine(folder, "quad.obj"),
            "mtllib quad.mtl\nv 0 0 0\nv 1 0 0\nv 1 1 0\nv 0 1 0\nvt 0 0\nvt 1 0\nvt 1 1\nvt 0 1\nusemtl painted\nf 1/1 2/2 3/3\nf 1/1 3/3 4/4\n");

        var loaded = new AssimpModelLoader().Load(Path.Combine(folder, "quad.obj"), CategoricalPalette.Fallback);

        var mesh = loaded.Scene.Meshes.Single();
        Assert.IsNotNull(mesh.Texture, "the picture the .mtl names is read from beside the model");
        CollectionAssert.AreEqual(Checker, mesh.Texture!.Encoded.ToArray(), "as the file stored it, for the view to decode");
        Assert.AreEqual(new SceneColour(0xFF, 0xFF, 0xFF), mesh.Colour, "and drawn as it is, as OBJ means");
        Assert.AreEqual("checker.png", loaded.Materials.Single().Texture, "the inspector names it");

        var vs = Enumerable.Range(0, mesh.VertexCount).Select(i => mesh.Vertices[(i * SceneMesh.Stride) + SceneMesh.TexCoordOffset + 1]).ToList();
        CollectionAssert.AreEquivalent(new[] { 0f, 1f }, vs.Distinct().ToList(), "every corner keeps where it samples the picture");
    }

    [TestMethod]
    [CoversNode("model3d-tinting")]
    public void Tinting_SeparatesMaterialsThatShareAColour()
    {
        var palette = CategoricalPalette.Fallback;
        var grey = new SceneColour(0x80, 0x80, 0x80);

        // Two materials the file left the same grey (no textures) → both tinted, and to different colours.
        var tinted = CategoricalTinting.Resolve(new (SceneColour?, bool)[] { (grey, false), (grey, false) }, palette);
        Assert.IsNotNull(tinted[0]);
        Assert.IsNotNull(tinted[1]);
        Assert.AreNotEqual(tinted[0], tinted[1], "indistinct materials are tinted distinctly");

        // Materials that already carry distinct colours are left untouched.
        var red = new SceneColour(0xC0, 0x10, 0x10);
        var blue = new SceneColour(0x10, 0x10, 0xC0);
        var kept = CategoricalTinting.Resolve(new (SceneColour?, bool)[] { (red, false), (blue, false) }, palette);
        Assert.AreEqual(red, kept[0]);
        Assert.AreEqual(blue, kept[1]);
    }

    [TestMethod]
    [CoversNode("model3d-wireframe")]
    public void TheWireframe_DrawsEachEdgeOnce()
    {
        // A square of two triangles that share a diagonal, all four corners shared: five edges, not six.
        var builder = new MeshBuilder();
        MeshVertex At(float x, float y) => new(new Vector3(x, y, 0), Vector3.UnitZ, Vector2.Zero);
        var (a, b, c, d) = (At(0, 0), At(1, 0), At(1, 1), At(0, 1));
        builder.AddTriangle(a, b, c);
        builder.AddTriangle(a, c, d);
        var mesh = builder.Build(SceneColour.Untinted, null);

        Assert.AreEqual(4, mesh.VertexCount, "corners alike in place, normal and texture coordinate are one vertex");
        Assert.AreEqual(5 * 2, mesh.Edges.Length, "the shared diagonal is drawn once");
    }

    [TestMethod]
    [CoversNode("model3d-stats-size")]
    public async Task TheModelsSize_IsGivenAlongEachAxis()
    {
        var file = new Model3DFile(Sample("tetra.stl"), VirtualFileSystem.Instance, new ModelLoaderRegistry());
        await file.ReadAsync(CategoricalPalette.Fallback);

        Assert.IsNull(file.Failure, file.Failure);
        Assert.AreEqual("1.00 × 1.00 × 1.00", file.DimensionsText.Replace(',', '.'), "a unit tetrahedron is one unit along each axis");
        StringAssert.Contains(file.Describe(wireframe: false), "Size (X × Y × Z, model units): ", "the assistant is told it too");
    }

    [TestMethod]
    [CoversNode("model3d-ai-act")]
    public async Task ViewModel_LoadsModel_ExposesContextAndTools()
    {
        var vm = new Model3DViewModel(Sample("tetra.stl"), VirtualFileSystem.Instance, new ModelLoaderRegistry());
        Assert.IsFalse(vm.IsContextReady, "context is gated until the model has loaded");

        await vm.LoadAsync();

        Assert.IsTrue(vm.IsLoaded);
        Assert.IsTrue(vm.IsContextReady);
        Assert.IsFalse(vm.HasError, vm.ErrorMessage);
        Assert.AreEqual(4, vm.TriangleCount);
        Assert.IsNotNull(vm.Scene, "the scene is handed to the stage");
        StringAssert.Contains(vm.GetContext(), "triangles");

        var toolNames = vm.GetClientTools().Select(t => t.Name).ToList();
        CollectionAssert.IsSubsetOf(
            new[] { "capture_viewport_image", "orbit_model", "roll_model", "zoom_model", "pan_model", "reset_view", "set_render_mode", "get_model_info" },
            toolNames);
    }
}
