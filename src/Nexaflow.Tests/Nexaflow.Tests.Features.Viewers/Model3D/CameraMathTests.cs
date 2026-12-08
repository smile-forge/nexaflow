using System;
using System.Numerics;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Features.Model3D.Viewing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Model3D;

/// <summary>
/// The camera moves behind the stage: the turntable, the Alt+right-drag turn, the orbit / roll / zoom / pan the AI tools drive, the
/// zoom toward the pointer, the framing of a model and the glide between two views. Every one of them is a rotation or translation of a
/// camera pose, so they are asserted here directly rather than through a live stage, which needs a GPU.
/// <para>
/// What matters is the invariants, not the matrices: an orbit must keep the camera the same distance from what it is looking at (or the
/// model appears to lurch), a roll must not move the camera at all, a zoom must not change the direction of view, and a pan must not
/// change it either. Those are exactly the ways camera code goes subtly wrong. The camera works in single precision, as the GPU does, so
/// "the same" is to a part in ten thousand.
/// </para>
/// </summary>
[TestClass]
public class CameraMathTests
{
    private const double Tolerance = 1e-4;

    /// <summary>Looking at the origin from 10 units down the +Z axis, Y up — the usual starting pose.</summary>
    private static CameraPose Facing() =>
        new(new Vector3(0, 0, 10), new Vector3(0, 0, -10), new Vector3(0, 1, 0));

    private static void AssertClose(double expected, double actual, string because = "") =>
        Assert.IsTrue(Math.Abs(expected - actual) < Tolerance, $"{because} (expected {expected}, got {actual})");

    // ── Orbit ─────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void Orbit_KeepsTheLookAtPointAndTheDistanceToIt()
    {
        var before = Facing();

        var after = CameraMath.Orbit(before, yawDegrees: 37, pitchDegrees: -12);

        AssertClose(before.Distance, after.Distance, "an orbit circles the model, so the distance to it must not change");
        AssertClose(0, (after.Target - before.Target).Length(), "the point being looked at must not move");
        Assert.IsTrue((after.Position - before.Position).Length() > Tolerance, "the camera should have moved");
    }

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void Orbit_OfAQuarterTurn_PutsTheCameraOnTheOtherAxis()
    {
        // Yaw is about the camera's own up (+Y here): 90° swings +Z round to +X.
        var after = CameraMath.Orbit(Facing(), yawDegrees: 90, pitchDegrees: 0);

        AssertClose(10, after.Position.X, "a quarter turn about up lands on the +X axis");
        AssertClose(0, after.Position.Z, "and leaves the original axis");
    }

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void Orbit_ByZero_IsANoOp()
    {
        var before = Facing();

        var after = CameraMath.Orbit(before, 0, 0);

        AssertClose(0, (after.Position - before.Position).Length(), "no rotation must not nudge the camera");
        AssertClose(0, (after.LookDirection - before.LookDirection).Length(), "nor the direction of view");
    }

    // ── Turntable (the mouse's drag) ──────────────────────────────────────────

    [TestMethod]
    [CoversNode("model3d-navigate")]
    public void Turntable_SpinsAboutTheModelsUp_AndNeverRollsIt()
    {
        // Looking at the model from the front (-Y), standing on Z.
        var front = new CameraPose(new Vector3(0, -10, 0), new Vector3(0, 10, 0), Vector3.UnitZ);

        var spun = CameraMath.Turntable(front, yawDegrees: 90, pitchDegrees: 0);
        AssertClose(10, spun.Position.X, "a quarter turn about Z takes the camera from the front round to the right");
        AssertClose(1, spun.UpDirection.Z, "and it still stands on Z");

        var tilted = CameraMath.Turntable(spun, yawDegrees: 0, pitchDegrees: 30);
        AssertClose(0, Vector3.Dot(CameraMath.Frame(tilted).Right, Vector3.UnitZ), "a tilt keeps the horizon level: right stays square to Z");
        AssertClose(spun.Distance, tilted.Distance, "and neither moves the camera nearer or further");
        AssertClose(0, (tilted.Target - front.Target).Length(), "nor off the model");
    }

    // ── Turn about world-up (the Alt + right-drag gesture) ────────────────────

