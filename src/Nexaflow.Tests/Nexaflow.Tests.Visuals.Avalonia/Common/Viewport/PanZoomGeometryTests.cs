using Nexaflow.Interaction.Viewport;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Viewport;

/// <summary>
/// The arithmetic of a view that pans and zooms, which no rendered surface is needed to prove. These are the ways such a view goes
/// wrong: a zoom that drifts the content out from under the cursor, a fit that crops or blows up, an unmeasured viewport that
/// divides by nothing, an overview that stays on screen with nothing off it or draws a box outside itself, a press on it that
/// lands the view somewhere other than where the reader pointed, and a reveal that moves more than it had to.
/// </summary>
[TestClass]
[CoversNode("visuals-viewport")]
public class PanZoomGeometryTests
{
    private const double Tol = 1e-6;

    // ── Bounds ────────────────────────────────────────────────────────────────

    [TestMethod]
    public void Bounds_CoverEveryItemsWholeFootprint_AtItsOwnSize()
    {
        var bounds = PanZoomGeometry.Bounds([(0d, 0d, 200d, 150d), (500d, 40d, 80d, 400d)]);

        Assert.IsNotNull(bounds);
        Assert.AreEqual(0, bounds.Value.MinX, Tol);
        Assert.AreEqual(580, bounds.Value.MaxX, Tol, "the far item ends at its own right edge");
        Assert.AreEqual(440, bounds.Value.MaxY, Tol, "and the tall one sets the bottom");
    }

    [TestMethod]
    public void AnEmptyCanvasHasNoBounds_RatherThanZeroSizedOnes()
        => Assert.IsNull(PanZoomGeometry.Bounds([]), "zero bounds would centre the view on a phantom item at the origin");

    // ── Fit ───────────────────────────────────────────────────────────────────

    [TestMethod]
    public void AFit_ScalesToTheTighterAxis_AndLetterboxesTheOther()
    {
        var view = PanZoomGeometry.Fit(new CanvasBounds(0, 0, 400, 100), 200, 200);

        Assert.AreEqual(0.5, view.Scale, Tol, "the tighter of the two ratios, so all of it is on screen");
        Assert.AreEqual(0, view.X, Tol, "no slack across the constrained axis");
        Assert.AreEqual((200 - 100 * 0.5) / 2, view.Y, Tol, "equal margins above and below");
    }

    [TestMethod]
    public void AFit_PullsContentThatStartsAwayFromTheOrigin_BackByItsCorner()
    {
        var view = PanZoomGeometry.Fit(new CanvasBounds(2000, 1000, 2400, 1300), 400, 300);

        Assert.AreEqual(1, view.Scale, Tol);
        Assert.AreEqual(0, 2000 * view.Scale + view.X, Tol, "the content's own left edge lands on the viewport's");
        Assert.AreEqual(0, 1000 * view.Scale + view.Y, Tol);
    }

    [TestMethod]
    public void AFit_IsHeldToTheZoomRange_AndStillCentres()
    {
        // A 1×1 icon in a big window would fit at 600×, well past any sane zoom ceiling.
        var view = PanZoomGeometry.Fit(new CanvasBounds(0, 0, 1, 1), 800, 600, minScale: 0.05, maxScale: 64);

        Assert.AreEqual(64, view.Scale, Tol, "held to the same range the wheel obeys");
        Assert.AreEqual((800 - 64) / 2.0, view.X, Tol, "and centred at the held size");
        Assert.AreEqual((600 - 64) / 2.0, view.Y, Tol);
    }

    [TestMethod]
    public void AFit_OnAnUnmeasuredViewport_IsNoView_RatherThanAnInfiniteOne()
    {
        Assert.AreEqual(0, PanZoomGeometry.Fit(new CanvasBounds(0, 0, 120, 120), 0, 0).Scale, "layout has not run yet");
        Assert.AreEqual(0, PanZoomGeometry.Fit(new CanvasBounds(0, 0, 0, 0), 800, 600).Scale, "nothing loaded yet");
    }

    // ── Zoom ──────────────────────────────────────────────────────────────────

