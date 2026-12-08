using Nexaflow.Interaction.Viewport;

namespace Nexaflow.Features.Images.Services;

/// <summary>
/// What a comparison's pictures share as the reader zooms one of them: the same zoom against each one's fit, on the same point of
/// each picture — so pictures of different sizes, side by side, show the same part of the scene at the same magnification.
/// </summary>
public static class CompareGeometry
{
    /// <summary>A surface's room, the extent it shows, and the range its fit is held to.</summary>
    public readonly record struct Room(CanvasBounds Extent, double Width, double Height, double MinScale, double FitUpTo);

    /// <summary>
    /// The view <paramref name="follower"/> takes to match <paramref name="leader"/>'s view: <paramref name="view"/>'s zoom against
    /// the leader's fit, applied to the follower's fit, centred on the point at the same place across its picture.
    /// </summary>
    public static PanZoomView Follow(PanZoomView view, Room leader, Room follower)
    {
        var leaderFit = PanZoomGeometry.Fit(leader.Extent, leader.Width, leader.Height, leader.MinScale, leader.FitUpTo);
        var followerFit = PanZoomGeometry.Fit(follower.Extent, follower.Width, follower.Height, follower.MinScale, follower.FitUpTo);
        if (leaderFit.Scale <= 0 || followerFit.Scale <= 0 || view.Scale <= 0) return followerFit;

        double scale = view.Scale / leaderFit.Scale * followerFit.Scale;

        // The point at the middle of the leader's room, as a share of the way across its picture.
        double across = ((leader.Width / 2 - view.X) / view.Scale - leader.Extent.MinX) / leader.Extent.Width;
        double down = ((leader.Height / 2 - view.Y) / view.Scale - leader.Extent.MinY) / leader.Extent.Height;

        double x = follower.Extent.MinX + across * follower.Extent.Width;
        double y = follower.Extent.MinY + down * follower.Extent.Height;
        return new PanZoomView(scale, follower.Width / 2 - x * scale, follower.Height / 2 - y * scale);
    }
}
