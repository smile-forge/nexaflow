using Nexaflow.Fonts;
using Nexaflow.Tests.Fixtures;
using static Nexaflow.Tests.Components.Fonts.FontTableWriter;

namespace Nexaflow.Tests.Components.Fonts;

/// <summary>
/// A TrueType glyph's outline (<see cref="FontOutlines"/> over <c>glyf</c>): a simple glyph's points traced into lines and quadratic
/// curves, an off-curve point between two others implying the on-curve one midway; a composite's glyphs placed by offset or matched
/// point, scaled and turned; and a glyph whose bytes do not read — cut short, or a composite holding itself — drawing nothing.
/// </summary>
[TestClass]
[CoversNode("fonts-library")]
public class TrueTypeOutlineTests
{
    private static readonly Point[] Square = [new(0, 0), new(100, 0), new(100, 100), new(0, 100)];

    private static FontOutlines Read(bool longLocations, params byte[][] glyphs)
    {
        var (loca, glyf) = Glyphs(longLocations, glyphs);
        return FontOutlines.Read(Tables(("head", Head(1000, longLocations)), ("loca", loca), ("glyf", glyf)))
               ?? throw new AssertFailedException("the glyphs were not read");
    }

    private static string Outline(params byte[][] glyphs) => OutlineText.Of(Read(false, [SimpleGlyph(Square), .. glyphs]).Glyph(1));

    [TestMethod]
    public void OnCurvePoints_AreJoinedByLines() =>
        Assert.AreEqual("M0,0 L100,0 L100,100 L0,100 Z", OutlineText.Of(Read(false, [], SimpleGlyph(Square)).Glyph(1)));

    [TestMethod]
    public void AGlyphDrawingNothing_HasNoContours() =>
        Assert.IsEmpty(Read(false, [], SimpleGlyph(Square)).Glyph(0));

    [TestMethod]
    public void AnOffCurvePoint_IsTheControlOfAQuadratic() =>
        Assert.AreEqual("M0,0 Q50,100 100,0 Z", Outline(SimpleGlyph([[new(0, 0), new(50, 100, false), new(100, 0)]])));

    [TestMethod]
    public void TwoOffCurvePoints_ImplyAnOnCurvePointMidway() =>
        Assert.AreEqual("M0,0 Q0,100 50,100 Q100,100 100,0 Z",
            Outline(SimpleGlyph([[new(0, 0), new(0, 100, false), new(100, 100, false), new(100, 0)]])));

    [TestMethod]
    public void AContourStartingOffCurve_StartsAtItsLastPoint() =>
        Assert.AreEqual("M0,0 Q50,100 100,0 Z", Outline(SimpleGlyph([[new(50, 100, false), new(100, 0), new(0, 0)]])));

    [TestMethod]
    public void AContourOfOnlyOffCurvePoints_StartsMidwayBetweenItsLastAndFirst() =>
        Assert.AreEqual("M0,50 Q0,0 50,0 Q100,0 100,50 Q100,100 50,100 Q0,100 0,50 Z",
            Outline(SimpleGlyph([[new(0, 0, false), new(100, 0, false), new(100, 100, false), new(0, 100, false)]])));

    [TestMethod]
    public void StepsOfEveryWidth_AndRepeatedFlags_ReadAsTheyWereWritten() =>
        Assert.AreEqual("M-300,-200 L700,-200 L700,800 L-300,800 Z M10,10 L20,10 L30,10 L40,10 L50,10 Z",
            Outline(SimpleGlyph(
                [new(-300, -200), new(700, -200), new(700, 800), new(-300, 800)],
                [new(10, 10), new(20, 10), new(30, 10), new(40, 10), new(50, 10)])));

    [TestMethod]
    public void AComposite_PlacesEachComponentByItsOffset_AndScale() =>
        Assert.AreEqual("M10,20 L110,20 L110,120 L10,120 Z M200,-300 L250,-300 L250,-250 L200,-250 Z",
            Outline(CompositeGlyph(Component(0, 10, 20), Component(0, 200, -300, transform: [0.5]))));

    [TestMethod]
    public void AComponent_IsScaledOnEachAxis() =>
        Assert.AreEqual("M5,5 L155,5 L155,55 L5,55 Z", Outline(CompositeGlyph(Component(0, 5, 5, transform: [1.5, 0.5]))));

    [TestMethod]
    public void AComponent_IsTurnedByItsTwoByTwo() =>
        Assert.AreEqual("M0,0 L0,100 L-100,100 L-100,0 Z", Outline(CompositeGlyph(Component(0, 0, 0, transform: [0, 1, -1, 0]))));

    [TestMethod]
    public void AScaledComponentOffset_IsScaledWithIt() =>
        Assert.AreEqual("M15,0 L165,0 L165,150 L15,150 Z", Outline(CompositeGlyph(Component(0, 10, 0, extraFlags: 0x0800, transform: [1.5]))));

    [TestMethod]
    public void AComponent_PlacedByPoints_LandsItsPointOnTheOneNamed() =>
        Assert.AreEqual("M0,0 L100,0 L100,100 L0,100 Z M100,100 L200,100 L200,200 L100,200 Z",
            Outline(CompositeGlyph(Component(0, 0, 0), Component(0, 2, 0, matchPoints: true))));

    [TestMethod]
    public void CompositesNest()
    {
        var outlines = Read(false, [], SimpleGlyph(Square), CompositeGlyph(Component(1, 10, 0)), CompositeGlyph(Component(2, 0, 1000)));

        Assert.AreEqual("M10,1000 L110,1000 L110,1100 L10,1100 Z", OutlineText.Of(outlines.Glyph(3)));
    }

    [TestMethod]
    public void ACompositeHoldingItself_DrawsNothing() =>
        Assert.IsEmpty(Read(false, [], CompositeGlyph(Component(1, 0, 0))).Glyph(1));

    [TestMethod]
    public void AGlyphCutShort_DrawsNothing_AndTheOthersStillDraw()
    {
        var (loca, glyf) = Glyphs(false, SimpleGlyph(Square), SimpleGlyph(Square));
        var outlines = FontOutlines.Read(Tables(("head", Head(1000)), ("loca", loca), ("glyf", glyf[..^12])))!;

        Assert.IsEmpty(outlines.Glyph(1));
        Assert.AreEqual("M0,0 L100,0 L100,100 L0,100 Z", OutlineText.Of(outlines.Glyph(0)));
    }

    [TestMethod]
    public void LongLocations_FindTheSameGlyphs() =>
        Assert.AreEqual("M0,0 L100,0 L100,100 L0,100 Z", OutlineText.Of(Read(true, [], SimpleGlyph(Square)).Glyph(1)));

    [TestMethod]
    public void AGlyphBeyondTheFace_DrawsNothing() =>
        Assert.IsEmpty(Read(false, [], SimpleGlyph(Square)).Glyph(9));

    [TestMethod]
    public void Points_AreInEms_ByTheFacesUnitsPerEm()
    {
        var (loca, glyf) = Glyphs(false, SimpleGlyph(Square));
        var start = FontOutlines.Read(Tables(("head", Head(2048)), ("loca", loca), ("glyf", glyf)))!.Glyph(0)[0].Segments[1].End;

        Assert.AreEqual(100 / 2048.0, start.X, 1e-12);
    }

    [TestMethod]
    public void AFaceWithoutGlyphTables_HasNoOutlines()
    {
        Assert.IsNull(FontOutlines.Read(Tables(("head", Head(1000)))));
        Assert.IsNull(FontOutlines.Read(Tables()));
    }
}
