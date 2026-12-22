using System.Globalization;
using Avalonia.Media;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using SkiaSharp;

namespace Nexaflow.Tests.Visuals.Avalonia.Text.Painting;

/// <summary>
/// How the Avalonia medium sets words: the face a character is set in, how tall a line stands and where its letters sit, where a run
/// breaks, how a line is aligned and a word cut short, and how far glyphs' ink reaches — each where Avalonia's own type engine would
/// otherwise answer differently, or differently from one document to the next.
/// </summary>
[TestClass]
[NoCoverage("Nexaflow.Visuals.Avalonia.Text has no node in the product tree")]
public class TextSettingTests
{
    private const double Near = 0.01;

    private static ILayoutMedium Medium => AvaloniaMedium.OnThisThread;

    private static IShapedText Set(string text, string family = "Segoe UI", double size = 13.5) =>
        Medium.Shape(text, Medium.Face(family), size, Medium.Ink(LayoutColor.Of(0, 0, 0)));

    [TestMethod]
    public void ACharacterTheFaceLacks_IsSetInTheFaceTheSystemFallsBackTo() => AvaloniaSession.Run(() =>
    {
        var asked = new Typeface("Segoe UI");
        var system = SKFontManager.Default.MatchCharacter("Segoe UI", 400, 5, SKFontStyleSlant.Upright, [], 0x2615);

        Assert.IsNotNull(system, "the system falls back to no face for a cup of tea");
        Assert.AreEqual(system.FamilyName, FaceFallback.Of(asked).For(0x2615, CultureInfo.InvariantCulture).FontFamily.Name);
        Assert.AreEqual(asked, FaceFallback.Of(asked).For('a', CultureInfo.InvariantCulture), "a letter the face has is set in it");
    });

    /// <summary>Segoe UI holds the arrow at its regular weight and not at a heading's: the system names the family, and the weight that has it
    /// is the one it is set in.</summary>
    [TestMethod]
    [DataRow(600, false)]
    [DataRow(700, false)]
    [DataRow(700, true)]
    public void ACharacterOnlyAnotherWeightOfAFamilyHas_IsSetInThatWeight(int weight, bool italic) => AvaloniaSession.Run(() =>
    {
        const int arrow = 0x2197;
        var asked = new Typeface("Segoe UI", italic ? FontStyle.Italic : FontStyle.Normal, (FontWeight)weight);

        Assert.IsFalse(asked.GlyphTypeface.CharacterToGlyphMap.ContainsGlyph(arrow), "the face has the arrow after all");
        Assert.IsTrue(FaceFallback.Of(asked).For(arrow, CultureInfo.InvariantCulture).GlyphTypeface.CharacterToGlyphMap.ContainsGlyph(arrow), "it is drawn as a box");
    });

    [TestMethod]
    public void TheSameWords_AreSetTheSameWidth_WhateverWasSetBeforeThem() => AvaloniaSession.Run(() =>
    {
        var before = Set("piñata ☕ ✓").Width;

        // Faces that hold those characters themselves, opened by setting words in them: Avalonia's own fallback answers from faces
        // it has open, so the run would come out in whichever of these was opened first.
        foreach (var family in new[] { "Segoe UI Symbol", "Segoe UI Emoji", "Cambria Math", "Segoe UI Historic" })
            _ = Set("☕ ✓ ∑", family).Width;

        Assert.AreEqual(before, Set("piñata ☕ ✓").Width, 1e-9);
    });

    [TestMethod]
    public void AFaceNamingSeveralFamilies_SetsWhatTheFirstLacksInTheNext() => AvaloniaSession.Run(() =>
    {
        var listed = new Typeface("Consolas, Segoe UI Symbol");

        Assert.IsFalse(new Typeface("Consolas").GlyphTypeface.CharacterToGlyphMap.ContainsGlyph(0x2615), "Consolas has the character after all");
        Assert.AreEqual("Segoe UI Symbol", FaceFallback.Of(listed).For(0x2615, CultureInfo.InvariantCulture).FontFamily.Name);
    });

    [TestMethod]
    [DataRow("Segoe UI", 26.602, 21.582, DisplayName = "the Windows ascent and descent")]
    [DataRow("Cambria Math", 23.447, 17.280, DisplayName = "typographic metrics where the face asks for them")]
    [DataRow("Cascadia Code", 23.242, 18.555, DisplayName = "typographic metrics with no line gap")]
    [DataRow("Gabriola", 33.999, 20.671, DisplayName = "a line gap shared above and below")]
    [DataRow("Yu Gothic", 32.041, 22.847, DisplayName = "the horizontal header's gap past the Windows metrics")]
    public void ALine_StandsAsDirectWriteStandsIt(string family, double height, double baseline) => AvaloniaSession.Run(() =>
    {
        var line = Set("Hxg", family, 20);

        Assert.AreEqual(height, line.Height, Near, "how tall the line is");
        Assert.AreEqual(baseline, line.Baseline, Near, "where its letters sit");
    });