    [TestMethod]
    [CoversNode("model3d-turn-gesture")]
    public void Turn_RotatesAboutWorldUp_NotTheCamerasOwnUp()
    {
        // A camera rolled onto its side: its own up is +X, but the turn gesture must still swing the model about world +Y — that is the
        // whole point of the gesture (the turntable can't reach this rotation).
        var rolled = new CameraPose(new Vector3(0, 0, 10), new Vector3(0, 0, -10), new Vector3(1, 0, 0));

        var after = CameraMath.TurnAboutWorldUp(rolled, 90);

        AssertClose(10, after.Position.X, "a quarter turn about world +Y lands on the +X axis");
        AssertClose(0, after.Position.Y, "and stays in the same horizontal plane");
        AssertClose(0, after.Position.Z);
    }

    [TestMethod]
    [CoversNode("model3d-turn-gesture")]
    public void Turn_PreservesTheDistanceToTheModel()
    {
        var before = Facing();

        var after = CameraMath.TurnAboutWorldUp(before, 17);

        AssertClose(before.Distance, after.Distance, "turning must not also zoom");
        AssertClose(0, (after.Target - before.Target).Length(), "nor drift off the model");
    }

    [TestMethod]
    [CoversNode("model3d-turn-gesture")]
    public void Turn_IsReversible()
    {
        var before = Facing();

        var round = CameraMath.TurnAboutWorldUp(CameraMath.TurnAboutWorldUp(before, 40), -40);

        AssertClose(0, (round.Position - before.Position).Length(), "dragging back the same distance must land where it started");
    }

    // ── Roll ──────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void Roll_TurnsTheHorizon_WithoutMovingTheCamera()
    {
        var before = Facing();

        var after = CameraMath.Roll(before, 90);

        Assert.AreEqual(before.Position, after.Position, "a roll is a twist in place");
        Assert.AreEqual(before.LookDirection, after.LookDirection, "and looks at the same thing");
        // Looking down -Z with +Y up, a positive (clockwise to the viewer) roll takes up toward -X.
        AssertClose(-1, after.UpDirection.X, "up should have rotated a quarter turn");
        AssertClose(0, after.UpDirection.Y);
    }

    // ── Zoom ──────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void Zoom_MovesAlongTheLineOfSight_KeepingTheLookAtPoint()
    {
        var before = Facing();

        var closer = CameraMath.Zoom(before, 2);

        AssertClose(5, closer.Distance, "a factor of 2 halves the distance");
        AssertClose(0, (closer.Target - before.Target).Length(), "zoom must not slide off the model");
        AssertClose(5, closer.Position.Z);

        var further = CameraMath.Zoom(before, 0.5);
        AssertClose(20, further.Distance, "a factor below 1 pulls back");
    }

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void Zoom_ByANonPositiveFactor_IsRefused()
    {
        var before = Facing();

        Assert.AreEqual(before, CameraMath.Zoom(before, 0), "a zero factor would collapse the camera");
        Assert.AreEqual(before, CameraMath.Zoom(before, -3), "and a negative one would invert it");
    }

    [TestMethod]
    [CoversNode("model3d-navigate")]
    public void ZoomTowardThePointer_KeepsThePointUnderIt()
    {
        var before = Facing();
        const double fov = 45, aspect = 1.5;

        // The point under the pointer, half-way to the right edge and a quarter of the way up, on the plane the camera looks at.
        Vector3 Under(CameraPose pose, double x, double y)
        {
            var (right, up) = CameraMath.Frame(pose);
            var halfHeight = pose.Distance * Math.Tan(CameraMath.VerticalFieldOfView(fov, aspect) * Math.PI / 360);
            return pose.Target + (right * (float)(x * halfHeight * aspect)) + (up * (float)(y * halfHeight));
        }

        var grabbed = Under(before, 0.5, 0.25);
        var after = CameraMath.ZoomToward(before, 2, 0.5, 0.25, fov, aspect);

        AssertClose(5, after.Distance, "it zooms by the factor");
        AssertClose(0, (Under(after, 0.5, 0.25) - grabbed).Length(), "and what was under the pointer still is");
        Assert.AreEqual(Vector3.Normalize(before.LookDirection), Vector3.Normalize(after.LookDirection), "without turning");
    }

    // ── Pan ───────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void Pan_SlidesTheFrame_WithoutTurningIt()
    {
        var before = Facing();

        var after = CameraMath.Pan(before, dx: 0.25, dy: 0.5);

        Assert.AreEqual(before.LookDirection, after.LookDirection, "a pan slides the frame; turning it would be an orbit");
        // Right is look × up = (0,0,-1)×(0,1,0) = (1,0,0) — dx is a fraction of the viewing distance (10).
        AssertClose(2.5, after.Position.X, "dx moves right by a fraction of the distance");
        AssertClose(5, after.Position.Y, "dy moves up by a fraction of the distance");
        AssertClose(10, after.Position.Z, "and not along the line of sight");
    }

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void Pan_WithADegenerateUpVector_IsRefusedRatherThanProducingNonsense()
    {
        // Up parallel to the look direction gives no right vector to pan along.
        var degenerate = new CameraPose(new Vector3(0, 0, 10), new Vector3(0, 0, -10), new Vector3(0, 0, -1));

        Assert.AreEqual(degenerate, CameraMath.Pan(degenerate, 1, 1));
    }

