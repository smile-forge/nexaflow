namespace Nexaflow.Features.Dicom.Models;

/// <summary>
/// A point on an image in its source pixels: across from the left edge, down from the top. Annotations are held in these, so they
/// stay on their own pixels however far the image is zoomed or panned.
/// </summary>
public readonly record struct ImagePoint(double X, double Y)
{
    /// <summary>The point halfway between <paramref name="a"/> and <paramref name="b"/> — where a length's label sits.</summary>
    public static ImagePoint Midway(ImagePoint a, ImagePoint b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);
}
