using Avalonia;
using Nexaflow.Interaction.Viewport;

namespace Nexaflow.Visuals.Avalonia.Common.Viewport;

/// <summary>
/// Fit, natural size and cursor-anchored zoom for a view that owns its transform as one <see cref="Matrix"/> — one that draws an
/// overlay in screen space, so its strokes stay one width at any zoom, and has to map a screen point back to the content to place
/// what is drawn on it. The rules are <see cref="PanZoomGeometry"/>'s; this is them said as a matrix. A view that is a window onto
/// content, with an overview and the zoom chips, is a <see cref="PanZoomSurface"/> instead.
/// </summary>
public static class ViewportFit
{
    /// <summary>
    /// The content scaled to sit wholly inside the viewport and centred. An unmeasured viewport (either extent still zero during
    /// first layout) yields the identity, so the caller can try again once layout has run.
    /// </summary>
    public static Matrix Fit(double contentW, double contentH, double viewW, double viewH)
    {
        var fitted = PanZoomGeometry.Fit(new CanvasBounds(0, 0, contentW, contentH), viewW, viewH);
        return fitted.Scale <= 0 ? Matrix.Identity : new Matrix(fitted.Scale, 0, 0, fitted.Scale, fitted.X, fitted.Y);
    }

    /// <summary>
    /// The content at its natural size, centred. For content larger than the viewport the offsets go negative on purpose: a host
    /// that keeps natural size and clips is showing a true 1:1, where clamping here would show a scaled crop while claiming 1:1.
    /// </summary>
    public static Matrix ActualSize(double contentW, double contentH, double viewW, double viewH)
    {
        if (contentW <= 0 || contentH <= 0) return Matrix.Identity;
        return Matrix.CreateTranslation((viewW - contentW) / 2, (viewH - contentH) / 2);
    }

    /// <summary>
    /// Zooms about a point in screen space: the point is pulled to the origin, scaled and pushed back, so whatever was under the
    /// cursor is still under it afterwards.
    /// </summary>
    public static Matrix ZoomAt(Matrix view, Point anchor, double factor)
    {
        if (factor <= 0 || double.IsNaN(factor) || double.IsInfinity(factor)) return view;
        return view * Matrix.CreateTranslation(-anchor.X, -anchor.Y) * Matrix.CreateScale(factor, factor)
                    * Matrix.CreateTranslation(anchor.X, anchor.Y);
    }

    /// <summary>A screen point back in content coordinates; the point itself for a transform that has no inverse.</summary>
    public static Point ToContent(Matrix view, Point screen) =>
        view.TryInvert(out var inverse) ? inverse.Transform(screen) : screen;
}
