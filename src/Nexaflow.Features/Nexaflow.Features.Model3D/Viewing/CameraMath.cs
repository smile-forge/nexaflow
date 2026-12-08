using System.Numerics;
using Nexaflow.Features.Model3D.Loaders;
using Nexaflow.Features.Model3D.Models;

namespace Nexaflow.Features.Model3D.Viewing;

/// <summary>A perspective camera's placement, independent of any viewport: where it is, the vector to the point it looks at, and its up.</summary>
/// <remarks>The look vector's length is the distance to that point, so <c>Position + LookDirection</c> is what the camera turns about.</remarks>
public readonly record struct CameraPose(Vector3 Position, Vector3 LookDirection, Vector3 UpDirection)
{
    /// <summary>The point the camera looks at and turns about.</summary>
    public Vector3 Target => Position + LookDirection;

    public float Distance => LookDirection.Length();
}

/// <summary>
/// The camera moves behind the stage: the mouse's turntable, turn and pan, and the orbit / roll / zoom / pan the assistant drives, the
/// framing of a model and the glide between two views. Each is a pure <see cref="CameraPose"/> → <see cref="CameraPose"/> function, so
/// it can be asserted without a live viewport.
/// </summary>
public static class CameraMath
{
    /// <summary>The model's up: the turntable spins about it, and a view seen from the front stands on it.</summary>
    public static readonly Vector3 ModelUp = Vector3.UnitZ;

    /// <summary>Where an opening view looks from, toward the model: above and in front of it, a little to the side.</summary>
    public static readonly Vector3 OpeningDirection = Vector3.Normalize(new Vector3(-2, -16, -20));

    private const float Epsilon = 1e-6f;

    /// <summary>Orbits about the look-at point: yaw about the camera's own up, pitch about its right vector.</summary>
    public static CameraPose Orbit(CameraPose pose, double yawDegrees, double pitchDegrees)
    {
        var up = Normalize(pose.UpDirection, Vector3.UnitY);
        var right = Normalize(Vector3.Cross(pose.LookDirection, up), Vector3.UnitX);
        var rotation = Quaternion.CreateFromAxisAngle(up, Radians(yawDegrees)) * Quaternion.CreateFromAxisAngle(right, Radians(pitchDegrees));
        return RotateAboutTarget(pose, rotation);
    }

    /// <summary>
    /// The mouse's turntable: yaw spins the model about <see cref="ModelUp"/> (blue, Z), pitch tilts it about the camera's right (toward
    /// red, X). The camera's up turns with it, so the model never rolls.
    /// </summary>
    public static CameraPose Turntable(CameraPose pose, double yawDegrees, double pitchDegrees)
    {
        var right = Normalize(Vector3.Cross(pose.LookDirection, pose.UpDirection), Vector3.UnitX);
        var rotation = Quaternion.CreateFromAxisAngle(ModelUp, Radians(yawDegrees)) * Quaternion.CreateFromAxisAngle(right, Radians(pitchDegrees));
        return RotateAboutTarget(pose, rotation);
    }

    /// <summary>
    /// Turns the model about the world-up (green / Y) axis: the rotation the Z-up turntable doesn't expose, and what Alt + right-drag
    /// performs.
    /// </summary>
    public static CameraPose TurnAboutWorldUp(CameraPose pose, double degrees) =>
        RotateAboutTarget(pose, Quaternion.CreateFromAxisAngle(Vector3.UnitY, Radians(degrees)));

    /// <summary>Rolls about the line of sight; positive degrees look clockwise to the viewer.</summary>
    public static CameraPose Roll(CameraPose pose, double degrees)
    {
        if (pose.LookDirection.LengthSquared() < Epsilon) return pose;
        var rotation = Quaternion.CreateFromAxisAngle(Vector3.Normalize(pose.LookDirection), Radians(-degrees));
        return pose with { UpDirection = Vector3.Transform(pose.UpDirection, rotation) };
    }

    /// <summary>Zooms toward the look-at point: a factor above 1 moves in, between 0 and 1 moves out.</summary>
    public static CameraPose Zoom(CameraPose pose, double factor)
    {
        if (factor <= 0) return pose;
        var look = pose.LookDirection / (float)factor;   // factor > 1 → shorter look vector → closer
        return pose with { Position = pose.Target - look, LookDirection = look };
    }

    /// <summary>
    /// Zooms toward a point on the plane the camera looks at, rather than its middle: the point under the pointer stays under it. The
    /// point is given in the view's own measure, as fractions of the half-width and half-height from the middle (right and up positive).
    /// </summary>
    public static CameraPose ZoomToward(CameraPose pose, double factor, double fromMiddleX, double fromMiddleY, double fieldOfViewDegrees, double aspect)
    {
        if (factor <= 0) return pose;
        var (right, up) = Frame(pose);
        var halfHeight = pose.Distance * MathF.Tan(Radians(VerticalFieldOfView(fieldOfViewDegrees, aspect)) / 2);
        var under = pose.Target + (right * (float)(fromMiddleX * halfHeight * aspect)) + (up * (float)(fromMiddleY * halfHeight));

        var target = under + ((pose.Target - under) / (float)factor);
        var look = pose.LookDirection / (float)factor;
        return pose with { Position = target - look, LookDirection = look };
    }

    /// <summary>
    /// Pans across the view plane by signed fractions of the current distance (dx right, dy up). The look vector is unchanged, so this
    /// slides the frame rather than turning it.
    /// </summary>
    public static CameraPose Pan(CameraPose pose, double dx, double dy)
    {
        var right = Vector3.Cross(pose.LookDirection, pose.UpDirection);
        if (right.LengthSquared() < Epsilon) return pose;
        var (r, u) = Frame(pose);
        var distance = pose.Distance;
        return pose with { Position = pose.Position + (r * (float)(dx * distance)) + (u * (float)(dy * distance)) };
    }

