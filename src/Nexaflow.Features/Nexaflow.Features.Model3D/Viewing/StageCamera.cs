using System.Numerics;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;

namespace Nexaflow.Features.Model3D.Viewing;

/// <summary>
/// The camera the stage looks through, as state of its own: where it stands (<see cref="Pose"/>), the opening view it returns to
/// (<see cref="Home"/>), and the glide under way between two views. Every move, whether from the mouse, the keys, the view cube or the
/// assistant's tools, is a call here, and the stage draws whatever pose it holds when <see cref="Moved"/> says it changed. It knows nothing
/// of any toolkit. The one thing it needs from the view is the shape of the stage (<see cref="Aspect"/>), because framing a model fits it
/// to the narrower field of view.
/// </summary>
public sealed class StageCamera
{
    /// <summary>The horizontal field of view, in degrees.</summary>
    public const double FieldOfView = 45;

    /// <summary>How long a glide from one view to another takes.</summary>
    public static readonly TimeSpan GlideTime = TimeSpan.FromMilliseconds(320);

    private readonly TimeProvider _clock;
    private readonly long _origin;
    private SceneBounds _bounds = SceneBounds.Empty;
    private ModelCameraView? _authored;
    private bool _hasScene;
    private double _aspect;
    private Glide? _glide;

    /// <param name="clock">What glides are timed by; the system's own clock unless a test steps one.</param>
    public StageCamera(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _origin = _clock.GetTimestamp();
    }

    /// <summary>Where the camera stands now.</summary>
    public CameraPose Pose { get; private set; } = new(new Vector3(0, 0, 10), new Vector3(0, 0, -10), Vector3.UnitY);

    /// <summary>The opening view: the file's authored camera, or the model framed from <see cref="CameraMath.OpeningDirection"/>.</summary>
    public CameraPose Home { get; private set; }

    /// <summary>True once the opening view is known: a model has arrived and the stage has a shape. Until then nothing moves the camera.</summary>
    public bool HasHome { get; private set; }

    /// <summary>True while the camera glides between two views; the stage asks for frames until it lands.</summary>
    public bool IsGliding => _glide is not null;

    /// <summary>The model the camera frames.</summary>
    public SceneBounds Bounds => _bounds;

    /// <summary>The pose changed, or a glide started: the stage should draw again.</summary>
    public event EventHandler? Moved;

    /// <summary>
    /// The stage's width over its height. The opening view is framed the first time both this and the model are known; a later change
    /// keeps the camera where it is, as resizing a window does.
    /// </summary>
    public double Aspect
    {
        get => _aspect > 0 ? _aspect : 4.0 / 3;
        set
        {
            if (!(value > 0) || double.IsInfinity(value) || value == _aspect) return;
            _aspect = value;
            SettleHome();
            Moved?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Takes the model the camera frames, and the file's own viewpoint if it has one.</summary>
    public void Show(SceneBounds bounds, ModelCameraView? authored)
    {
        _bounds = bounds;
        _authored = authored;
        _hasScene = true;
        HasHome = false;
        SettleHome();
        Moved?.Invoke(this, EventArgs.Empty);
    }

    // ── Moves: each lands at once, ending any glide ────────────────────────────────────────────────

    public void MoveTo(CameraPose pose)
    {
        _glide = null;
        Pose = pose;
        Moved?.Invoke(this, EventArgs.Empty);
    }

    public void Reset() => MoveTo(Home);

    /// <summary>Lands at once on the model seen along <paramref name="direction"/> (from the camera toward the model), standing on <paramref name="up"/> - where <see cref="GlideToSide"/> ends.</summary>
    public void LookAtSide(Vector3 direction, Vector3 up) => MoveTo(CameraMath.FrameBounds(_bounds, direction, up, FieldOfView, Aspect));

    public void Orbit(double yawDegrees, double pitchDegrees) => MoveTo(CameraMath.Orbit(Pose, yawDegrees, pitchDegrees));

    public void Turntable(double yawDegrees, double pitchDegrees) => MoveTo(CameraMath.Turntable(Pose, yawDegrees, pitchDegrees));

    public void Turn(double degrees) => MoveTo(CameraMath.TurnAboutWorldUp(Pose, degrees));

    public void Roll(double degrees) => MoveTo(CameraMath.Roll(Pose, degrees));

    public void Zoom(double factor) => MoveTo(CameraMath.Zoom(Pose, factor));

    /// <summary>Zooms keeping the point under the pointer still; the point is in fractions of the half-view from the middle, up positive.</summary>
    public void ZoomToward(double factor, double fromMiddleX, double fromMiddleY) =>
        MoveTo(CameraMath.ZoomToward(Pose, factor, fromMiddleX, fromMiddleY, FieldOfView, Aspect));

    /// <summary>Pans by fractions of the viewing distance, right and up.</summary>
    public void Pan(double dx, double dy) => MoveTo(CameraMath.Pan(Pose, dx, dy));

    /// <summary>
    /// Slides the model with the pointer: <paramref name="dx"/> and <paramref name="dy"/> are how far it moved, as fractions of the stage's
    /// height (right and down positive), so the point grabbed on the look-at plane stays under it.
    /// </summary>
    public void Drag(double dx, double dy)
    {
        var viewHeight = 2 * Pose.Distance * Math.Tan(CameraMath.VerticalFieldOfView(FieldOfView, Aspect) * Math.PI / 360);
        var distance = Math.Max(Pose.Distance, 1e-6);
        MoveTo(CameraMath.Pan(Pose, -dx * viewHeight / distance, dy * viewHeight / distance));
    }

    // ── Glides: the camera eases to a view over GlideTime, advanced by the stage's frames ──────────

    /// <summary>Starts gliding home from wherever the camera is.</summary>
    public void GlideHome() => GlideTo(Home);

    /// <summary>Starts gliding to the model seen along <paramref name="direction"/> (from the camera toward the model), standing on <paramref name="up"/>.</summary>
    public void GlideToSide(Vector3 direction, Vector3 up) =>
        GlideTo(CameraMath.FrameBounds(_bounds, direction, up, FieldOfView, Aspect));

    public void GlideTo(CameraPose target)
    {
        if (!HasHome) return;
        _glide = new Glide(Pose, target, Now);
        Moved?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Moves a glide on to where it has reached by now; true while it still has further to go.</summary>
    public bool Advance()
    {
        if (_glide is not { } glide) return false;

        var progress = (Now - glide.Started).TotalMilliseconds / GlideTime.TotalMilliseconds;
        if (progress >= 1)
        {
            _glide = null;
            Pose = glide.To;
            Moved?.Invoke(this, EventArgs.Empty);
            return false;
        }

        var eased = 1 - Math.Pow(1 - Math.Max(progress, 0), 3);   // ease out: quick away, gentle landing
        Pose = CameraMath.Blend(glide.From, glide.To, eased);
        Moved?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void SettleHome()
    {
        if (HasHome || !_hasScene || _aspect <= 0) return;

        Home = _authored is { } authored && CameraMath.FrameAuthoredView(authored, _bounds) is { } framed
            ? framed
            : CameraMath.FrameBounds(_bounds, CameraMath.OpeningDirection, CameraMath.ModelUp, FieldOfView, Aspect);
        HasHome = true;
        _glide = null;
        Pose = Home;
    }

    private TimeSpan Now => _clock.GetElapsedTime(_origin);

    private sealed record Glide(CameraPose From, CameraPose To, TimeSpan Started);
}
