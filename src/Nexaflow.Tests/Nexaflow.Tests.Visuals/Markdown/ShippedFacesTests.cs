using System;
using System.Linq;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// The faces the app ships are opened the one way, by file name from the app's own fonts: Bravura, which scores are drawn in, as
/// the faces maths is set in — each once, and text set in one is cut from that face, not a system font standing in for it.
/// </summary>
[TestClass]
[TestCategory("UI")]
public class ShippedFacesTests
{
    [TestMethod]
    [CoversNode("score-renderer")]
    public void TheMusicFace_IsOpenedAsTheMathsFacesAre_AndItsGlyphsAreItsOwn() => UiThread.Run(() =>
    {
        var music = (WpfFace)WpfHandles.Medium.Font("Bravura.otf");

        Assert.IsNotNull(music.Glyphs, "text set in the music face found no face");
        Assert.AreEqual("Bravura", music.Glyphs.FamilyNames.Values.First(), "text set in the music face is cut from another");
        Assert.IsTrue(music.Glyphs.CharacterToGlyphMap.ContainsKey(0xE0A4), "the black note head is not in it");
        Assert.AreSame(music, WpfHandles.Medium.Font("Bravura.otf"), "the face was opened again");
    });

    [TestMethod]
    [CoversNode("maths-typesetting")]
    public void AMathsFace_IsSetInItsOwnFamily() => UiThread.Run(() =>
    {
        var maths = (WpfFace)WpfHandles.Medium.Font("cmr10.ttf");

        Assert.IsNotNull(maths.Glyphs, "text set in the maths face found no face");
        StringAssert.StartsWith(maths.Glyphs.FamilyNames.Values.First(), "cmr10");
    });

    [TestMethod]
    public void AFaceTheAppDoesNotShip_IsSaidToBeMissing() => UiThread.Run(() =>
        Assert.ThrowsExactly<InvalidOperationException>(() => WpfHandles.Medium.Font("Missing.otf")));
}
