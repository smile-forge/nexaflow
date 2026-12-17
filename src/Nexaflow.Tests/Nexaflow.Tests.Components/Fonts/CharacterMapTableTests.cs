using Nexaflow.Fonts;
using Nexaflow.Tests.Fixtures;
using static Nexaflow.Tests.Components.Fonts.FontTableWriter;

namespace Nexaflow.Tests.Components.Fonts;

/// <summary>
/// A face's character map (<see cref="CharacterMapTable"/>): a character's glyph found in the Unicode subtable — the full repertoire's
/// before the basic plane's, by delta or through the glyph array — and every character the face draws listed from its widest subtable,
/// whichever format that is.
/// </summary>
[TestClass]
[CoversNode("fonts-library")]
public class CharacterMapTableTests
{
    private static readonly byte[] BasicPlane = Format4((0x41, 0x43, 1 - 0x41, null), (0x61, 0x63, 0, [10, 0, 12]));

    [TestMethod]
    public void AGlyph_IsFoundInTheBasicPlane_ByDeltaOrThroughTheGlyphArray()
    {
        var map = CharacterMapTable.Read(CharacterMap((3, 1, BasicPlane)));

        Assert.AreEqual(1, map.Glyph('A'));
        Assert.AreEqual(3, map.Glyph('C'));
        Assert.AreEqual(10, map.Glyph('a'));
        Assert.AreEqual(0, map.Glyph('b'), "a character the glyph array leaves out");
        Assert.AreEqual(12, map.Glyph('c'));
        Assert.AreEqual(0, map.Glyph('Z'));
        Assert.AreEqual(0, map.Glyph(0x1F600), "a character past the basic plane");
    }

    [TestMethod]
    public void TheFullRepertoire_IsReadBeforeTheBasicPlane()
    {
        var map = CharacterMapTable.Read(CharacterMap((3, 1, BasicPlane), (3, 10, Format12((0x41, 0x42, 20), (0x1F600, 0x1F601, 30)))));

        Assert.AreEqual(20, map.Glyph('A'));
        Assert.AreEqual(31, map.Glyph(0x1F601));
        Assert.AreEqual(0, map.Glyph('a'), "the full repertoire's subtable is the one read");
    }

    [TestMethod]
    public void AMapWithoutAUnicodeSubtable_MapsNothing()
    {
        Assert.AreEqual(0, CharacterMapTable.Read(CharacterMap((1, 0, Format6(0x41, 5, 6)))).Glyph('A'));
        Assert.AreEqual(0, CharacterMapTable.Read(ReadOnlyMemory<byte>.Empty).Glyph('A'));
    }

    [TestMethod]
    public void EveryCharacterDrawn_IsListed_FromTheWidestSubtable()
    {
        CollectionAssert.AreEqual(new[] { 0x41, 0x42, 0x43, 0x61, 0x63 }, CharacterMapTable.CodePoints(CharacterMap((3, 1, BasicPlane))).ToArray());
        CollectionAssert.AreEqual(new[] { 0x41, 0x42, 0x1F600, 0x1F601 },
            CharacterMapTable.CodePoints(CharacterMap((3, 1, BasicPlane), (3, 10, Format12((0x41, 0x42, 20), (0x1F600, 0x1F601, 30))))).ToArray());
        CollectionAssert.AreEqual(new[] { 0x41, 0x43 }, CharacterMapTable.CodePoints(CharacterMap((1, 0, Format6(0x41, 5, 0, 6)))).ToArray());
        CollectionAssert.AreEqual(new[] { 0x20, 0x7E },
            CharacterMapTable.CodePoints(CharacterMap((1, 0, Format0(new Dictionary<int, byte> { [0x20] = 1, [0x7E] = 2 })))).ToArray());
    }

    [TestMethod]
    public void ASymbolFont_IsToldByItsEncoding()
    {
        Assert.IsTrue(CharacterMapTable.HasSymbolEncoding(CharacterMap((3, 0, Format4((0xF041, 0xF042, 1 - 0xF041, null))))));
        Assert.IsFalse(CharacterMapTable.HasSymbolEncoding(CharacterMap((3, 1, BasicPlane))));
    }
}
