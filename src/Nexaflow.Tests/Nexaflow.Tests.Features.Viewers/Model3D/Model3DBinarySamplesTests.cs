using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Model3D;

/// <summary>
/// Every model in the corpus's <c>model3d-binary/</c> loads through the viewer's importer as what it was written as: the tetrahedron's
/// four triangles, or the terrain's eighteen — a 4×4 grid of heights is nine squares of two.
/// </summary>
[TestClass]
[CoversNode("model3d-loaders")]
public class Model3DBinarySamplesTests
{
    [TestMethod]
    [DataRow("tetra.3ds", 4)]
    [DataRow("tetra.b3d", 4)]
    [DataRow("tetra.md2", 4)]
    [DataRow("tetra.md3", 4)]
    [DataRow("tetra.mdl", 4)]
    [DataRow("tetra.ms3d", 4)]
    [DataRow("tetra.lwo", 4)]
    [DataRow("scene.lws", 4)]
    [DataRow("tetra.iqm", 4)]
    [DataRow("tetra.pmx", 4)]
    [DataRow("terrain.ter", 18)]
    [DataRow("tetra.ifc", 4)]
    [DataRow("tetra.ifczip", 4)]
    public void ABinaryModelSample_LoadsAsWhatItHolds(string name, int triangles)
    {
        var loaded = new AssimpModelLoader().Load(TestSampleData.Path("model3d-binary", name), CategoricalPalette.Fallback);

        Assert.AreEqual(triangles, loaded.TriangleCount, $"{name}: {loaded.FormatName}");
    }
}
