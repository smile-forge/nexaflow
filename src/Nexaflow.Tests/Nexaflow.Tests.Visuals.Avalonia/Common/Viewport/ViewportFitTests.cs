using Avalonia;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Common.Viewport;

namespace Nexaflow.Tests.Visuals.Avalonia.Common.Viewport;

/// <summary>
/// Fit, natural size and cursor-anchored zoom said as one matrix, for a view that owns its transform because it draws an overlay
/// in screen space and maps screen points back onto its content. An image fitted a few percent too large loses its edge for
/// nothing; a zoom that drifts moves an annotation off what it marked; a viewport layout has not measured divides by nothing.
/// </summary>
[TestClass]
[CoversNode("visuals-viewport")]
public class ViewportFitTests
{
    private const double Tol = 1e-9;

    [TestMethod]
    public void AFit_ScalesUniformlyToTheTighterAxis_AndLetterboxesTheOther()
    {
        var m = ViewportFit.Fit(400, 100, 200, 200);

        Assert.AreEqual((0.5, 0.5), (m.M11, m.M22), "the tighter of the two ratios, and nothing stretched");
        Assert.AreEqual(0, m.M31, Tol, "no slack across the constrained axis");
        Assert.AreEqual((200 - 100 * 0.5) / 2, m.M32, Tol, "equal margins above and below");
    }

    [TestMethod]
    public void AFit_EnlargesContentSmallerThanTheViewport()
    {
        // Fit means fit, not shrink only: a 4×4 sample or a 16px icon fills the window.
        var m = ViewportFit.Fit(4, 4, 800, 400);

        Assert.AreEqual(100, m.M11, Tol);
        Assert.AreEqual((800 - 400) / 2.0, m.M31, Tol);
    }

    [TestMethod]
    public void AFit_OnAnUnmeasuredViewport_IsTheIdentity_NotAnInfiniteScale()
    {
        Assert.AreEqual(Matrix.Identity, ViewportFit.Fit(512, 512, 0, 0));
        Assert.AreEqual(Matrix.Identity, ViewportFit.Fit(0, 0, 800, 600));
    }

    [TestMethod]
    public void ActualSize_IsNaturalSizeCentred_AndOversizedContentOverflowsRatherThanShrinking()
    {
        var m = ViewportFit.ActualSize(100, 50, 300, 200);
        Assert.AreEqual((1.0, 1.0, 100.0, 75.0), (m.M11, m.M22, m.M31, m.M32));

        // A 512² slice at 1:1 on a small stage: the negative offset is the point — clamping would show a scaled crop claiming 1:1.
        var big = ViewportFit.ActualSize(512, 512, 200, 200);
        Assert.AreEqual(1, big.M11, Tol, "1:1 stays 1:1 however small the viewport");
        Assert.AreEqual(-156, big.M31, Tol);
    }

    [TestMethod]
    public void AZoom_KeepsThePointUnderTheCursorUnderTheCursor_AndBackOutReturnsWhereItStarted()
    {
        var view   = ViewportFit.Fit(512, 512, 800, 600);
        var cursor = new Point(310, 240);
        var before = ViewportFit.ToContent(view, cursor);

        var zoomed = ViewportFit.ZoomAt(view, cursor, 1.15);
        var after  = ViewportFit.ToContent(zoomed, cursor);

        Assert.AreEqual(before.X, after.X, 1e-6, "the anchored point does not slide out from under the pointer");
        Assert.AreEqual(before.Y, after.Y, 1e-6);
        Assert.IsTrue(zoomed.M11 > view.M11, "and it did zoom in");

        var round = ViewportFit.ZoomAt(zoomed, cursor, 1 / 1.15);
        Assert.AreEqual(view.M11, round.M11, Tol);
        Assert.AreEqual(view.M31, round.M31, 1e-6, "no drift gathers across a wheel back and forth");
        Assert.AreEqual(view.M32, round.M32, 1e-6);
    }

    [TestMethod]
    public void ToContent_MapsTheViewportMiddleToTheContentMiddle_UnderAFit()
    {
        var p = ViewportFit.ToContent(ViewportFit.Fit(512, 256, 800, 600), new Point(400, 300));

        Assert.AreEqual(256, p.X, 1e-6);
        Assert.AreEqual(128, p.Y, 1e-6);
    }
}
