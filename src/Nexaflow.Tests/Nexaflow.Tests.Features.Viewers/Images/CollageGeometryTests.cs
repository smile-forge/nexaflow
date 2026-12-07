using System.Linq;
using Nexaflow.Features.Images.Services;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// The collage canvas: what it is a window onto, and that the shared pan/zoom geometry behaves correctly
/// when pointed at it.
/// <para>
/// The mechanism — cursor-anchored zoom, the overview mapping and its inverse — belongs to
/// <see cref="PanZoomGeometry"/> and is asserted there in its own right. What is checked here is the part
/// the collage supplies and could get wrong on its own: a card's footprint reaching past its origin, an
/// empty collage having no extent at all, and the scale limits it hands the surface. The rest drive the
/// shared arithmetic with collage-shaped inputs — this is where a pan/zoom surface actually goes wrong, so
/// it is worth asserting for the collage's own numbers rather than assumed from the generic case.
/// </para>
/// </summary>
[TestClass]
public class CollageGeometryTests
{
    /// <summary>The overview the collage draws into — the pan/zoom surface's fixed size.</summary>
    private const double MiniW = 168, MiniH = 112;

    private static void AssertClose(double expected, double actual, string because = "") =>
        Assert.IsTrue(System.Math.Abs(expected - actual) < 1e-6,
                      $"{because} (expected {expected}, got {actual})");

    private static MiniMapMapping? MiniMap(CanvasBounds content, PanZoomView view, double viewW, double viewH) =>
        PanZoomGeometry.MiniMap(content, view, viewW, viewH, MiniW, MiniH);

    // ── Content bounds ────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-collage-panzoom")]
    public void ContentBounds_CoverEveryCardsWholeFootprint()
    {
        var bounds = CollageGeometry.ContentBounds([(0d, 0d), (100d, 40d)]);

        Assert.IsNotNull(bounds);
        AssertClose(0, bounds!.Value.MinX);
        AssertClose(100 + CollageGeometry.CardW, bounds.Value.MaxX, "a card extends past its own origin");
        AssertClose(40 + CollageGeometry.CardH, bounds.Value.MaxY);
    }

    [TestMethod]
    [CoversNode("images-collage-panzoom")]
    public void ContentBounds_OfAnEmptyCollage_AreNothingRatherThanZero()
        => Assert.IsNull(CollageGeometry.ContentBounds([]),
                         "an empty collage has no extent — zero would centre the view on a phantom card");

    // ── Cursor-anchored zoom, at the collage's limits ─────────────────────────

    [TestMethod]
    [CoversNode("images-collage-panzoom")]
    public void Zooming_KeepsThePointUnderTheCursorUnderTheCursor()
    {
        const double px = 300, py = 200;
        var view = new PanZoomView(1, -50, 25);

        // The canvas point currently beneath the cursor.
        var canvasX = (px - view.X) / view.Scale;
        var canvasY = (py - view.Y) / view.Scale;

        var zoomed = PanZoomGeometry.ZoomAt(view, px, py, factor: 1.15, CollageGeometry.MinScale, CollageGeometry.MaxScale);

        AssertClose(px, canvasX * zoomed.Scale + zoomed.X, "the same canvas point must still project onto the cursor");
        AssertClose(py, canvasY * zoomed.Scale + zoomed.Y);
        Assert.IsTrue(zoomed.Scale > 1, "a wheel-up notch zooms in");
    }

    [TestMethod]
    [CoversNode("images-collage-panzoom")]
    public void Zoom_IsClampedAtBothEnds_AndTheTranslationFollowsTheClamp()
    {
        // Already at the ceiling: another notch in must change nothing at all, translation included.
        var top = PanZoomGeometry.ZoomAt(new PanZoomView(CollageGeometry.MaxScale, 10, 20), 300, 200, 1.15,
                                         CollageGeometry.MinScale, CollageGeometry.MaxScale);
        AssertClose(CollageGeometry.MaxScale, top.Scale);
        AssertClose(10, top.X, "a refused zoom must not still pan the canvas");
        AssertClose(20, top.Y);

        var floor = PanZoomGeometry.ZoomAt(new PanZoomView(CollageGeometry.MinScale, 0, 0), 0, 0, 1 / 1.15,
                                           CollageGeometry.MinScale, CollageGeometry.MaxScale);
        AssertClose(CollageGeometry.MinScale, floor.Scale);
    }

