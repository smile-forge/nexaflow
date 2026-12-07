using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering;
using Avalonia.Threading;
using Nexaflow.Features.Common;
using Nexaflow.Features.Images.Editing.Recipe;
using Nexaflow.Features.Images.Editing.Rendering;
using Nexaflow.Features.Images.Editing.SceneDepth;
using Nexaflow.Features.Images.Editing.Selection;
using Nexaflow.Features.Images.ViewModels;
using SkiaSharp;
using Avalonia.Media.Immutable;

namespace Nexaflow.Features.Images.Views;

/// <summary>
/// The editing chrome over the picture — never part of what is saved: the crop frame with its handles, the outside
/// dimmed and a rule-of-thirds grid; a fine grid while straightening; the level line being drawn; the markup
/// selection; what is selected for Cut out and Erase, with marching ants round it, and the marquee or lasso being drawn.
/// It is also where the pointer is read, in the picture's layout coordinates, and handed to the editor: crop drags as they
/// are, markup, picks and drawn shapes mapped back to source pixels.
/// </summary>
/// <remarks>
/// It sits inside the pan/zoom surface beside the picture, so it scales with it; lines and handles are drawn at
/// <see cref="Zoom"/>'s inverse to keep one size on screen. A press it does not want (outside the frame, on nothing
/// selectable) is left unhandled, and the surface pans.
/// </remarks>
public sealed class EditOverlay : Control, ICustomHitTest
{
    private const double HandleSize = 9, GrabReach = 12, HitReach = 6, StrokeStep = 1.5, DimOpacity = 0.55, DragReach = 4, MarkerSize = 9, AntDash = 4;

    /// <summary>How strongly what the cut-out tool picks is tinted, of 255.</summary>
    private const byte TintAlpha = 110;

    /// <summary>The ants walk one dash and its gap in this long.</summary>
    private static readonly TimeSpan AntLap = TimeSpan.FromSeconds(0.8);

    private static readonly Cursor Arrow = new(StandardCursorType.Arrow), Cross = new(StandardCursorType.Cross), Move = new(StandardCursorType.SizeAll),
                                   IBeam = new(StandardCursorType.Ibeam), NorthWestSouthEast = new(StandardCursorType.TopLeftCorner),
                                   NorthEastSouthWest = new(StandardCursorType.TopRightCorner), WestEast = new(StandardCursorType.SizeWestEast),
                                   NorthSouth = new(StandardCursorType.SizeNorthSouth);

    private ArtistViewModel? _viewer;
    private Gesture _gesture;
    private Point _levelFrom, _levelTo;
    private double _zoom = 1;
    private bool _alignmentGrid;
    private Point _cutFrom, _cutTo;
    private bool _cutDragging;
    private RegionSelection? _tintFor;
    private Bitmap? _tint;
    private KeyModifiers _keys;

    private enum Gesture { None, Crop, Level, Markup, CutOut, Erase, Marquee, Lasso, FocusPress }

    // A marquee or freehand lasso being drawn: where it began, where the pointer is, the keys held as it began and the mode
    // they gave it; the freehand outline so far, in the photo's pixels.
    private Point _regionFrom, _regionTo;
    private KeyModifiers _regionHeld;
    private RegionMode _regionMode;
    private readonly List<MarkupPoint> _freehand = [];

    // The outline of what is selected, made once for each selection and place on the canvas.
    private (RegionSelection Shown, SKMatrix ToCanvas)? _outlineFor;
    private Geometry? _outline;

    // The ants' dashes, walking only while there is an outline to walk.
    private readonly DispatcherTimer _antsWalk;
    private DateTime _antsFrom;
    private double _antsOffset;
    private bool _marching;

    // Where the pointer is over the photo while the Erase tool brushes, for the brush's outline.
    private Point? _brushAt;

    // Where the pointer is while a polygon is being drawn, for the edge to it.
    private Point? _pointer;

