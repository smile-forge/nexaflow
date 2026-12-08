using System;
using System.Numerics;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;
using Nexaflow.Features.Model3D.Viewing;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Features.Model3D;

/// <summary>
/// The stage's camera as state of its own: nothing moves until a model has arrived and the stage has a shape; then it opens framed (or
/// from the file's own viewpoint), every move says so, Reset lands home, and a glide eases there over its time on the clock it is
/// given, landing exactly.
/// </summary>
[TestClass]
public class StageCameraTests
{
    private static readonly SceneBounds UnitCube = new(new Vector3(-0.5f), new Vector3(0.5f));

    /// <summary>A clock the test steps by hand.</summary>
    private sealed class SteppedClock : TimeProvider
    {
        private long _ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void TheOpeningView_WaitsForBothTheModelAndTheStagesShape()
    {
        var camera = new StageCamera();
        camera.Show(UnitCube, null);
        Assert.IsFalse(camera.HasHome, "with no stage yet there is nothing to frame for");

        camera.Aspect = 1.5;

        Assert.IsTrue(camera.HasHome);
        Assert.AreEqual(camera.Home, camera.Pose, "the camera opens at home");
        Assert.IsTrue(Vector3.Distance(camera.Pose.Target, UnitCube.Centre) < 1e-4, "framed on the model");
        Assert.IsTrue(Vector3.Dot(Vector3.Normalize(camera.Pose.LookDirection), CameraMath.OpeningDirection) > 0.9999f,
                      "from the opening direction");
    }

    [TestMethod]
    [CoversNode("model3d-camera")]
    public void AFilesOwnViewpoint_IsWhereItOpens()
    {
        var camera = new StageCamera { Aspect = 1 };
        var authored = new ModelCameraView(new Vector3(0, 0, 20), new Vector3(0, 0, -1), Vector3.UnitY);

        camera.Show(UnitCube, authored);

        Assert.AreEqual(authored.Position, camera.Home.Position, "the authored position is kept");
        Assert.AreEqual(20, camera.Home.Distance, 1e-4, "looking at the model's centre");
    }

    [TestMethod]
    [CoversNode("model3d-reset")]
    public void Reset_ReturnsHome_AndResizingDoesNotMoveHome()
    {
        var camera = new StageCamera { Aspect = 1.5 };
        camera.Show(UnitCube, null);
        var home = camera.Home;

        camera.Orbit(40, 10);
        camera.Aspect = 0.75;
        Assert.AreEqual(home, camera.Home, "home is the opening view, kept however the window is resized");
        Assert.AreNotEqual(home, camera.Pose);

        camera.Reset();
        Assert.AreEqual(home, camera.Pose);
    }

    [TestMethod]
    [CoversNode("model3d-reset")]
    public void AGlideHome_EasesThereOverItsTime_AndLandsExactly()
    {
        var clock = new SteppedClock();
        var camera = new StageCamera(clock) { Aspect = 1.5 };
        camera.Show(UnitCube, null);
        camera.Turntable(90, 0);
        var moved = camera.Pose;

        var moves = 0;
        camera.Moved += (_, _) => moves++;
        camera.GlideHome();
        Assert.IsTrue(camera.IsGliding);
        Assert.AreEqual(moved, camera.Pose, "a glide starts where the camera is");

        clock.Advance(StageCamera.GlideTime / 2);
        Assert.IsTrue(camera.Advance(), "half-way, it has further to go");
        Assert.AreNotEqual(moved, camera.Pose);
        Assert.AreNotEqual(camera.Home, camera.Pose);

        clock.Advance(StageCamera.GlideTime);
        Assert.IsFalse(camera.Advance(), "past its time, it has landed");
        Assert.AreEqual(camera.Home, camera.Pose, "exactly home");
        Assert.IsFalse(camera.IsGliding);
        Assert.IsTrue(moves >= 3, "every step of the way tells the stage to draw");
    }

    [TestMethod]
    [CoversNode("model3d-navigate")]
    public void AMove_DuringAGlide_EndsTheGlide()
    {
        var clock = new SteppedClock();
        var camera = new StageCamera(clock) { Aspect = 1 };
        camera.Show(UnitCube, null);
        camera.Turntable(60, 0);
        camera.GlideHome();

        camera.Zoom(2);

        Assert.IsFalse(camera.IsGliding, "the hand on the mouse wins");
        clock.Advance(StageCamera.GlideTime * 2);
        var where = camera.Pose;
        Assert.IsFalse(camera.Advance());
        Assert.AreEqual(where, camera.Pose, "and the old glide does not pull the camera back");
    }

    [TestMethod]
    [CoversNode("model3d-navigate")]
    public void Dragging_SlidesTheModelWithThePointer()
    {
        var camera = new StageCamera { Aspect = 1 };
        camera.Show(UnitCube, null);
        var before = camera.Pose;
        var (right, up) = CameraMath.Frame(before);

        camera.Drag(0.1, 0);   // a tenth of the stage's height to the right

        var moved = camera.Pose.Target - before.Target;
        Assert.IsTrue(Vector3.Dot(moved, right) < 0, "the camera slides left, so the model slides right with the pointer");
        Assert.AreEqual(0, Vector3.Dot(moved, up), 1e-4, "and not up or down");
        var viewHeight = 2 * before.Distance * Math.Tan(CameraMath.VerticalFieldOfView(StageCamera.FieldOfView, 1) * Math.PI / 360);
        Assert.AreEqual(0.1 * viewHeight, moved.Length(), 1e-4, "by as far as the pointer went, on the plane it grabbed");
    }

    [TestMethod]
    [CoversNode("model3d-view-cube")]
    public void LookingAtASide_FramesTheModelFromIt()
    {
        var clock = new SteppedClock();
        var camera = new StageCamera(clock) { Aspect = 1 };
        camera.Show(UnitCube, null);

        camera.GlideToSide(Vector3.UnitY, Vector3.UnitZ);   // the Front face: looking along +Y
        clock.Advance(StageCamera.GlideTime);
        camera.Advance();

        Assert.IsTrue(Vector3.Dot(Vector3.Normalize(camera.Pose.LookDirection), Vector3.UnitY) > 0.9999f, "it looks straight at the front");
        Assert.IsTrue(Vector3.Dot(camera.Pose.UpDirection, Vector3.UnitZ) > 0.9999f, "standing on Z");
        Assert.IsTrue(Vector3.Distance(camera.Pose.Target, UnitCube.Centre) < 1e-4, "at the model");
    }
}
