using Nexaflow.Features.Images.Services;
using Nexaflow.Interaction.Viewport;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Images;

/// <summary>
/// A comparison's pictures zoomed together: one zoomed so far against its fit, on one point of it, puts each other at the same
/// zoom against its own fit, on the same point of its own picture — whatever their sizes and their rooms.
/// </summary>
[TestClass]
[CoversNode("images-compare")]
public class CompareGeometryTests
{
    private const double Tol = 1e-6;

    [TestMethod]
    public void TheFollower_TakesTheSameZoomAgainstItsFit_OnTheSamePointOfItsPicture()
    {
        var leader = new CompareGeometry.Room(new CanvasBounds(0, 0, 400, 300), 800, 600, 0.05, 16);     // fits at 2
        var follower = new CompareGeometry.Room(new CanvasBounds(0, 0, 200, 300), 400, 600, 0.05, 16);   // fits at 2, by its height

        // The leader at twice its fit, its room's middle on the point a quarter across and a quarter down its picture.
        var view = new PanZoomView(4, 400 - 100 * 4, 300 - 75 * 4);
        var followed = CompareGeometry.Follow(view, leader, follower);

        Assert.AreEqual(4, followed.Scale, Tol, "twice its own fit");
        Assert.AreEqual(50, (200 - followed.X) / followed.Scale, Tol, "a quarter across its own picture at the middle of its room");
        Assert.AreEqual(75, (300 - followed.Y) / followed.Scale, Tol, "and a quarter down");
    }

    [TestMethod]
    public void ARoomNotYetLaidOut_IsSimplyFitted()
    {
        var leader = new CompareGeometry.Room(new CanvasBounds(0, 0, 400, 300), 0, 0, 0.05, 16);
        var follower = new CompareGeometry.Room(new CanvasBounds(0, 0, 200, 100), 400, 200, 0.05, 16);

        Assert.AreEqual(PanZoomGeometry.Fit(follower.Extent, 400, 200, 0.05, 16), CompareGeometry.Follow(new PanZoomView(1, 0, 0), leader, follower));
    }
}
