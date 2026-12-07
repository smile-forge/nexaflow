namespace Nexaflow.Interaction.Viewport;

/// <summary>The extent of everything laid out on a pan/zoom canvas, in canvas coordinates.</summary>
public readonly record struct CanvasBounds(double MinX, double MinY, double MaxX, double MaxY)
{
    public double Width  => MaxX - MinX;
    public double Height => MaxY - MinY;
}

/// <summary>
/// Where a pan/zoom view stands: the content drawn at <see cref="Scale"/> and moved by (<see cref="X"/>, <see cref="Y"/>) in
/// viewport units, so a canvas point p lands at p × Scale + (X, Y). A zero scale is no view at all: what a fit answers before
/// the viewport has been measured.
/// </summary>
public readonly record struct PanZoomView(double Scale, double X, double Y);

/// <summary>
/// The frozen canvas→overview mapping for one paint. <see cref="PanZoomGeometry.MiniMap"/> produces it and
/// <see cref="PanZoomGeometry.CentreAt"/> inverts it, so a drag reads the same mapping the boxes were drawn with rather than one
/// that shifts under the pointer.
/// </summary>
public readonly record struct MiniMapMapping(
    double Scale, double OffX, double OffY, double MinX, double MinY,
    double ViewLeft, double ViewTop, double ViewWidth, double ViewHeight);

/// <summary>
/// The arithmetic of a view that pans and zooms what it shows — content bounds, fit, cursor-anchored zoom, centring, revealing
/// a part, and the overview's mapping and its inverse. None of it needs a rendered surface to be true, so it is said here, in no
/// toolkit, once: the pan/zoom surface draws with it and a view-model that keeps a view of its own (a board remembering where
/// its reader was) reckons with the same rules.
/// <para>
/// The rules it holds: zooming keeps the point under the cursor still, and a refused zoom does not still pan; a fit letterboxes
/// and centres, and an unmeasured viewport yields no view rather than an infinite one; the overview appears only when something
/// is off screen, every box drawn on it lands inside it, and a press on it centres the view on that point.
/// </para>
/// </summary>
public static class PanZoomGeometry
{
    /// <summary>The union of every item's footprint, or null when there is nothing laid out.</summary>
    public static CanvasBounds? Bounds(IEnumerable<(double X, double Y, double Width, double Height)> items)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        var any = false;

