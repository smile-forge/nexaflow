using System;
using System.Linq;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Icons;
using Nexaflow.Visuals.Avalonia.Text.Painting;

namespace Nexaflow.Tests.Visuals.Markdown;

/// <summary>
/// The faces the app ships are opened the one way, by file name from the app's own fonts: the Fluent icons, Bravura, which scores
/// are drawn in, and the faces maths is set in — each once, and text set in one is cut from that face, not a system font standing
/// in for it.
/// </summary>
[TestClass]
[TestCategory("UI")]
public class ShippedFacesTests
{
    [TestMethod]
    [CoversNode("score-renderer")]
    public void TheMusicFace_IsOpenedAsTheMathsFacesAre_AndItsGlyphsAreItsOwn() => UiThread.Run(() =>
    {
        var music = (AvaloniaFace)AvaloniaHandles.Medium.Font("Bravura.otf");

        Assert.IsNotNull(music.Glyphs, "text set in the music face found no face");
        Assert.AreEqual("Bravura", music.Glyphs.FamilyNames.Values.First(), "text set in the music face is cut from another");
        Assert.IsTrue(music.Glyphs.CharacterToGlyphMap.TryGetGlyph(0xE0A4, out _), "the black note head is not in it");
        Assert.AreSame(music, AvaloniaHandles.Medium.Font("Bravura.otf"), "the face was opened again");
    });

    [TestMethod]
    [CoversNode("maths-typesetting")]
    public void AMathsFace_IsSetInItsOwnFamily() => UiThread.Run(() =>
    {
        var maths = (AvaloniaFace)AvaloniaHandles.Medium.Font("cmr10.ttf");

        Assert.IsNotNull(maths.Glyphs, "text set in the maths face found no face");
        StringAssert.StartsWith(maths.Glyphs.FamilyNames.Values.First(), "cmr10");
    });

    [TestMethod]
    public void TheIconFace_IsOpenedAsEveryOtherShippedFace() => UiThread.Run(() =>
    {
        Assert.IsTrue(Avalonia.Media.FontManager.Current.TryGetGlyphTypeface(new Avalonia.Media.Typeface(IconFonts.FluentFont), out var glyphs),
                      "text set in the icon face found no face");
        Assert.AreEqual(Nexaflow.Icons.FluentGlyphs.Family, glyphs.FamilyNames.Values.First(), "text set in the icon face is cut from another");
    });

    [TestMethod]
    public void AFaceTheAppDoesNotShip_IsSaidToBeMissing() => UiThread.Run(() =>
        Assert.ThrowsExactly<InvalidOperationException>(() => AvaloniaHandles.Medium.Font("Missing.otf")));
}