    [TestMethod]
    public void ZoomingKeepsThePointUnderTheCursorUnderTheCursor()
    {
        const double px = 300, py = 200;
        var view = new PanZoomView(1, -50, 25);
        double canvasX = (px - view.X) / view.Scale, canvasY = (py - view.Y) / view.Scale;

        view = PanZoomGeometry.ZoomAt(view, px, py, factor: 1.1, minScale: 0.08, maxScale: 4);

        Assert.AreEqual(px, canvasX * view.Scale + view.X, Tol, "the same canvas point still projects onto the cursor");
        Assert.AreEqual(py, canvasY * view.Scale + view.Y, Tol);
    }

    [TestMethod]
    public void AGlide_KeepsThePointUnderTheCursorStill_AllTheWay_AndStepsTheScaleByTheSameRatio()
    {
        const double px = 300, py = 200;
        var from = new PanZoomView(1, -50, 25);
        var to = PanZoomGeometry.ZoomAt(PanZoomGeometry.ZoomAt(from, px, py, 1.15, 0.1, 8), px, py, 1.15, 0.1, 8);
        double canvasX = (px - from.X) / from.Scale, canvasY = (py - from.Y) / from.Scale;

        Assert.AreEqual(from, PanZoomGeometry.Glide(from, to, 0), "it sets off from where it was");
        Assert.AreEqual(to, PanZoomGeometry.Glide(from, to, 1), "and lands where it was asked to go");
        foreach (var progress in new[] { 0.25, 0.5, 0.75 })
        {
            var between = PanZoomGeometry.Glide(from, to, progress);
            Assert.AreEqual(px, canvasX * between.Scale + between.X, Tol, $"the pointer's point stays put at {progress}");
            Assert.AreEqual(py, canvasY * between.Scale + between.Y, Tol);
        }
        Assert.AreEqual(1.15, PanZoomGeometry.Glide(from, to, 0.5).Scale, Tol, "half way is one of the two notches: the scale grows by a ratio");
    }

    [TestMethod]
    public void AGlideAtOneScale_SlidesStraight()
    {
        var from = new PanZoomView(2, 0, 0);
        var to = new PanZoomView(2, 100, -40);

        Assert.AreEqual(new PanZoomView(2, 50, -20), PanZoomGeometry.Glide(from, to, 0.5));
    }

    [TestMethod]
    public void ZoomIsClampedAtBothEnds_AndTheTranslationFollowsTheClamp()
    {
        var top = PanZoomGeometry.ZoomAt(new PanZoomView(4, 10, 20), 300, 200, factor: 1.1, minScale: 0.08, maxScale: 4);
        Assert.AreEqual(new PanZoomView(4, 10, 20), top, "a refused zoom does not still pan the canvas");

        var floor = PanZoomGeometry.ZoomAt(new PanZoomView(0.08, 0, 0), 0, 0, factor: 1 / 1.1, minScale: 0.08, maxScale: 4);
        Assert.AreEqual(0.08, floor.Scale, Tol);
    }

    [TestMethod]
    public void APresetZoomLandsExactlyOnItsScale()
    {
        // A picker sets an absolute percentage as the factor that gets there from the current scale: 50% from 100% is 0.5.
        var view = PanZoomGeometry.ZoomAt(new PanZoomView(1, 0, 0), 400, 300, factor: 0.5, minScale: 0.08, maxScale: 4);

        Assert.AreEqual(0.5, view.Scale, Tol);
    }

    [TestMethod]
    public void CentringPutsTheContentMiddleInTheViewportMiddle()
    {
        var view = PanZoomGeometry.CentreOn(new CanvasBounds(100, 200, 500, 400), viewW: 800, viewH: 600);   // centred on (300, 300)

        Assert.AreEqual(400, 300 + view.X, Tol);
        Assert.AreEqual(300, 300 + view.Y, Tol);
    }

    // ── Reveal ────────────────────────────────────────────────────────────────

    [TestMethod]
    public void RevealingAPartOffScreen_MovesTheLeastThatShowsIt_AndLeavesTheZoomAlone()
    {
        var view  = new PanZoomView(0.5, 0, 0);
        var shown = PanZoomGeometry.Reveal(view, new CanvasBounds(0, 1000, 200, 1100), 400, 300);

        Assert.AreEqual(0.5, shown.Scale, Tol, "the zoom is the reader's");
        Assert.AreEqual(0, shown.X, Tol, "already on screen across, so not moved across");
        Assert.AreEqual(300, 1100 * 0.5 + shown.Y, Tol, "nudged up just until its bottom edge is on screen");
    }

