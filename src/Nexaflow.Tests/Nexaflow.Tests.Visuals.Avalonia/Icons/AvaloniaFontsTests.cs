using Avalonia.Media;
using Avalonia.Platform;
using Nexaflow.Icons;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Icons;

namespace Nexaflow.Tests.Visuals.Avalonia.Icons;

/// <summary>
/// The faces the app ships are opened the one way, by file name from the library's own assets: the Fluent icons, Bravura, which
/// scores are drawn in, and the faces maths is set in — each once, and text set in one is cut from that face, not a system font
/// standing in for it.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Icons has no node in the product tree")]
public class AvaloniaFontsTests
{
    [TestMethod]
    public void TheMusicFace_IsReadOnce_AndTextSetInItsFamilyIsCutFromIt() => AvaloniaSession.Run(() =>
    {
        var music = AvaloniaFonts.Instance.Glyphs("Bravura.otf");

        Assert.AreEqual("Bravura", music.FamilyName);
        Assert.IsTrue(music.CharacterToGlyphMap.ContainsGlyph(0xE0A4), "the black note head is not in it");
        Assert.AreSame(music, AvaloniaFonts.Instance.Glyphs("Bravura.otf"), "the face was read again");
        Assert.AreSame(music, AvaloniaFonts.Instance.Face("Bravura.otf").GlyphTypeface, "text set in the music face is cut from another");
    });

    [TestMethod]
    public void AMathsFace_IsSetInItsOwnFamily() => AvaloniaSession.Run(() =>
        StringAssert.StartsWith(AvaloniaFonts.Instance.Face("cmr10.ttf").GlyphTypeface.FamilyName, "cmr10"));

    [TestMethod]
    public void TheIconFace_IsOpenedAsEveryOtherShippedFace() => AvaloniaSession.Run(() =>
    {
        var glyphs = new Typeface(IconFonts.FluentFont).GlyphTypeface;

        Assert.AreEqual(FluentGlyphs.Family, glyphs.FamilyName, "text set in the icon face is cut from another");
        Assert.AreSame(AvaloniaFonts.Instance.Glyphs("FluentSystemIcons-Resizable.ttf"), glyphs, "the icon face was read twice");
    });

    [TestMethod]
    public void EveryFluentIcon_IsAGlyphOfTheIconFace() => AvaloniaSession.Run(() =>
    {
        var glyphs = new Typeface(IconFonts.FluentFont).GlyphTypeface;

        var missing = IconCatalog.All(IconSet.FluentRegular).Concat(IconCatalog.All(IconSet.FluentFilled))
            .Where(e => !glyphs.CharacterToGlyphMap.ContainsGlyph(char.ConvertToUtf32(e.Glyph, 0)))
            .Select(e => e.Icon.ToString())
            .ToList();
        Assert.AreEqual(0, missing.Count, string.Join(", ", missing.Take(10)));
    });

    [TestMethod]
    public void EveryShippedFile_IsAFaceThatReads() => AvaloniaSession.Run(() =>
    {
        var shelf = new Uri($"avares://{typeof(AvaloniaFonts).Assembly.GetName().Name}/Fonts/");
        var files = AssetLoader.GetAssets(shelf, null).Select(asset => asset.Segments[^1]).ToList();

        CollectionAssert.IsSubsetOf(new[] { "Bravura.otf", "cmr10.ttf", "FluentSystemIcons-Resizable.ttf" }, files);
        foreach (var file in files)
            Assert.IsGreaterThan(0, AvaloniaFonts.Instance.Glyphs(file).GlyphCount, $"{file} holds no glyphs");
    });

    [TestMethod]
    public void AFaceTheAppDoesNotShip_IsSaidToBeMissing() => AvaloniaSession.Run(() =>
        Assert.ThrowsExactly<InvalidOperationException>(() => AvaloniaFonts.Instance.Glyphs("Missing.otf")));
}
