using System.IO;
using System.Linq;
using Nexaflow.Features.Font.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Fixtures;

/// <summary>
/// Verifies the generated font fixtures are real, loadable fonts — so the font viewer's manual testing
/// (and the UI <see cref="SampleFileViewerTests"/>) always has an openable font. Unit-category: reads
/// the font's own tables as the viewer does, no window required.
/// </summary>
[TestClass]
[NoCoverage("sample-file corpus")]
public class FontSamplesTests
{
    [TestMethod]
    [TestCategory("Unit")]
    public void TtfSample_LoadsAsAValidFont()
    {
        var path = TestSampleData.Files("font").Single(p => p.EndsWith(".ttf"));
        Assert.IsTrue(File.Exists(path), $"ttf sample not generated: {path}");

        var face = OpenTypeReader.ReadFaces(File.ReadAllBytes(path), path).Single();
        Assert.IsTrue(face.GlyphCount > 0, "generated TTF reported zero glyphs.");
        Assert.IsTrue(face.CodePoints.Count > 0, "generated TTF maps no characters.");
        StringAssert.Contains(face.FamilyName, "Nexaflow", "generated TTF family name did not round-trip.");
    }
}
