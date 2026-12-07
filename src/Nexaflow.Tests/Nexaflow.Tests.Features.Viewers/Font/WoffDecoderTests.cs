using System.IO;
using System.Linq;
using Nexaflow.Features.Font.Decoding;
using Nexaflow.Features.Font.Models;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Font;

/// <summary>
/// Verifies the WOFF → sfnt decode path: decoding the generated WOFF fixture must yield the very font it
/// wraps — the same family, glyphs and characters as the TTF it was made from. This is the decode
/// step the Font viewer runs when opening a <c>.woff</c> file.
/// </summary>
[TestClass]
[CoversNode("font")]
public class WoffDecoderTests
{
    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-decode")]
    public void Decode_WoffFixture_ProducesLoadableSfnt()
    {
        var woffPath = TestSampleData.Files("font").Single(p => p.EndsWith(".woff"));

        byte[] sfnt;
        using (var fs = File.OpenRead(woffPath))
            sfnt = new WoffDecoder().DecodeToSfnt(fs);

        Assert.IsTrue(sfnt.Length > 0, "decoder produced no bytes.");
        // sfnt version 0x00010000 (TrueType) round-tripped from the WOFF 'flavor'.
        Assert.AreEqual(0x00010000u,
            (uint)(sfnt[0] << 24 | sfnt[1] << 16 | sfnt[2] << 8 | sfnt[3]),
            "decoded sfnt has an unexpected version.");

        // Read exactly as the viewer reads it, and compared with the font the WOFF was made from.
        var decoded = OpenTypeReader.ReadFaces(sfnt).Single();
        var original = OpenTypeReader.ReadFaces(File.ReadAllBytes(TestSampleData.Files("font").Single(p => p.EndsWith(".ttf")))).Single();
        Assert.AreEqual(original.FamilyName, decoded.FamilyName, "decoded WOFF family name did not round-trip.");
        Assert.AreEqual(original.GlyphCount, decoded.GlyphCount, "decoded WOFF lost glyphs.");
        CollectionAssert.AreEqual(original.CodePoints.ToArray(), decoded.CodePoints.ToArray(), "decoded WOFF maps other characters.");
    }
}
