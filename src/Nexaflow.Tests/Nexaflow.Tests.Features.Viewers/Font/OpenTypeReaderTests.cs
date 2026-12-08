using System.Buffers.Binary;
using System.IO;
using Nexaflow.Features.Font.Models;
using Nexaflow.Tests.Fixtures;
using SkiaSharp;

namespace Nexaflow.Tests.Features.Font;

/// <summary>
/// What the Font viewer reads from a font file, with no UI toolkit: a face's names, style and metrics straight from its own OpenType
/// tables; its character map; one face of a collection made a font of its own; the installed families and their faces from the
/// system's font manager; and the specimen picture the assistant is shown, drawn from a face's own bytes.
/// </summary>
[TestClass]
[CoversNode("font-decode")]
public class OpenTypeReaderTests
{
    /// <summary>The family the generated sample font is named (the fixtures' MinimalFont).</summary>
    private const string FixtureFamily = "Nexaflow Test";

    private static byte[] FixtureBytes() => File.ReadAllBytes(TestSampleData.Files("font").Single(p => p.EndsWith(".ttf")));

    private static FontFace Fixture() => OpenTypeReader.ReadFaces(FixtureBytes(), "fixture.ttf").Single();

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-decode-pipeline")]
    public void AFace_SaysWhatItsTablesDeclare()
    {
        var face = Fixture();

        Assert.AreEqual(FixtureFamily, face.FamilyName);
        Assert.AreEqual("Regular", face.FaceName);
        Assert.AreEqual(FixtureFamily + " Regular", face.FullName);
        Assert.AreEqual(400, face.Weight);
        Assert.AreEqual(5, face.WidthClass);
        Assert.AreEqual(FontSlant.Upright, face.Slant);
        Assert.IsTrue(face.IsRegular);
        Assert.IsFalse(face.IsCff, "glyf outlines are TrueType");
        Assert.IsFalse(face.IsSymbol);
        Assert.AreEqual(63, face.GlyphCount);
        Assert.AreEqual(1024, face.UnitsPerEm);
        Assert.AreEqual(700 / 1024.0, face.CapHeight!.Value, 1e-9, "cap height from OS/2, in ems");
        Assert.AreEqual(500 / 1024.0, face.XHeight!.Value, 1e-9);
        Assert.AreEqual(800 / 1024.0, face.Baseline, 1e-9, "Windows' ascent, as the font does not ask for its typographic one");
        Assert.AreEqual(1000 / 1024.0, face.Height, 1e-9);
        Assert.AreEqual(-100 / 1024.0, face.UnderlinePosition, 1e-9, "post's underline, below the baseline");
        Assert.AreEqual(300 / 1024.0, face.StrikethroughPosition, 1e-9);
        Assert.AreEqual("1.0", face.Version, "the head table's revision when the font names no version");
        Assert.AreEqual("fixture.ttf", face.FilePath);
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-glyphmap")]
    public void TheCharacterMap_ListsEveryMappedCharacter_InOrder()
    {
        var expected = Enumerable.Range('0', 10).Concat(Enumerable.Range('A', 26)).Concat(Enumerable.Range('a', 26)).ToArray();

        CollectionAssert.AreEqual(expected, Fixture().CodePoints.ToArray());
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void BytesThatAreNoFont_AreRefused_WithAReason()
    {
        Assert.ThrowsExactly<InvalidDataException>(() => OpenTypeReader.ReadFaces("not a font at all, just text"u8.ToArray()));
        Assert.ThrowsExactly<InvalidDataException>(() => OpenTypeReader.ReadFaces([0, 1]));
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-decode-pipeline")]
    public void AFaceOfACollection_BecomesAFontOfItsOwn()
    {
        var collection = AsCollection(FixtureBytes());

        var face = OpenTypeReader.ReadFaces(collection, "fixture.ttc").Single();
        Assert.IsTrue(face.IsInCollection);
        Assert.AreEqual(FixtureFamily, face.FamilyName, "a collection's face reads its tables where the collection keeps them");

        var alone = OpenTypeReader.ReadFaces(face.ToSfnt()).Single();
        Assert.IsFalse(alone.IsInCollection);
        Assert.AreEqual(face.FullName, alone.FullName, "the face, laid out alone, is the same face");
        CollectionAssert.AreEqual(face.CodePoints.ToArray(), alone.CodePoints.ToArray());

        using var data = SKData.CreateCopy(face.ToSfnt());
        using var typeface = SKTypeface.FromData(data);
        Assert.IsNotNull(typeface, "a renderer loads it");
        Assert.AreEqual(FixtureFamily, typeface.FamilyName);
    }

    [TestMethod]
    [TestCategory("Unit")]
    public void AWindowsCollection_ListsEachFaceUnderItsOwnFamily()
    {
        var cambria = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Fonts), "cambria.ttc");
        if (!File.Exists(cambria)) { Assert.Inconclusive("cambria.ttc is not installed here."); return; }

        var families = OpenTypeReader.ReadFaces(File.ReadAllBytes(cambria)).Select(f => f.FamilyName).ToList();
        CollectionAssert.Contains(families, "Cambria");
        CollectionAssert.Contains(families, "Cambria Math");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-picker")]
    public async Task TheInstalledFamilies_AreTheSystemsList_AndAFamilysFacesAreReadFromTheFontStore()
    {
        var installed = new InstalledFonts();
        var families = await installed.FamilyNamesAsync();

        CollectionAssert.Contains(families.ToArray(), "Segoe UI");
        Assert.IsFalse(families.Any(f => f.StartsWith('@')), "the vertical CJK variants are not families of their own");
        CollectionAssert.AreEqual(families.Order(StringComparer.OrdinalIgnoreCase).ToArray(), families.ToArray(), "sorted to be looked through");

        var faces = installed.ReadFaces("Segoe UI");
        Assert.IsTrue(faces.Any(f => f.IsRegular));
        Assert.IsTrue(faces.Any(f => f.Weight == 700 && f.Slant == FontSlant.Upright), "the bold face is offered");
        Assert.IsTrue(faces.Any(f => f.Slant == FontSlant.Italic), "and the italic");
        Assert.IsTrue(faces.All(f => f.FilePath is { } path && File.Exists(path)), "each face names its file in the font store");
        Assert.AreEqual(faces.Count, faces.Select(f => (f.FullName, f.Weight, f.Slant, f.WidthClass)).Distinct().Count(), "no face is listed twice");
    }

    [TestMethod]
    [TestCategory("Unit")]
    [CoversNode("font-ai-act-render-font-preview")]
    public void TheSpecimenPicture_IsAPngOfTheTextInTheFace_WrappedToItsWidth()
    {
        var face = Fixture();

        var png = FontSpecimen.RenderPng(face, face, "ABC abc 012", 48, "ABCDEFG", 12);

        using var picture = SKBitmap.Decode(png);
        Assert.IsNotNull(picture, "a PNG");
        Assert.IsTrue(picture.Width > 100 && picture.Height > 48);
        Assert.IsTrue(InkedPixels(picture) > 500, "the squares the fixture draws every letter as are on it");

        var longLine = string.Join(' ', Enumerable.Repeat("ABCDEFGHIJ", 40));
        using var wrapped = SKBitmap.Decode(FontSpecimen.RenderPng(face, face, longLine, 48, "ABC", 12));
        Assert.IsTrue(wrapped.Width <= 1200 + 2 * 20 + 1, "a long text wraps rather than widening the picture");
        Assert.IsTrue(wrapped.Height > picture.Height * 2, "onto several lines");
    }

    private static int InkedPixels(SKBitmap picture)
    {
        var inked = 0;
        for (var y = 0; y < picture.Height; y++)
            for (var x = 0; x < picture.Width; x++)
                if (picture.GetPixel(x, y).Red < 128) inked++;
        return inked;
    }

    /// <summary>The font as the only face of a TrueType collection: a 16-byte collection header in front, every table offset moved by it.</summary>
    private static byte[] AsCollection(byte[] ttf)
    {
        const int header = 16;
        var ttc = new byte[header + ttf.Length];
        "ttcf"u8.CopyTo(ttc);
        BinaryPrimitives.WriteUInt32BigEndian(ttc.AsSpan(4), 0x00010000);
        BinaryPrimitives.WriteUInt32BigEndian(ttc.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt32BigEndian(ttc.AsSpan(12), header);
        ttf.CopyTo(ttc, header);

        int tables = BinaryPrimitives.ReadUInt16BigEndian(ttc.AsSpan(header + 4));
        for (var i = 0; i < tables; i++)
        {
            var at = ttc.AsSpan(header + 12 + i * 16 + 8);
            BinaryPrimitives.WriteUInt32BigEndian(at, BinaryPrimitives.ReadUInt32BigEndian(at) + header);
        }
        return ttc;
    }
}