    public EditOverlay()
    {
        Focusable = false;
        _antsWalk = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Render, (_, _) =>
        {
            _antsOffset = -2 * AntDash * ((DateTime.UtcNow - _antsFrom).TotalSeconds % AntLap.TotalSeconds) / AntLap.TotalSeconds;
            InvalidateVisual();
        });
    }

    /// <summary>The surface's zoom, so chrome keeps one size on screen.</summary>
    public double Zoom
    {
        get => _zoom;
        set { _zoom = Math.Max(0.01, value); InvalidateVisual(); }
    }

    /// <summary>A fine grid over the crop, while the straighten slider is dragged.</summary>
    public bool ShowAlignmentGrid
    {
        get => _alignmentGrid;
        set { _alignmentGrid = value; InvalidateVisual(); }
    }

    public void Attach(ArtistViewModel viewer)
    {
        _viewer = viewer;
        viewer.PropertyChanged += OnChanged;
        viewer.Editor.PropertyChanged += OnChanged;
        viewer.Cutter.PropertyChanged += OnChanged;
        viewer.Editor.EraseMarks.PropertyChanged += OnChanged;
        viewer.Editor.RegionMarks.PropertyChanged += OnChanged;
        viewer.Depth.PropertyChanged += OnChanged;
    }

    public void Detach()
    {
        if (_viewer is null) return;
        _viewer.PropertyChanged -= OnChanged;
        _viewer.Editor.PropertyChanged -= OnChanged;
        _viewer.Cutter.PropertyChanged -= OnChanged;
        _viewer.Editor.EraseMarks.PropertyChanged -= OnChanged;
        _viewer.Editor.RegionMarks.PropertyChanged -= OnChanged;
        _viewer.Depth.PropertyChanged -= OnChanged;
        March(false);
        _viewer = null;
    }

    /// <summary>Hit everywhere, so a press anywhere on the picture reaches the tools.</summary>
    public bool HitTest(Point point) => new Rect(Bounds.Size).Contains(point);

    private void OnChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    private ImageEditorViewModel? Editor => _viewer?.IsEditing == true ? _viewer.Editor : null;

    // ── Drawing ─────────────────────────────────────────────────────────────

    public override void Render(DrawingContext context)
    {
        if (Editor is not { ShowOriginal: false } editor)
        {
            March(false);
            return;
        }

        if (editor.IsCropTool && editor.ShownCrop is { } crop)
            DrawCrop(context, Av(crop), editor.IsLevelTool || _alignmentGrid);
        if (_gesture == Gesture.Level)
            DrawLevelLine(context);
        if (editor.IsMarkupTool && editor.SelectedOutline is { } outline)
            DrawSelection(context, outline);
        // The selection shows to every tool, as marching ants; the tools that make it also tint it and show their picks.
        bool marching = DrawRegion(context, editor, picking: editor.TakesSelection);
        March(marching);
        if (editor.IsRetouchTool)
            DrawErase(context, editor.EraseMarks);
        if (_viewer!.Depth.LensBlur)
            DrawFocusing(context);
    }

    private void DrawCrop(DrawingContext context, Rect crop, bool alignment)
    {
        double px = 1 / _zoom;
        var accent = Brush("AccentBrush");
        var onAccent = Brush("OnAccentBrush");

        var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(Bounds.Size)), new RectangleGeometry(crop));
        using (context.PushOpacity(DimOpacity))
            context.DrawGeometry(Brush("ScrimBrush"), null, outside);

        var guide = new Pen(onAccent, px);
        using (context.PushOpacity(0.6))
        {
            int divisions = alignment ? 9 : 3;
            for (int i = 1; i < divisions; i++)
            {
                double x = crop.Left + crop.Width * i / divisions, y = crop.Top + crop.Height * i / divisions;
                context.DrawLine(guide, new Point(x, crop.Top), new Point(x, crop.Bottom));
                context.DrawLine(guide, new Point(crop.Left, y), new Point(crop.Right, y));
            }
        }

        context.DrawRectangle(null, new Pen(accent, 1.5 * px), crop);

        double h = HandleSize * px;
        var handlePen = new Pen(onAccent, px);
        foreach (var p in HandlePoints(crop))
            context.DrawRectangle(accent, handlePen, new Rect(p.X - h / 2, p.Y - h / 2, h, h));
    }

    private void DrawLevelLine(DrawingContext context)
    {
        double px = 1 / _zoom;
        context.DrawLine(new Pen(Brush("OnAccentBrush"), 3 * px), _levelFrom, _levelTo);
        context.DrawLine(new Pen(Brush("AccentBrush"), 1.5 * px), _levelFrom, _levelTo);
    }

    /// <summary>What the lens blur keeps sharp, tinted on the picture while it is asked to be shown — the strip pointed at, or the
    /// picture held pressed to focus.</summary>
    private void DrawFocusing(DrawingContext context)
    {
        if (_viewer?.Canvas is not { } canvas) return;
        var depth = _viewer.Depth;
        if (!depth.ShowsInFocus || depth.Plane is not { } plane || canvas.Recipe.LensBlur is not { } blur) return;
        using (context.PushTransform(Av(canvas.SourceToCanvas)))
            context.DrawImage(InFocus(plane, blur.Near, blur.Far), new Rect(0, 0, canvas.Source.Width, canvas.Source.Height));
    }

    private (SceneDepthPlane Plane, double Near, double Far)? _inFocusFor;
    private Bitmap? _inFocus;

    /// <summary>The crop's scrim over every part of <paramref name="plane"/> outside <paramref name="near"/> to <paramref name="far"/>
    /// of its distance, at the plane's own size — what is in focus left clear, which reads the same over any colour; the last one
    /// kept, so a redraw with the band where it was draws it again for nothing.</summary>
    private Bitmap InFocus(SceneDepthPlane plane, double near, double far)
    {
        if (_inFocusFor is { } kept && ReferenceEquals(kept.Plane, plane) && kept.Near == near && kept.Far == far && _inFocus is not null) return _inFocus;
        var colour = (Brush("ScrimBrush") as ISolidColorBrush)?.Color ?? Colors.Transparent;
        // The band in nearness, which falls as distance grows, so no distance need be worked out a pixel.
        float from = plane.NearnessAt(far), to = plane.NearnessAt(near);
        var nearness = plane.Nearness;
        var pixels = new byte[plane.Width * plane.Height * 4];
        byte alpha = (byte)Math.Round(DimOpacity * 255);
        byte b = (byte)(colour.B * alpha / 255), g = (byte)(colour.G * alpha / 255), r = (byte)(colour.R * alpha / 255);
        for (int i = 0; i < nearness.Length; i++)
        {
            if (nearness[i] >= from && nearness[i] <= to) continue;
            pixels[i * 4] = b;
            pixels[i * 4 + 1] = g;
            pixels[i * 4 + 2] = r;
            pixels[i * 4 + 3] = alpha;
        }
        var dimmed = Premultiplied(pixels, plane.Width, plane.Height);
        _inFocus?.Dispose();
        (_inFocusFor, _inFocus) = ((plane, near, far), dimmed);
        return dimmed;
    }

    private void DrawSelection(DrawingContext context, SKPoint[] outline)
    {
        double px = 1 / _zoom;
        var geometry = Polyline(outline.Select(Av), closed: true);
        context.DrawGeometry(null, new Pen(Brush("OnAccentBrush"), 3 * px), geometry);
        context.DrawGeometry(null, new Pen(Brush("AccentBrush"), 1.5 * px, new DashStyle([4, 3], 0)), geometry);
    }

    /// <summary>What is selected — the cut-out tool's picks and the region drawn over them — with marching ants round it. While
    /// a tool that selects is out (<paramref name="picking"/>), it is also tinted over the photo where it lies, the picks' clicks
    /// marked — on the thing in the accent, off it in the danger colour — the box drawn round it, or being drawn, and the marquee
    /// or lasso being drawn. Gives whether ants were drawn.</summary>
    private bool DrawRegion(DrawingContext context, ImageEditorViewModel editor, bool picking)
    {
        if (_viewer?.Canvas is not { } canvas) return false;
        // The selection lies over the document — the photo, or a layered picture's canvas; the picks over the picture they pick from.
        var toCanvas = canvas.SourceToCanvas;
        var documentToCanvas = canvas.DocumentToCanvas;
        var document = canvas.Document;
        double px = 1 / _zoom;
        var marks = editor.RegionMarks;
        var cutter = editor.Cutter;
        var halo = new Pen(Brush("OnAccentBrush"), 3 * px);
        var dashed = new Pen(Brush("AccentBrush"), 1.5 * px, new DashStyle([4, 3], 0));

        bool marching = false;
        if (marks.Shown is { IsEmpty: false } shown)
        {
            if (picking)
                using (context.PushTransform(Av(documentToCanvas)))
                    context.DrawImage(Tint(shown), new Rect(0, 0, document.Width, document.Height));
            var outline = Outline(shown, marks.ShownScale, documentToCanvas);
            context.DrawGeometry(null, new Pen(Brush("OnAccentBrush"), 1.5 * px), outline);
            context.DrawGeometry(null, new Pen(Brush("AccentBrush"), 1.5 * px, new DashStyle([AntDash, AntDash], _antsOffset)), outline);
            marching = true;
        }
        if (!picking) return marching;

        var outlinePen = new Pen(Brush("OnAccentBrush"), 1.5 * px);
        if (cutter.Box is { } box)
        {
            var corners = new[] { new SKPoint((float)box.Left, (float)box.Top), new SKPoint((float)box.Right, (float)box.Top),
                                  new SKPoint((float)box.Right, (float)box.Bottom), new SKPoint((float)box.Left, (float)box.Bottom) };
            var geometry = Polyline(corners.Select(c => Av(toCanvas.MapPoint(c))), closed: true);
            context.DrawGeometry(null, halo, geometry);
            context.DrawGeometry(null, dashed, geometry);
        }
        if (_gesture == Gesture.CutOut && _cutDragging)
        {
            var dragged = new Rect(_cutFrom, _cutTo).Normalize();
            context.DrawRectangle(null, halo, dragged);
            context.DrawRectangle(null, dashed, dragged);
        }
        double r = MarkerSize * px / 2;
        foreach (var point in cutter.Points)
            context.DrawEllipse(Brush(point.Include ? "AccentBrush" : "DangerBrush"), outlinePen,
                                Av(toCanvas.MapPoint(new SKPoint((float)point.X, (float)point.Y))), r, r);

        // The shape being drawn, as it will be added.
        Geometry? drawing = null;
        if (_gesture == Gesture.Marquee)
        {
            var drawn = MarqueeRect();
            drawing = marks.Marquee == MarqueeShape.Ellipse ? new EllipseGeometry(drawn) : new RectangleGeometry(drawn);
        }
        else if (_gesture == Gesture.Lasso && _freehand.Count > 1)
            drawing = Polyline(_freehand.Select(p => Av(documentToCanvas.MapPoint(new SKPoint((float)p.X, (float)p.Y)))), closed: false);
        else if (marks.Draft.Count > 0 && editor.DrawsLasso)
        {
            var points = marks.Draft.Select(p => Av(documentToCanvas.MapPoint(new SKPoint((float)p.X, (float)p.Y)))).ToList();
            if (_pointer is { } pointer) points.Add(pointer);
            drawing = Polyline(points, closed: false);
            double reach = GrabReach * px / 2;
            context.DrawEllipse(Brush("AccentBrush"), outlinePen, points[0], reach, reach);
        }
        if (drawing is not null)
        {
            context.DrawGeometry(null, halo, drawing);
            context.DrawGeometry(null, dashed, drawing);
        }
        return marching;
    }

    /// <summary>The ants set walking, or stopped — a timer left running would keep the window drawing every frame.</summary>
    private void March(bool marching)
    {
        if (marching == _marching) return;
        _marching = marching;
        if (marching)
        {
            _antsFrom = DateTime.UtcNow;
            _antsWalk.Start();
        }
        else
        {
            _antsWalk.Stop();
            _antsOffset = 0;
        }
    }

    /// <summary>The loops round what is selected, on the canvas: made once for each selection and place.</summary>
    private Geometry Outline(RegionSelection shown, double shownScale, SKMatrix toCanvas)
    {
        if (_outline is not null && _outlineFor is { } made && ReferenceEquals(made.Shown, shown) && made.ToCanvas == toCanvas) return _outline;
        var toPhoto = SKMatrix.CreateScale((float)(1 / shownScale), (float)(1 / shownScale));
        var shownToCanvas = toPhoto.PostConcat(toCanvas);
        var geometry = new StreamGeometry();
        using (var draw = geometry.Open())
            foreach (var loop in shown.Outline)
            {
                draw.BeginFigure(Av(shownToCanvas.MapPoint(loop[0])), isFilled: false);
                foreach (var point in loop.Skip(1)) draw.LineTo(Av(shownToCanvas.MapPoint(point)));
                draw.EndFigure(isClosed: true);
            }
        (_outlineFor, _outline) = ((shown, toCanvas), geometry);
        return geometry;
    }

    private static StreamGeometry Polyline(IEnumerable<Point> points, bool closed)
    {
        var geometry = new StreamGeometry();
        using var draw = geometry.Open();
        bool begun = false;
        foreach (var point in points)
        {
            if (!begun) draw.BeginFigure(point, isFilled: false);
            else draw.LineTo(point);
            begun = true;
        }
        if (begun) draw.EndFigure(closed);
        return geometry;
    }

    private static Matrix Av(SKMatrix m) => new(m.ScaleX, m.SkewY, m.SkewX, m.ScaleY, m.TransX, m.TransY);

    /// <summary>The Erase tool's marks: the strokes, tinted where they mark and outlined where they take marking back; where the
    /// healing brush copies from, and where it copies from for the brush's place now; the brush's outline under the pointer.</summary>
    private void DrawErase(DrawingContext context, EraseMarking marks)
    {
        if (_viewer?.Canvas is not { } canvas) return;
        var toCanvas = canvas.SourceToCanvas;
        double px = 1 / _zoom, sourceScale = Math.Sqrt(Math.Abs(toCanvas.ScaleX * toCanvas.ScaleY - toCanvas.SkewX * toCanvas.SkewY));

        using (context.PushTransform(Av(toCanvas)))
        {
            var marked = new ImmutableSolidColorBrush((Brush("DangerBrush") as ISolidColorBrush)?.Color ?? Colors.Red, 0.45);
            foreach (var stroke in marks.Strokes)
            {
                if (stroke.Points.IsEmpty) continue;
                var path = Polyline(stroke.Points.Length == 1
                                        ? [Av(stroke.Points[0]), Av(stroke.Points[0])]
                                        : stroke.Points.Select(Av), closed: false);
                if (stroke.Marks)
                {
                    context.DrawGeometry(null, new Pen(marked, stroke.Width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), path);
                    continue;
                }
                var reach = path.GetWidenedGeometry(new Pen(Brushes.Black, stroke.Width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round));
                context.DrawGeometry(null, new Pen(Brush("OnAccentBrush"), 1.5 * px / sourceScale, new DashStyle([4, 3], 0)), reach);
            }
        }

        var accent = new Pen(Brush("AccentBrush"), 1.5 * px);
        var halo = new Pen(Brush("OnAccentBrush"), 3 * px);
        if (marks.HealSource is { } source)
        {
            var at = Av(toCanvas.MapPoint(new SKPoint((float)source.X, (float)source.Y)));
            double arm = MarkerSize * px;
            foreach (var pen in new[] { halo, accent })
            {
                context.DrawLine(pen, new Point(at.X - arm, at.Y), new Point(at.X + arm, at.Y));
                context.DrawLine(pen, new Point(at.X, at.Y - arm), new Point(at.X, at.Y + arm));
            }
        }
        if (_brushAt is { } pointer && toCanvas.TryInvert(out var toSource))
        {
            double radius = marks.BrushSize / 2 * sourceScale;
            context.DrawEllipse(null, halo, pointer, radius, radius);
            context.DrawEllipse(null, accent, pointer, radius, radius);
            // Where the healing brush copies from for the brush's place now.
            if (marks.HealOffset is { } offset)
            {
                var under = toSource.MapPoint(Sk(pointer));
                var copied = Av(toCanvas.MapPoint(new SKPoint(under.X + (float)offset.X, under.Y + (float)offset.Y)));
                context.DrawEllipse(null, new Pen(Brush("AccentBrush"), 1.5 * px, new DashStyle([3, 3], 0)), copied, radius, radius);
            }
        }
    }

    /// <summary>What is selected as a tint of the accent colour, as strong as each pixel is selected, made once for each selection.</summary>
    private Bitmap Tint(RegionSelection shown)
    {
        if (ReferenceEquals(shown, _tintFor) && _tint is not null) return _tint;
        var colour = (Brush("AccentBrush") as ISolidColorBrush)?.Color ?? Colors.Transparent;
        var coverage = shown.Coverage.ToBytes();
        var pixels = new byte[shown.Width * shown.Height * 4];
        for (int i = 0; i < coverage.Length; i++)
        {
            int alpha = TintAlpha * coverage[i] / 255;
            if (alpha == 0) continue;
            pixels[i * 4] = (byte)(colour.B * alpha / 255);
            pixels[i * 4 + 1] = (byte)(colour.G * alpha / 255);
            pixels[i * 4 + 2] = (byte)(colour.R * alpha / 255);
            pixels[i * 4 + 3] = (byte)alpha;
        }
        var tint = Premultiplied(pixels, shown.Width, shown.Height);
        _tint?.Dispose();
        (_tintFor, _tint) = (shown, tint);
        return tint;
    }

    /// <summary>Premultiplied blue, green, red and alpha, four bytes a pixel, as a bitmap.</summary>
    private static unsafe Bitmap Premultiplied(byte[] pixels, int width, int height)
    {
        fixed (byte* at = pixels)
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Premul, (IntPtr)at, new PixelSize(width, height), new Vector(96, 96), width * 4);
    }

    private static IEnumerable<Point> HandlePoints(Rect r)
    {
        double mx = r.Left + r.Width / 2, my = r.Top + r.Height / 2;
        yield return r.TopLeft;   yield return new Point(mx, r.Top);    yield return r.TopRight;
        yield return new Point(r.Right, my);                           yield return r.BottomRight;
        yield return new Point(mx, r.Bottom); yield return r.BottomLeft; yield return new Point(r.Left, my);
    }

    private IBrush Brush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var found) && found is IBrush brush ? brush : Brushes.Transparent;

    // ── Pointer ─────────────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        _keys = e.KeyModifiers;
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed) RightPressed(e, point.Position);
        else if (point.Properties.IsLeftButtonPressed) LeftPressed(e, point.Position);
    }

    private void LeftPressed(PointerPressedEventArgs e, Point at)
    {
        if (Editor is not { ShowOriginal: false } editor || _viewer?.Canvas is not { } canvas) return;
        var p = Sk(at);

        if (editor.IsCropTool)
        {
            if (editor.IsLevelTool)
            {
                _levelFrom = _levelTo = at;
                Begin(Gesture.Level, e);
                return;
            }
            var handle = editor.CropHandleAt(p, (float)(GrabReach / _zoom));
            if (handle == CropHandle.None) return;
            editor.BeginCropDrag(handle, p);
            Begin(Gesture.Crop, e);
        }
        else if (editor.IsMarkupTool && canvas.SourceToCanvas.TryInvert(out var toSource))
        {
            float reach = (float)(HitReach / _zoom * CropGeometry.SourcePixelsPerCanvasPixel(canvas.SourceToCanvas));
            editor.MarkupPress(toSource.MapPoint(p), reach);
            if (editor.MarkupTool == MarkupTool.Select && !editor.HasSelection) return;   // nothing hit: pan
            Begin(Gesture.Markup, e);
        }
        else if (editor.IsAdjustTool && _viewer.Depth.ChoosesFocus && canvas.SourceToCanvas.TryInvert(out var focusToSource))
        {
            var depth = _viewer.Depth;
            var under = focusToSource.MapPoint(p);

            // Held, the press shows what the focus keeps sharp.
            depth.ShowsInFocus = true;
            depth.FocusAt(new MarkupPoint(under.X, under.Y));
            Begin(Gesture.FocusPress, e);
        }
        else if (editor.DrawsMarquee)
        {
            _regionFrom = _regionTo = at;
            _regionHeld = e.KeyModifiers;
            _regionMode = ModeHeld(e.KeyModifiers, editor.RegionMarks.Mode);
            Begin(Gesture.Marquee, e);
        }
        else if (editor.DrawsLasso && canvas.DocumentToCanvas.TryInvert(out var lassoToSource))
        {
            var under = lassoToSource.MapPoint(p);
            var marks = editor.RegionMarks;
            if (marks.Lasso == LassoShape.Freehand)
            {
                _freehand.Clear();
                _freehand.Add(new MarkupPoint(under.X, under.Y));
                _regionMode = ModeHeld(e.KeyModifiers, marks.Mode);
                Begin(Gesture.Lasso, e);
                return;
            }
            // Click to click: the first click begins it, one on its first point or a double-click closes it.
            if (marks.Draft.Count > 0 && (e.ClickCount >= 2 || NearFirstDraftPoint(marks, at, canvas.DocumentToCanvas))) marks.CloseDraft();
            else marks.AddDraftPoint(new MarkupPoint(under.X, under.Y), ModeHeld(e.KeyModifiers, marks.Mode));
            e.Handled = true;
        }
        else if (editor.SelectsByColour && canvas.DocumentToCanvas.TryInvert(out var colourToSource))
        {
            var under = colourToSource.MapPoint(p);
            _ = editor.RegionMarks.SelectColourAsync(new MarkupPoint(under.X, under.Y), ModeHeld(e.KeyModifiers, editor.RegionMarks.Mode));
            e.Handled = true;
        }
        else if (editor.PicksByModel)
        {
            if (!editor.PickingModels.IsReady) return;   // nothing picks until picture selection is here: the press pans
            _cutFrom = _cutTo = at;
            _cutDragging = false;
            Begin(Gesture.CutOut, e);
        }
        else if (editor.IsRetouchTool && canvas.SourceToCanvas.TryInvert(out var brushToSource))
        {
            var under = brushToSource.MapPoint(p);
            if (OnPhoto(under) is not { } onPhoto) return;
            // Alt-click with the healing brush: where it copies from.
            if (editor.EraseMarks.IsHealing && (e.KeyModifiers & KeyModifiers.Alt) != 0)
            {
                editor.EraseMarks.SetHealSource(new MarkupPoint(onPhoto.X, onPhoto.Y));
                e.Handled = true;
                return;
            }
            editor.EraseMarks.BeginStroke(new MarkupPoint(onPhoto.X, onPhoto.Y), marks: true);
            Begin(Gesture.Erase, e);
        }
    }

    /// <summary>A right-click while picking — in the cut-out tool, or the Erase tool picking — is a click off the thing; a
    /// right-drag while the Erase tool brushes takes marking back.</summary>
    private void RightPressed(PointerPressedEventArgs e, Point at)
    {
        if (Editor is not { ShowOriginal: false } editor || !(editor.IsSelectTool || editor.IsRetouchTool) || _viewer?.Canvas is not { } canvas
            || !canvas.SourceToCanvas.TryInvert(out var toSource)) return;
        // Drawing a polygon, a right-click takes its last point back.
        if (editor.DrawsMarquee || editor.DrawsLasso)
        {
            if (editor.DrawsLasso && editor.RegionMarks.RemoveDraftPoint()) e.Handled = true;
            return;
        }
        if (OnPhoto(toSource.MapPoint(Sk(at))) is not { } onPhoto) return;
        if (editor.IsRetouchTool)
        {
            editor.EraseMarks.BeginStroke(new MarkupPoint(onPhoto.X, onPhoto.Y), marks: false);
            Begin(Gesture.Erase, e);
            return;
        }
        if (!editor.PicksByModel || !editor.PickingModels.IsReady) return;
        editor.Cutter.Click(onPhoto.X, onPhoto.Y, include: false);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        _keys = e.KeyModifiers;
        if (Editor is not { } editor) return;
        var at = e.GetPosition(this);

        switch (_gesture)
        {
            case Gesture.Crop:
                editor.ContinueCropDrag(Sk(at));
                break;
            case Gesture.Level:
                _levelTo = at;
                InvalidateVisual();
                break;
            case Gesture.CutOut:
                _cutTo = at;
                _cutDragging |= Distance(at, _cutFrom) * _zoom > DragReach;
                if (_cutDragging) InvalidateVisual();
                break;
            case Gesture.Marquee:
                _regionTo = at;
                InvalidateVisual();
                break;

            case Gesture.Lasso when _viewer?.Canvas is { } canvas && canvas.DocumentToCanvas.TryInvert(out var toSource):
                var traced = toSource.MapPoint(Sk(at));
                double reach = StrokeStep / _zoom * CropGeometry.SourcePixelsPerCanvasPixel(canvas.DocumentToCanvas);
                var last = _freehand[^1];
                if (Math.Abs(traced.X - last.X) < reach && Math.Abs(traced.Y - last.Y) < reach) break;
                _freehand.Add(new MarkupPoint(traced.X, traced.Y));
                InvalidateVisual();
                break;
            case Gesture.Markup when _viewer?.Canvas is { } canvas && canvas.SourceToCanvas.TryInvert(out var toSource):
                float step = (float)(StrokeStep / _zoom * CropGeometry.SourcePixelsPerCanvasPixel(canvas.SourceToCanvas));
                editor.MarkupDrag(toSource.MapPoint(Sk(at)), step);
                break;
            case Gesture.Erase when _viewer?.Canvas is { } canvas && canvas.SourceToCanvas.TryInvert(out var toSource):
                var under = toSource.MapPoint(Sk(at));
                editor.EraseMarks.ContinueStroke(new MarkupPoint(under.X, under.Y), StrokeStep / _zoom * CropGeometry.SourcePixelsPerCanvasPixel(canvas.SourceToCanvas));
                _brushAt = at;
                break;
            default:
                Cursor = HoverCursor(editor, Sk(at));
                if (editor.DrawsLasso && editor.RegionMarks.Draft.Count > 0)
                {
                    _pointer = at;
                    InvalidateVisual();
                }
                if (editor.IsRetouchTool)
                {
                    _brushAt = at;
                    InvalidateVisual();
                }
                break;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _keys = e.KeyModifiers;
        if (_gesture == Gesture.None) return;
        // A right-drag only ever takes Erase marking back; the left button ends every other gesture.
        if (e.InitialPressMouseButton == MouseButton.Right && _gesture != Gesture.Erase) return;
        Finish(cancelled: false, e.Pointer);
        e.Handled = true;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (_brushAt is null && _pointer is null) return;
        _brushAt = null;
        _pointer = null;
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (_gesture != Gesture.None) Finish(cancelled: true, null);
    }

    private void Begin(Gesture gesture, PointerPressedEventArgs e)
    {
        _gesture = gesture;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    private void Finish(bool cancelled, IPointer? pointer)
    {
        var gesture = _gesture;
        _gesture = Gesture.None;
        if (pointer is not null && ReferenceEquals(pointer.Captured, this)) pointer.Capture(null);
        if (Editor is not { } editor) return;

        switch (gesture)
        {
            case Gesture.Crop:   editor.EndCropDrag(); break;
            case Gesture.Markup: editor.MarkupRelease(); break;
            case Gesture.CutOut:
                if (!cancelled) CutOutReleased(editor.Cutter);
                InvalidateVisual();
                break;
            case Gesture.Level:
                if (!cancelled) editor.Level(Sk(_levelFrom), Sk(_levelTo));
                InvalidateVisual();
                break;
            case Gesture.Erase:
                editor.EraseMarks.EndStroke();
                break;
            case Gesture.Marquee:
                if (!cancelled) MarqueeReleased(editor);
                InvalidateVisual();
                break;
            case Gesture.Lasso:
                if (!cancelled && _freehand.Count >= 3) editor.RegionMarks.Add(new RegionPolygon { Points = [.. _freehand], Mode = _regionMode });
                _freehand.Clear();
                InvalidateVisual();
                break;
            case Gesture.FocusPress:
                if (_viewer is { } pressed) pressed.Depth.ShowsInFocus = false;
                break;
        }
    }

    /// <summary>A press and release in the cut-out tool: a box where it was dragged, else a click on the thing — off it with
    /// Alt held.</summary>
    private void CutOutReleased(PictureCutter cutter)
    {
        if (_viewer?.Canvas is not { } canvas || !canvas.SourceToCanvas.TryInvert(out var toSource)) return;
        if (_cutDragging)
        {
            var corners = new[] { Sk(_cutFrom), Sk(new Point(_cutTo.X, _cutFrom.Y)), Sk(_cutTo), Sk(new Point(_cutFrom.X, _cutTo.Y)) }
                .Select(toSource.MapPoint).ToList();
            cutter.Boxed(new PictureBox(corners.Min(c => c.X), corners.Min(c => c.Y), corners.Max(c => c.X), corners.Max(c => c.Y)));
            return;
        }
        if (OnPhoto(toSource.MapPoint(Sk(_cutFrom))) is { } at)
            cutter.Click(at.X, at.Y, include: (_keys & KeyModifiers.Alt) == 0);
    }

    /// <summary>A marquee let go: the shape dragged out added in the mode it began in — a click that dragged nothing, in the
    /// mode that replaces, selects nothing.</summary>
    private void MarqueeReleased(ImageEditorViewModel editor)
    {
        if (_viewer?.Canvas is not { } canvas || !canvas.DocumentToCanvas.TryInvert(out var toSource)) return;
        if (Distance(_regionTo, _regionFrom) * _zoom <= DragReach)
        {
            if (_regionMode == RegionMode.Replace) editor.RegionMarks.DeselectCommand.Execute(null);
            return;
        }
        editor.RegionMarks.Add(MarqueeIn(MarqueeRect(), editor.RegionMarks.Marquee, _regionMode, canvas.DocumentToCanvas, toSource));
    }

    /// <summary>The marquee as dragged: from where it began to the pointer — square with Shift, and out from where it began
    /// with Alt, either pressed once it had begun (held as it began, they gave its mode).</summary>
    private Rect MarqueeRect()
    {
        var added = _keys & ~_regionHeld;
        double dx = _regionTo.X - _regionFrom.X, dy = _regionTo.Y - _regionFrom.Y;
        if ((added & KeyModifiers.Shift) != 0)
        {
            double side = Math.Max(Math.Abs(dx), Math.Abs(dy));
            (dx, dy) = (dx < 0 ? -side : side, dy < 0 ? -side : side);
        }
        return (added & KeyModifiers.Alt) != 0
            ? new Rect(new Point(_regionFrom.X - dx, _regionFrom.Y - dy), new Point(_regionFrom.X + dx, _regionFrom.Y + dy)).Normalize()
            : new Rect(_regionFrom, new Point(_regionFrom.X + dx, _regionFrom.Y + dy)).Normalize();
    }

    /// <summary>
    /// A marquee dragged out on the canvas as a shape in the photo's pixels: a rectangle or an ellipse where the canvas shows
    /// the photo square to its pixels — turned by quarters or flipped at most — else, straightened, the shape as it was drawn
    /// as an outline, an ellipse's close enough that no edge strays a quarter of a pixel.
    /// </summary>
    private static RegionShape MarqueeIn(Rect drawn, MarqueeShape shape, RegionMode mode, SKMatrix toCanvas, SKMatrix toSource)
    {
        if (SquareTo(toSource))
        {
            SKPoint a = toSource.MapPoint(Sk(drawn.TopLeft)), b = toSource.MapPoint(Sk(drawn.BottomRight));
            double left = Math.Min(a.X, b.X), top = Math.Min(a.Y, b.Y), right = Math.Max(a.X, b.X), bottom = Math.Max(a.Y, b.Y);
            return shape == MarqueeShape.Ellipse
                ? new RegionEllipse(left, top, right, bottom) { Mode = mode }
                : new RegionRectangle(left, top, right, bottom) { Mode = mode };
        }
        IEnumerable<Point> outline;
        if (shape == MarqueeShape.Rectangle) outline = [drawn.TopLeft, drawn.TopRight, drawn.BottomRight, drawn.BottomLeft];
        else
        {
            double radius = Math.Max(drawn.Width, drawn.Height) / 2 * CropGeometry.SourcePixelsPerCanvasPixel(toCanvas);
            int sides = radius < 1 ? 16 : Math.Clamp((int)Math.Ceiling(Math.PI / Math.Acos(1 - 0.25 / radius)), 16, 4096);
            double cx = drawn.Left + drawn.Width / 2, cy = drawn.Top + drawn.Height / 2;
            outline = Enumerable.Range(0, sides).Select(i => new Point(cx + drawn.Width / 2 * Math.Cos(2 * Math.PI * i / sides),
                                                                      cy + drawn.Height / 2 * Math.Sin(2 * Math.PI * i / sides)));
        }
        return new RegionPolygon { Points = [.. outline.Select(p => toSource.MapPoint(Sk(p))).Select(p => new MarkupPoint(p.X, p.Y))], Mode = mode };
    }

    /// <summary>Whether <paramref name="m"/> keeps a rectangle a rectangle square to the axes: no turn but by quarters.</summary>
    private static bool SquareTo(SKMatrix m)
    {
        double size = Math.Max(Math.Max(Math.Abs(m.ScaleX), Math.Abs(m.ScaleY)), Math.Max(Math.Abs(m.SkewX), Math.Abs(m.SkewY)));
        double slack = size * 1e-9;
        return Math.Abs(m.SkewX) <= slack && Math.Abs(m.SkewY) <= slack || Math.Abs(m.ScaleX) <= slack && Math.Abs(m.ScaleY) <= slack;
    }

    /// <summary>How a shape begun with <paramref name="held"/> meets the selection: Shift adds, Alt subtracts, both intersect,
    /// neither as the tool is set.</summary>
    private static RegionMode ModeHeld(KeyModifiers held, RegionMode chosen) => (held & (KeyModifiers.Shift | KeyModifiers.Alt)) switch
    {
        KeyModifiers.Shift | KeyModifiers.Alt => RegionMode.Intersect,
        KeyModifiers.Shift => RegionMode.Add,
        KeyModifiers.Alt => RegionMode.Subtract,
        _ => chosen,
    };

    /// <summary>Whether <paramref name="at"/> is on the first point of the outline being drawn, as it shows.</summary>
    private bool NearFirstDraftPoint(RegionMarking marks, Point at, SKMatrix toCanvas)
    {
        var first = marks.Draft[0];
        var shown = Av(toCanvas.MapPoint(new SKPoint((float)first.X, (float)first.Y)));
        return Distance(shown, at) * _zoom <= GrabReach;
    }

    /// <summary>A point of the photo, in its pixels; null where it falls off the photo.</summary>
    private SKPoint? OnPhoto(SKPoint source)
        => _viewer?.CurrentSession?.Proxy?.SourceSize is { } size && source.X >= 0 && source.Y >= 0 && source.X < size.Width && source.Y < size.Height
            ? source : null;

    private Cursor HoverCursor(ImageEditorViewModel editor, SKPoint at)
    {
        if (editor.IsCropTool)
        {
            if (editor.IsLevelTool) return Cross;
            return editor.CropHandleAt(at, (float)(GrabReach / _zoom)) switch
            {
                CropHandle.TopLeft or CropHandle.BottomRight => NorthWestSouthEast,
                CropHandle.TopRight or CropHandle.BottomLeft => NorthEastSouthWest,
                CropHandle.Left or CropHandle.Right          => WestEast,
                CropHandle.Top or CropHandle.Bottom          => NorthSouth,
                CropHandle.Move                              => Move,
                _                                            => Arrow,
            };
        }
        if (editor.DrawsMarquee || editor.DrawsLasso || editor.SelectsByColour) return Cross;
        if (editor.IsAdjustTool && _viewer?.Depth.ChoosesFocus == true) return Cross;
        if (editor.IsSelectTool) return editor.PickingModels.IsReady ? Cross : Move;
        if (editor.IsRetouchTool) return Cross;
        if (editor.IsMarkupTool)
            return editor.MarkupTool switch
            {
                MarkupTool.Select => Arrow,
                MarkupTool.Text   => IBeam,
                _                 => Cross,
            };
        return Move;
    }

    private static double Distance(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static SKPoint Sk(Point p) => new((float)p.X, (float)p.Y);
    private static Point Av(SKPoint p) => new(p.X, p.Y);
    private static Point Av(MarkupPoint p) => new(p.X, p.Y);
    private static Rect Av(SKRect r) => new(r.Left, r.Top, r.Width, r.Height);
}