    [TestMethod]
    public void SpacesAfterALinesLastWord_HangPastItsRoom() => AvaloniaSession.Run(() =>
    {
        var row = Set(" description: string ", "Consolas", 12.15);
        var alone = row.Height;

        row.Bound(row.Width, LayoutAlign.Left);

        Assert.AreEqual(alone, row.Height, Near, "words fitting their room are set on one line, the space after them past its edge");
        Assert.AreEqual(1, Lines(row));
    });

    [TestMethod]
    public void AWordThatDoesNotFit_GoesToTheNextLineWhole() => AvaloniaSession.Run(() =>
    {
        var row = Set(" description: string ", "Consolas", 12.15);
        row.Bound(100, LayoutAlign.Left);

        Assert.AreEqual(2, Lines(row));
        Assert.AreEqual(row.LetterAt(14).Top, row.LetterAt(19).Top, "the word is not broken");
        Assert.AreNotEqual(row.LetterAt(1).Top, row.LetterAt(14).Top, "the word starts the second line");
    });

    [TestMethod]
    public void ALineSetToTheRight_EndsWithItsLetters() => AvaloniaSession.Run(() =>
    {
        var words = Set("ab  ", size: 13);
        words.Bound(30, LayoutAlign.Right);

        Assert.AreEqual(30, words.LetterAt(1).Right, Near, "the spaces after the last letter hang past the room");
    });

    [TestMethod]
    public void AWordTooWideForItsRoom_KeepsItsFirstLetterBeforeTheEllipsis() => AvaloniaSession.Run(() =>
    {
        var word = Set("URG", size: 12);
        word.Bound(8.8, LayoutAlign.Left);

        Assert.IsTrue(word.CutShort);
        Assert.IsGreaterThan(8.8, word.Width, "the first letter and the ellipsis run past the room rather than leave nothing to read");
        Assert.IsGreaterThan(0, word.LetterAt(0).Width, "the first letter is shown");

        var cut = word.LetterAt(0).Right;
        foreach (var hidden in new[] { 1, 2 })
        {
            Assert.AreEqual(0, word.LetterAt(hidden).Width, Near, $"letter {hidden} is not shown");
            Assert.AreEqual(cut, word.LetterAt(hidden).Left, Near, $"letter {hidden} stands where the word is cut");
        }
    });

    [TestMethod]
    [DataRow(20.0, 1.0, DisplayName = "a pixel, at a size of seven pixels or more")]
    [DataRow(4.0, 4.0 / 7, DisplayName = "a seventh of the em, below")]
    public void PlacedGlyphs_ReachPastTheirOutlinesAsFarAsSmoothingTouches(double size, double reach) => AvaloniaSession.Run(() =>
    {
        var face = Medium.Font("cmr10.ttf");
        var glyphs = Medium.Character(face, 'x', size, default) ?? throw new AssertFailedException("cmr10 has no x");

        // cmr10's x: its outline runs from 0.012 em to 0.516 em across, and from 0.431 em above its baseline to the baseline.
        Assert.AreEqual((0.012 * size) - reach, glyphs.Covers.X, Near);
        Assert.AreEqual((-0.431 * size) - reach, glyphs.Covers.Y, Near);
        Assert.AreEqual((0.504 * size) + (2 * reach), glyphs.Covers.Width, Near);
        Assert.AreEqual((0.431 * size) + (2 * reach), glyphs.Covers.Height, Near);
    });

    [TestMethod]
    public void ALetter_IsMeasuredAtASizeOfOne() => AvaloniaSession.Run(() =>
    {
        // A capital has no depth of its own: what it reaches below its baseline is the seventh of an em smoothing touches at a size of one.
        var letter = Medium.Letter(Medium.Font("cmr10.ttf"), 'A');

        Assert.AreEqual(1.0 / 7, letter.Depth, 1e-3);
        Assert.AreEqual(0.6441, letter.Height, 1e-3);
    });

    private static int Lines(IShapedText text) =>
        Enumerable.Range(0, text.Text.Length).Select(text.LetterAt).Where(box => !box.IsEmpty).Select(box => Math.Round(box.Top, 2)).Distinct().Count();
}