    /// <summary>
    /// Fits the model to the view from the given direction: the camera stands back far enough for the sphere around the bounds to fill
    /// the narrower of the view's two fields of view, aimed at the model's centre.
    /// </summary>
    public static CameraPose FrameBounds(SceneBounds bounds, Vector3 direction, Vector3 up, double fieldOfViewDegrees, double aspect)
    {
        var look = Normalize(direction, OpeningDirection);
        var radius = bounds.IsEmpty ? 1f : Math.Max(bounds.Radius, 1e-3f);
        var horizontal = Radians(fieldOfViewDegrees);
        var vertical = Radians(VerticalFieldOfView(fieldOfViewDegrees, aspect));
        var distance = radius / MathF.Tan(Math.Min(horizontal, vertical) / 2);
        var centre = bounds.Centre;
        return new CameraPose(centre - (look * distance), look * distance, StandingUp(look, up));
    }

    /// <summary>
    /// Turns a file's authored viewpoint into a usable pose. The file gives a position and a direction but no distance, so the framing
    /// distance comes from the model bounds: the camera aims at the model centre. Null when the authored direction is degenerate, so the
    /// caller frames the bounds instead.
    /// </summary>
    public static CameraPose? FrameAuthoredView(ModelCameraView view, SceneBounds bounds)
    {
        if (view.LookDirection.LengthSquared() < Epsilon) return null;
        var look = Vector3.Normalize(view.LookDirection);

        var distance = 1f;
        if (!bounds.IsEmpty)
        {
            var projected = Vector3.Dot(bounds.Centre - view.Position, look);
            distance = projected > 1e-3f ? projected : (bounds.Centre - view.Position).Length();
        }

        return new CameraPose(view.Position, look * Math.Max(distance, 1e-3f), view.UpDirection);
    }

    /// <summary>
    /// The pose a glide has reached after <paramref name="progress"/> (0 to 1) of the way from <paramref name="from"/> to
    /// <paramref name="to"/>: the look-at point slides, the distance scales evenly, and the view turns along the shortest arc, so the
    /// model neither lurches nor swells on the way.
    /// </summary>
    public static CameraPose Blend(CameraPose from, CameraPose to, double progress)
    {
        var t = (float)Math.Clamp(progress, 0, 1);
        if (t <= 0) return from;
        if (t >= 1) return to;

        var target = Vector3.Lerp(from.Target, to.Target, t);
        var distance = MathF.Exp(float.Lerp(MathF.Log(Math.Max(from.Distance, Epsilon)), MathF.Log(Math.Max(to.Distance, Epsilon)), t));
        var turn = Quaternion.Slerp(Orientation(from), Orientation(to), t);

        var look = Vector3.Transform(-Vector3.UnitZ, turn) * distance;
        var up = Vector3.Transform(Vector3.UnitY, turn);
        return new CameraPose(target - look, look, up);
    }

    /// <summary>The camera's right and true up, both unit length and square to the line of sight.</summary>
    public static (Vector3 Right, Vector3 Up) Frame(CameraPose pose)
    {
        var right = Normalize(Vector3.Cross(pose.LookDirection, pose.UpDirection), Vector3.UnitX);
        var up = Normalize(Vector3.Cross(right, pose.LookDirection), Vector3.UnitY);
        return (right, up);
    }

    /// <summary>The vertical field of view of a view whose horizontal one is <paramref name="fieldOfViewDegrees"/>.</summary>
    public static double VerticalFieldOfView(double fieldOfViewDegrees, double aspect)
    {
        var halfWidth = Math.Tan(fieldOfViewDegrees * Math.PI / 360);
        return Math.Atan(halfWidth / Math.Max(aspect, 1e-6)) * 360 / Math.PI;
    }

    /// <summary>The rotation that takes the camera's own axes (looking down -Z, Y up) to the pose's.</summary>
    private static Quaternion Orientation(CameraPose pose)
    {
        var (right, up) = Frame(pose);
        var back = -Vector3.Normalize(pose.LookDirection);
        var basis = new Matrix4x4(
            right.X, right.Y, right.Z, 0,
            up.X, up.Y, up.Z, 0,
            back.X, back.Y, back.Z, 0,
            0, 0, 0, 1);
        return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(basis));
    }

    /// <summary>An up square to the line of sight, leaning toward <paramref name="preferred"/>; any square one when they are parallel.</summary>
    private static Vector3 StandingUp(Vector3 look, Vector3 preferred)
    {
        var right = Vector3.Cross(look, preferred);
        if (right.LengthSquared() < Epsilon) right = Vector3.Cross(look, Math.Abs(look.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
        return Vector3.Normalize(Vector3.Cross(Vector3.Normalize(right), look));
    }

    // Rotates the camera around its look-at point, carrying the up vector with it.
    private static CameraPose RotateAboutTarget(CameraPose pose, Quaternion rotation)
    {
        var target = pose.Target;
        var position = target + Vector3.Transform(pose.Position - target, rotation);
        return new CameraPose(position, target - position, Vector3.Transform(pose.UpDirection, rotation));
    }

    private static Vector3 Normalize(Vector3 v, Vector3 fallback) => v.LengthSquared() < Epsilon * Epsilon ? fallback : Vector3.Normalize(v);

    private static float Radians(double degrees) => (float)(degrees * Math.PI / 180);
}