    [TestMethod]
    public void RevealingWhatIsOnScreenMovesNothing_AndAPartTooBigShowsItsNearEdge()
    {
        var view = new PanZoomView(1, -100, -50);

        Assert.AreEqual(view, PanZoomGeometry.Reveal(view, new CanvasBounds(150, 100, 250, 200), 400, 300));

        var big = PanZoomGeometry.Reveal(view, new CanvasBounds(1000, 0, 2000, 10), 400, 300);
        Assert.AreEqual(0, 1000 + big.X, Tol, "longer than the viewport, so its near end is what shows");
    }

    // ── Overview ──────────────────────────────────────────────────────────────

    [TestMethod]
    public void TheOverviewStaysHidden_WhileEverythingFitsOnScreen()
        => Assert.IsNull(PanZoomGeometry.MiniMap(new CanvasBounds(0, 0, 200, 150), new PanZoomView(1, 0, 0), 800, 600, 158, 98),
                         "an overview box is noise when there is nothing to navigate to");

    [TestMethod]
    public void EveryBoxDrawnOnTheOverviewLandsInsideIt()
    {
        var m = PanZoomGeometry.MiniMap(new CanvasBounds(0, 0, 4000, 3000), new PanZoomView(1, 0, 0), 800, 600, 158, 98)!.Value;

        var (x, y, w, h) = PanZoomGeometry.Box(m, 3800, 2850, 200, 150, minSize: 2);
        Assert.IsTrue(x >= -Tol && y >= -Tol, "not off the overview's left or top");
        Assert.IsTrue(x + w <= 158 + Tol && y + h <= 98 + Tol, "nor past its right or bottom");

        var (_, _, vw, vh) = PanZoomGeometry.ViewportBox(m);
        Assert.IsTrue(vw >= 4 && vh >= 4, "the viewport's box stays grabbable even on a huge canvas");
    }

    [TestMethod]
    public void ATinyItemStillGetsAVisibleBox()
    {
        var m = PanZoomGeometry.MiniMap(new CanvasBounds(0, 0, 40000, 30000), new PanZoomView(1, 0, 0), 800, 600, 158, 98)!.Value;

        var (_, _, w, h) = PanZoomGeometry.Box(m, 0, 0, 1, 1, minSize: 2);

        Assert.AreEqual((2.0, 2.0), (w, h), "scaled honestly it would round to nothing and the item would vanish");
    }

    [TestMethod]
    public void APressOnTheOverviewCentresTheViewportOnThatPoint()
    {
        var m = PanZoomGeometry.MiniMap(new CanvasBounds(0, 0, 4000, 3000), new PanZoomView(1, 0, 0), 800, 600, 158, 98)!.Value;
        const double targetX = 2500, targetY = 1800;

        var view = PanZoomGeometry.CentreAt(m, m.OffX + (targetX - m.MinX) * m.Scale, m.OffY + (targetY - m.MinY) * m.Scale,
                                            scale: 1, viewW: 800, viewH: 600);

        Assert.AreEqual(targetX, (400 - view.X) / view.Scale, Tol, "the point pressed is in the middle of the viewport");
        Assert.AreEqual(targetY, (300 - view.Y) / view.Scale, Tol);
    }

    [TestMethod]
    public void APressAtAnotherZoomStillCentresCorrectly()
    {
        // The mapping is the one drawn; the viewport it centres is sized by the live scale, or a drag drifts as you zoom.
        var m = PanZoomGeometry.MiniMap(new CanvasBounds(0, 0, 4000, 3000), new PanZoomView(2, 0, 0), 800, 600, 158, 98)!.Value;

        var view = PanZoomGeometry.CentreAt(m, m.OffX, m.OffY, scale: 2, viewW: 800, viewH: 600);

        Assert.AreEqual(m.MinX - 200, -view.X / 2, Tol, "at 2x the viewport covers half as much canvas");
        Assert.AreEqual(m.MinY - 150, -view.Y / 2, Tol);
    }

    [TestMethod]
    public void NoOverviewBeforeTheViewportHasBeenLaidOut()
    {
        var bounds = new CanvasBounds(0, 0, 4000, 3000);

        Assert.IsNull(PanZoomGeometry.MiniMap(bounds, new PanZoomView(1, 0, 0), 0, 0, 158, 98), "a zero viewport would divide by nothing");
        Assert.IsNull(PanZoomGeometry.MiniMap(bounds, default, 800, 600, 158, 98), "and so would a zero scale");
    }
}