        foreach (var (x, y, w, h) in items)
        {
            any = true;
            minX = Math.Min(minX, x);
            minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x + w);
            maxY = Math.Max(maxY, y + h);
        }

        return any ? new CanvasBounds(minX, minY, maxX, maxY) : null;
    }

    /// <summary>
    /// <paramref name="content"/> scaled to sit wholly inside the viewport and centred, the scale held to
    /// <paramref name="minScale"/>…<paramref name="maxScale"/>. Content that starts somewhere other than the origin — a board
    /// whose notes all sit at x=2000 — is pulled back by its own corner. An unmeasured viewport, or nothing to fit, yields a zero
    /// scale: the caller leaves its view alone and tries again once layout has run.
    /// </summary>
    public static PanZoomView Fit(CanvasBounds content, double viewW, double viewH,
                                  double minScale = 0.0001, double maxScale = double.MaxValue)
    {
        if (content.Width <= 0 || content.Height <= 0 || viewW <= 0 || viewH <= 0) return default;

        var fitted = Math.Min(viewW / content.Width, viewH / content.Height);
        if (fitted <= 0 || double.IsNaN(fitted) || double.IsInfinity(fitted)) fitted = 1;

        var scale = Math.Clamp(fitted, minScale, maxScale);
        return new PanZoomView(scale,
                               (viewW - content.Width  * scale) / 2 - content.MinX * scale,
                               (viewH - content.Height * scale) / 2 - content.MinY * scale);
    }

    /// <summary>
    /// Zoom by <paramref name="factor"/> anchored at (<paramref name="px"/>, <paramref name="py"/>) in viewport units: the canvas
    /// point under the pointer stays under the pointer. The scale is clamped, and the translation follows whatever clamping
    /// actually applied — so a refused zoom does not still pan.
    /// </summary>
    public static PanZoomView ZoomAt(PanZoomView view, double px, double py, double factor, double minScale, double maxScale)
    {
        if (view.Scale <= 0 || factor <= 0 || double.IsNaN(factor) || double.IsInfinity(factor)) return view;

        var scale   = Math.Clamp(view.Scale * factor, minScale, maxScale);
        var applied = scale / view.Scale;
        return new PanZoomView(scale, px - (px - view.X) * applied, py - (py - view.Y) * applied);
    }

    /// <summary>
    /// The view <paramref name="progress"/> of the way (0…1) from <paramref name="from"/> to <paramref name="to"/>, moving as one
    /// steady zoom about the point the two views share — the pointer a wheel zoomed about stays under it all the way — with the
    /// scale changing by the same ratio each step rather than the same amount, so zooming in and zooming out look alike. Two views
    /// at one scale share no such point: between them the view slides straight.
    /// </summary>
    public static PanZoomView Glide(PanZoomView from, PanZoomView to, double progress)
    {
        if (progress <= 0 || from.Scale <= 0) return from;
        if (progress >= 1 || to.Scale <= 0) return to;

        if (Math.Abs(to.Scale - from.Scale) <= 1e-9 * Math.Max(from.Scale, to.Scale))
            return new PanZoomView(from.Scale + (to.Scale - from.Scale) * progress,
                                   from.X + (to.X - from.X) * progress,
                                   from.Y + (to.Y - from.Y) * progress);

        // The viewport point both views draw the same content point at: (p − x0) / s0 = (p − x1) / s1.
        var px = (to.X * from.Scale - from.X * to.Scale) / (from.Scale - to.Scale);
        var py = (to.Y * from.Scale - from.Y * to.Scale) / (from.Scale - to.Scale);
        var scale = from.Scale * Math.Pow(to.Scale / from.Scale, progress);
        var grown = scale / from.Scale;
        return new PanZoomView(scale, px - (px - from.X) * grown, py - (py - from.Y) * grown);
    }

    /// <summary>The view, at scale 1, that centres the whole content in a viewport.</summary>
    public static PanZoomView CentreOn(CanvasBounds content, double viewW, double viewH) =>
        new(1, (viewW - content.Width) / 2 - content.MinX, (viewH - content.Height) / 2 - content.MinY);

    /// <summary>
    /// The view moved the least that puts <paramref name="part"/> on screen, the zoom untouched — for content that has grown
    /// somewhere the reader asked it to. Along each axis it stays put where the part is already shown, shows the part's near edge
    /// where it is too long to fit, and is otherwise nudged by however much was hanging off the end.
    /// </summary>
    public static PanZoomView Reveal(PanZoomView view, CanvasBounds part, double viewW, double viewH)
    {
        if (view.Scale <= 0 || part.Width <= 0 || part.Height <= 0) return view;

        return view with
        {
            X = Shifted(view.X, part.MinX * view.Scale, part.MaxX * view.Scale, viewW),
            Y = Shifted(view.Y, part.MinY * view.Scale, part.MaxY * view.Scale, viewH),
        };
    }

    private static double Shifted(double at, double from, double to, double room)
    {
        if (from + at >= 0 && to + at <= room) return at;
        if (to - from >= room) return -from;

        return from + at < 0 ? -from : room - to;
    }

    /// <summary>
    /// The overview's mapping for <paramref name="view"/>, or null when the whole canvas is already on screen (there is nowhere
    /// to navigate to) or the viewport or the overview is not laid out yet.
    /// </summary>
    public static MiniMapMapping? MiniMap(CanvasBounds content, PanZoomView view, double viewW, double viewH, double mmW, double mmH)
    {
        if (view.Scale <= 0 || viewW <= 0 || viewH <= 0 || mmW <= 0 || mmH <= 0) return null;

        // The viewport rectangle, in canvas coordinates.
        double viewLeft = -view.X / view.Scale, viewTop = -view.Y / view.Scale;
        double viewRight = viewLeft + viewW / view.Scale, viewBottom = viewTop + viewH / view.Scale;

        if (content.MinX >= viewLeft && content.MinY >= viewTop &&
            content.MaxX <= viewRight && content.MaxY <= viewBottom) return null;

        double minX = Math.Min(content.MinX, viewLeft), minY = Math.Min(content.MinY, viewTop);
        double maxX = Math.Max(content.MaxX, viewRight), maxY = Math.Max(content.MaxY, viewBottom);
        double w = maxX - minX, h = maxY - minY;
        if (w <= 0 || h <= 0) return null;

        var mmScale = Math.Min(mmW / w, mmH / h);
        return new MiniMapMapping(
            mmScale, (mmW - w * mmScale) / 2, (mmH - h * mmScale) / 2, minX, minY,
            viewLeft, viewTop, viewRight - viewLeft, viewBottom - viewTop);
    }

    /// <summary>
    /// Where a canvas rectangle sits on the overview. <paramref name="minSize"/> keeps a box that would scale to nothing still
    /// visible — and, for the viewport's box, still grabbable.
    /// </summary>
    public static (double X, double Y, double W, double H) Box(
        MiniMapMapping m, double x, double y, double w, double h, double minSize) =>
        (m.OffX + (x - m.MinX) * m.Scale, m.OffY + (y - m.MinY) * m.Scale,
         Math.Max(minSize, w * m.Scale), Math.Max(minSize, h * m.Scale));

    /// <summary>Where the viewport's own box sits on the overview the mapping was made for.</summary>
    public static (double X, double Y, double W, double H) ViewportBox(MiniMapMapping m, double minSize = 4) =>
        Box(m, m.ViewLeft, m.ViewTop, m.ViewWidth, m.ViewHeight, minSize);

    /// <summary>
    /// Inverts the mapping: a point on the overview becomes the view, at <paramref name="scale"/>, that centres the viewport on
    /// the canvas point drawn there. The live scale sizes the viewport, so a drag does not drift with the zoom it was drawn at.
    /// </summary>
    public static PanZoomView CentreAt(MiniMapMapping m, double mmX, double mmY, double scale, double viewW, double viewH)
    {
        if (m.Scale <= 0 || scale <= 0) return new PanZoomView(scale, -m.ViewLeft * scale, -m.ViewTop * scale);

        var canvasX  = m.MinX + (mmX - m.OffX) / m.Scale;
        var canvasY  = m.MinY + (mmY - m.OffY) / m.Scale;
        var viewLeft = canvasX - viewW / scale / 2;
        var viewTop  = canvasY - viewH / scale / 2;

        return new PanZoomView(scale, -viewLeft * scale, -viewTop * scale);
    }
}