    // ── Framing ───────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void FramingAModel_FitsItsSphereToTheNarrowerFieldOfView()
    {
        var bounds = new SceneBounds(new Vector3(-1, -2, -3), new Vector3(3, 2, 1));   // centre (1, 0, -1), radius √12
        var wide = CameraMath.FrameBounds(bounds, CameraMath.OpeningDirection, CameraMath.ModelUp, 45, aspect: 2);
        var tall = CameraMath.FrameBounds(bounds, CameraMath.OpeningDirection, CameraMath.ModelUp, 45, aspect: 0.5);

        AssertClose(0, (wide.Target - bounds.Centre).Length(), "the camera aims at the model's centre");
        AssertClose(1, Vector3.Dot(Vector3.Normalize(wide.LookDirection), CameraMath.OpeningDirection), "from the direction asked");
        AssertClose(bounds.Radius / Math.Tan(CameraMath.VerticalFieldOfView(45, 2) * Math.PI / 360), wide.Distance,
                    "a wide stage is limited by its height");
        AssertClose(bounds.Radius / Math.Tan(45 * Math.PI / 360), tall.Distance, "a tall one by its width");
        AssertClose(0, Vector3.Dot(wide.UpDirection, wide.LookDirection), "and the camera stands square to its line of sight");
    }

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void AuthoredView_IsFramedFromTheModelBounds()
    {
        // A glTF camera 20 units out on +Z, aimed at a unit cube centred on the origin. The file gives a direction but no distance, so
        // the framing distance has to come from the bounds.
        var view = new ModelCameraView(new Vector3(0, 0, 20), new Vector3(0, 0, -5), new Vector3(0, 1, 0));
        var bounds = new SceneBounds(new Vector3(-0.5f), new Vector3(0.5f));

        var pose = CameraMath.FrameAuthoredView(view, bounds);

        Assert.IsNotNull(pose);
        Assert.AreEqual(view.Position, pose!.Value.Position, "the authored position is kept verbatim");
        AssertClose(20, pose.Value.Distance, "the look vector reaches the model centre");
        AssertClose(-1, pose.Value.LookDirection.Z / pose.Value.Distance, "and keeps the authored direction");
    }

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void AuthoredView_WithNoDirection_IsRejectedSoTheViewCanZoomToExtents()
    {
        var view = new ModelCameraView(new Vector3(0, 0, 20), Vector3.Zero, new Vector3(0, 1, 0));

        Assert.IsNull(CameraMath.FrameAuthoredView(view, new SceneBounds(new Vector3(-1), new Vector3(1))),
                      "a zero look direction cannot be framed — the caller must fall back");
    }

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void AuthoredView_WithEmptyBounds_StillProducesAUsablePose()
    {
        var view = new ModelCameraView(new Vector3(3, 0, 0), new Vector3(-1, 0, 0), new Vector3(0, 1, 0));

        var pose = CameraMath.FrameAuthoredView(view, SceneBounds.Empty);

        Assert.IsNotNull(pose);
        Assert.IsTrue(pose!.Value.Distance > 0, "a degenerate camera would render nothing at all");
    }

    // ── Glide ─────────────────────────────────────────────────────────────────

    [TestMethod]
    [CoversNode("model3d-view-cube")]
    public void AGlide_StartsAndLandsExactly_AndKeepsTheModelInViewOnTheWay()
    {
        var from = Facing();
        var to = new CameraPose(new Vector3(20, 0, 0), new Vector3(-20, 0, 0), Vector3.UnitY);

        Assert.AreEqual(from, CameraMath.Blend(from, to, 0));
        Assert.AreEqual(to, CameraMath.Blend(from, to, 1));

        var half = CameraMath.Blend(from, to, 0.5);
        AssertClose(0, half.Target.Length(), "both look at the origin, so the glide never looks away from it");
        Assert.IsTrue(half.Distance > 10 && half.Distance < 20, "the distance eases between the two");
        AssertClose(1, half.UpDirection.Length(), "and the camera never shears");
    }
}
