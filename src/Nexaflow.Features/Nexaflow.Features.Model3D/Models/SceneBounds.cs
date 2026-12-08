using System.Numerics;

namespace Nexaflow.Features.Model3D.Models;

/// <summary>The axis-aligned box around some of a scene, in its world space. <see cref="Empty"/> holds nothing and unions as nothing.</summary>
public readonly record struct SceneBounds(Vector3 Min, Vector3 Max)
{
    public static SceneBounds Empty { get; } = new(new Vector3(float.PositiveInfinity), new Vector3(float.NegativeInfinity));

    public bool IsEmpty => Min.X > Max.X || Min.Y > Max.Y || Min.Z > Max.Z;

    public Vector3 Centre => IsEmpty ? Vector3.Zero : (Min + Max) / 2;

    /// <summary>Its extent along each axis; zero when empty.</summary>
    public Vector3 Size => IsEmpty ? Vector3.Zero : Max - Min;

    /// <summary>Half its diagonal: the radius of the sphere through its corners, which framing fits to the view.</summary>
    public float Radius => Size.Length() / 2;

    public SceneBounds Include(Vector3 point) => IsEmpty ? new(point, point) : new(Vector3.Min(Min, point), Vector3.Max(Max, point));

    public SceneBounds Union(SceneBounds other) =>
        other.IsEmpty ? this : IsEmpty ? other : new(Vector3.Min(Min, other.Min), Vector3.Max(Max, other.Max));
}
