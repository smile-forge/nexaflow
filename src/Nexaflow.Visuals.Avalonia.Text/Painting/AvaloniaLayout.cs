using Avalonia;
using Nexaflow.Markdown.Layout;
using SkiaSharp;

namespace Nexaflow.Visuals.Avalonia.Text.Painting;

/// <summary>
/// The renderer-free layout's values said in Avalonia's terms and Skia's, and back. Avalonia's rectangle has no empty one, so
/// an empty layout rectangle stays a layout rectangle until something is drawn in it, and is said as nothing there.
/// </summary>
public static class AvaloniaLayout
{
    public static Rect ToAvalonia(this LayoutRect rect) => rect.IsEmpty ? default : new Rect(rect.X, rect.Y, rect.Width, rect.Height);

    public static LayoutRect ToLayout(this Rect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);

    public static Size ToAvalonia(this LayoutSize size) => new(size.Width, size.Height);

    public static LayoutSize ToLayout(this Size size) => new(size.Width, size.Height);

    public static Point ToAvalonia(this LayoutPoint point) => new(point.X, point.Y);

    public static LayoutPoint ToLayout(this Point point) => new(point.X, point.Y);

    public static Vector ToAvalonia(this LayoutVector vector) => new(vector.X, vector.Y);

    public static LayoutVector ToLayout(this Vector vector) => new(vector.X, vector.Y);

    public static Matrix ToAvalonia(this LayoutMatrix matrix) =>
        new(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.OffsetX, matrix.OffsetY);

    public static LayoutMatrix ToLayout(this Matrix matrix) => new(matrix.M11, matrix.M12, matrix.M21, matrix.M22, matrix.M31, matrix.M32);

    public static SKMatrix ToSkia(this LayoutMatrix matrix) =>
        new((float)matrix.M11, (float)matrix.M21, (float)matrix.OffsetX, (float)matrix.M12, (float)matrix.M22, (float)matrix.OffsetY, 0, 0, 1);

    /// <summary>An Avalonia matrix as Skia's, its terms rounded to single precision only here.</summary>
    public static SKMatrix ToSkia(this Matrix matrix) =>
        new((float)matrix.M11, (float)matrix.M21, (float)matrix.M31, (float)matrix.M12, (float)matrix.M22, (float)matrix.M32, (float)matrix.M13, (float)matrix.M23, (float)matrix.M33);

    public static SKPoint ToSkia(this LayoutPoint point) => new((float)point.X, (float)point.Y);

    public static SKRect ToSkia(this LayoutRect rect) => new((float)rect.Left, (float)rect.Top, (float)rect.Right, (float)rect.Bottom);

    public static LayoutRect ToLayout(this SKRect rect) => new(rect.Left, rect.Top, rect.Width, rect.Height);
}
