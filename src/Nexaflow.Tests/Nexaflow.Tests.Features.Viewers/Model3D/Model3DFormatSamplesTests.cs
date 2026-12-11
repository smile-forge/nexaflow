using System.IO;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Model3D;

/// <summary>
/// Every model in the corpus's <c>model3d-formats/</c> loads through the loader the viewer picks for it — the glTF loader where it
/// claims the file, Assimp otherwise, as they are registered — and is the tetrahedron it was written as: four triangles. A file the
/// sweep opens without the viewer crashing proves little if what it drew was an empty scene.
/// </summary>
[TestClass]
[CoversNode("model3d-loaders")]
public class Model3DFormatSamplesTests
{
    [TestMethod]
    [DataRow("tetra.off")]
    [DataRow("tetra.ply")]
    [DataRow("tetra.x")]
    [DataRow("tetra.nff")]
    [DataRow("tetra.enff")]
    [DataRow("tetra.ac")]
    [DataRow("tetra.ac3d")]
    [DataRow("tetra.acc")]
    [DataRow("tetra.ase")]
    [DataRow("tetra.smd")]
    [DataRow("tetra.dxf")]
    [DataRow("tetra.dae")]
    [DataRow("tetra.amf")]
    [DataRow("tetra.x3d")]
    [DataRow("tetra.xgl")]
    [DataRow("tetra.zgl")]
    [DataRow("scene.irr")]
    [DataRow("tetra.irrmesh")]
    [DataRow("tetra.ogex")]
    [DataRow("tetra.md5mesh")]
    [DataRow("tetra.cob")]
    [DataRow("tetra.fbx")]
    [DataRow("tetra.3mf")]
    [DataRow("tetra.zae")]
    [DataRow("tetra.glb")]
    [DataRow("avatar.vrm")]
    public void AModelSample_LoadsAsTheTetrahedronItHolds(string name)
    {
        var path = TestSampleData.Path("model3d-formats", name);
        IModelLoader loader = new GltfModelLoader() is { } gltf && gltf.CanLoad(path) ? gltf : new AssimpModelLoader();

        var loaded = loader.Load(path, CategoricalPalette.Fallback);

        Assert.AreEqual(4, loaded.TriangleCount, $"{name}: {loaded.FormatName}");
    }
}