    // ── Centring ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-collage-panzoom")]
    public void CentringPutsTheCollageMiddleInTheViewportMiddle()
    {
        var bounds = new CanvasBounds(100, 200, 500, 400);   // 400 × 200, centred on (300, 300)

        var view = CollageGeometry.CentreOn(bounds, viewW: 800, viewH: 600);

        AssertClose(1, view.Scale, "the collage opens at natural size");
        AssertClose(400, 300 + view.X, "the content centre lands on the viewport centre");
        AssertClose(300, 300 + view.Y);
    }

    // ── Overview ──────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("images-collage-minimap")]
    public void Overview_StaysHidden_WhileTheWholeCollageFitsOnScreen()
    {
        var bounds = CollageGeometry.ContentBounds([(0d, 0d)])!.Value;

        Assert.IsNull(MiniMap(bounds, new PanZoomView(1, 0, 0), 800, 600),
                      "an overview box is noise when there is nothing to navigate to");
    }

    [TestMethod]
    [CoversNode("images-collage-minimap")]
    public void Overview_DrawsTheFurthestCardAndTheViewportInsideIt()
    {
        const double far = 4000, deep = 3000;
        var bounds = CollageGeometry.ContentBounds(
            [(0d, 0d), (far - CollageGeometry.CardW, deep - CollageGeometry.CardH)])!.Value;

        var m = MiniMap(bounds, new PanZoomView(1, 0, 0), 800, 600);
        Assert.IsNotNull(m);

        // Everything drawn on the overview must land inside it — check the furthest card, the one whose
        // footprint reaches exactly the far corner of the bounds.
        var (cx, cy, cw, ch) = PanZoomGeometry.Box(m.Value, far - CollageGeometry.CardW, deep - CollageGeometry.CardH,
                                                   CollageGeometry.CardW, CollageGeometry.CardH, minSize: 2);
        Assert.IsTrue(cx >= -1e-6 && cy >= -1e-6, "a card box must not be drawn off the left/top of the overview");
        Assert.IsTrue(cx + cw <= MiniW + 1e-6 && cy + ch <= MiniH + 1e-6, "nor past its right/bottom");

        var (vx, vy, vw, vh) = PanZoomGeometry.ViewportBox(m.Value);
        AssertClose(m.Value.OffX, vx, "the viewport sits at the mapped minimum, offset by the letterbox margin");
        AssertClose(m.Value.OffY, vy);
        Assert.IsTrue(vw >= 4 && vh >= 4, "the viewport box stays grabbable even on a huge collage");
    }

    [TestMethod]
    [CoversNode("images-collage-minimap")]
    public void PressingTheOverview_CentresTheViewportOnThatPoint()
    {
        var bounds = new CanvasBounds(0, 0, 4000, 3000);
        var m = MiniMap(bounds, new PanZoomView(1, 0, 0), 800, 600)!.Value;

        // Aim at a known canvas point by mapping it forward, then pressing exactly there.
        const double targetX = 2500, targetY = 1800;
        var mmX = m.OffX + (targetX - m.MinX) * m.Scale;
        var mmY = m.OffY + (targetY - m.MinY) * m.Scale;

        var view = PanZoomGeometry.CentreAt(m, mmX, mmY, scale: 1, viewW: 800, viewH: 600);

        AssertClose(targetX, -view.X + 400, "the pressed point ends up in the middle of the viewport");
        AssertClose(targetY, -view.Y + 300);
    }

    [TestMethod]
    [CoversNode("images-collage-minimap")]
    public void Overview_IsUnavailable_BeforeTheViewportHasBeenLaidOut()
        => Assert.IsNull(MiniMap(new CanvasBounds(0, 0, 4000, 3000), new PanZoomView(1, 0, 0), viewW: 0, viewH: 0),
                         "a zero-sized viewport would divide the mapping by nothing");
}