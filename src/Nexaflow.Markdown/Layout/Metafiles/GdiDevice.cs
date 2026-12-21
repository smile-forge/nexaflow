namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// A GDI device as a metafile draws on one — what EMF and WMF records alike set and draw — laying what it draws as marks. Everything is built
/// in the metafile's own units and carried to the picture's by one matrix: the world transform, the mapping from the window to the viewport,
/// and the device's units to the picture's device-independent pixels. So an ellipse under a turned world is the ellipse turned, and a pen as
/// wide as some units is as wide as those units come to.
/// </summary>
internal sealed partial class GdiDevice
{
    public const int MapText = 1, MapLowMetric = 2, MapHighMetric = 3, MapLowEnglish = 4, MapHighEnglish = 5, MapTwips = 6, MapIsotropic = 7,
                     MapAnisotropic = 8;

    public const int RegionAnd = 1, RegionOr = 2, RegionXor = 3, RegionDiff = 4, RegionCopy = 5;

    public const uint AlignUpdatesPosition = 1, AlignRight = 2, AlignCentre = 6, AlignBottom = 8, AlignBaseline = 24;

    public const int OptionOpaque = 2, OptionClipped = 4;


    /// <summary>What the device draws with and where: what a save keeps whole and a restore puts back whole.</summary>
    private sealed record State
    {
        public int MapMode { get; init; } = MapText;
        public LayoutPoint WindowOrigin { get; init; }
        public LayoutVector WindowExtent { get; init; } = new(1, 1);
        public LayoutPoint ViewportOrigin { get; init; }
        public LayoutVector ViewportExtent { get; init; } = new(1, 1);
        public LayoutMatrix World { get; init; } = LayoutMatrix.Identity;
        public GdiPen Pen { get; init; } = GdiPen.Black;
        public GdiBrush Brush { get; init; } = GdiBrush.White;
        public GdiFont Font { get; init; } = GdiFont.Usual;
        public uint TextColour { get; init; }
        public uint BackColour { get; init; } = 0xFFFFFF;
        public bool Opaque { get; init; } = true;
        public uint TextAlign { get; init; }
        public bool Winding { get; init; }
        public double MiterLimit { get; init; } = 10;
        public bool Clockwise { get; init; }
        public LayoutShape? Clip { get; init; }
        public LayoutShape? MetaClip { get; init; }
        public LayoutPoint Position { get; init; }
    }

    /// <summary>A figure of a path being drawn, in the picture's units: where it starts and the lines and curves after.</summary>
    private sealed class Figure(LayoutPoint start)
    {
        public LayoutPoint Start { get; } = start;
        public List<(bool Curve, LayoutPoint First, LayoutPoint Second, LayoutPoint To)> Segments { get; } = [];
        public bool Closed { get; set; }
    }

    private readonly ILayoutMedium _medium;
    private readonly LayoutBuilder _into;
    private readonly LayoutMatrix _devicePicture;
    /// <summary>
    /// One pixel of the screen the picture is drawn on, at its own size: what a cosmetic pen is as wide as, a hatch's lines are, and anything
    /// narrower is drawn at — GDI draws on the device it plays onto, not the one the metafile was written for.
    /// </summary>
    public const double ScreenPixel = 1;

    private readonly double _pixel = ScreenPixel;
    private readonly LayoutRect _reach;
    private readonly (double X, double Y) _unitsPerMillimetre;
    private readonly Dictionary<LayoutFace, double> _cells = [];

    private State _state = new();
    private readonly List<State> _saved = [];

    // A path being drawn: the shapes drawn into it whole, and its figures of lines and curves; or the last one ended, waiting to be used.
    private List<LayoutShape>? _path;
    private List<Figure>? _figures;
    private Figure? _figure;
    private LayoutShape? _ended;

    /// <param name="medium">What shapes, inks and words are made by.</param>
    /// <param name="into">What the marks are laid into.</param>
    /// <param name="devicePicture">The device's units to the picture's device-independent pixels.</param>
    /// <param name="picture">The picture, in its own units.</param>
    /// <param name="unitsPerMillimetre">How many device units a millimetre is, for the map modes measured in millimetres and inches.</param>
    public GdiDevice(ILayoutMedium medium, LayoutBuilder into, LayoutMatrix devicePicture, LayoutRect picture, (double X, double Y) unitsPerMillimetre)
    {
        _medium = medium;
        _into = into;
        _devicePicture = devicePicture;
        _reach = new LayoutRect(picture.X - picture.Width, picture.Y - picture.Height, picture.Width * 3, picture.Height * 3);
        _unitsPerMillimetre = unitsPerMillimetre;
    }

    /// <summary>The font selected: what single-byte words are read in.</summary>
    public GdiFont Font => _state.Font;

    // ── The mapping ─────────────────────────────────────────────────────────

    public void MapMode(int mode) => _state = _state with { MapMode = mode };

    public void WindowOrigin(double x, double y) => _state = _state with { WindowOrigin = new LayoutPoint(x, y) };

    public void WindowExtent(double x, double y)
    {
        if (x != 0 && y != 0) _state = _state with { WindowExtent = new LayoutVector(x, y) };
    }

    public void ViewportOrigin(double x, double y) => _state = _state with { ViewportOrigin = new LayoutPoint(x, y) };

    public void ViewportExtent(double x, double y)
    {
        if (x != 0 && y != 0) _state = _state with { ViewportExtent = new LayoutVector(x, y) };
    }

    public void OffsetWindowOrigin(double x, double y) => WindowOrigin(_state.WindowOrigin.X + x, _state.WindowOrigin.Y + y);

    public void OffsetViewportOrigin(double x, double y) => ViewportOrigin(_state.ViewportOrigin.X + x, _state.ViewportOrigin.Y + y);

    public void ScaleWindowExtent(double xNumerator, double xDenominator, double yNumerator, double yDenominator)
    {
        if (xDenominator != 0 && yDenominator != 0)
            WindowExtent(_state.WindowExtent.X * xNumerator / xDenominator, _state.WindowExtent.Y * yNumerator / yDenominator);
    }

    public void ScaleViewportExtent(double xNumerator, double xDenominator, double yNumerator, double yDenominator)
    {
        if (xDenominator != 0 && yDenominator != 0)
            ViewportExtent(_state.ViewportExtent.X * xNumerator / xDenominator, _state.ViewportExtent.Y * yNumerator / yDenominator);
    }

    public void World(LayoutMatrix world) => _state = _state with { World = world };

    /// <summary>The world transform changed as GDI's modes say: back to none (1), <paramref name="by"/> before it (2) or after it (3), or set to it (4).</summary>
    public void ModifyWorld(LayoutMatrix by, int mode) => _state = _state with
    {
        World = mode switch
        {
            1 => LayoutMatrix.Identity,
            2 => by * _state.World,
            3 => _state.World * by,
            4 => by,
            _ => _state.World,
        },
    };

    /// <summary>The page — what the world transform leads to — to the device, as the map mode, the window and the viewport say.</summary>
    private LayoutMatrix PageToDevice()
    {
        var state = _state;
        var (perX, perY) = _unitsPerMillimetre;
        var (across, down) = state.MapMode switch
        {
            MapLowMetric => (0.1 * perX, -0.1 * perY),
            MapHighMetric => (0.01 * perX, -0.01 * perY),
            MapLowEnglish => (0.254 * perX, -0.254 * perY),
            MapHighEnglish => (0.0254 * perX, -0.0254 * perY),
            MapTwips => (25.4 / 1440 * perX, -25.4 / 1440 * perY),
            MapIsotropic or MapAnisotropic => (state.ViewportExtent.X / state.WindowExtent.X, state.ViewportExtent.Y / state.WindowExtent.Y),
            _ => (1.0, 1.0),
        };

        if (state.MapMode == MapIsotropic)
        {
            var least = Math.Min(Math.Abs(across), Math.Abs(down));
            (across, down) = (Math.CopySign(least, across), Math.CopySign(least, down));
        }

        return new LayoutMatrix(across, 0, 0, down, state.ViewportOrigin.X - (state.WindowOrigin.X * across),
                                state.ViewportOrigin.Y - (state.WindowOrigin.Y * down));
    }

    /// <summary>The metafile's own units to the picture's, as they stand now.</summary>
    private LayoutMatrix Logical => _state.World * PageToDevice() * _devicePicture;

    private LayoutPoint Picture(LayoutPoint logical) => Logical.Transform(logical);

    /// <summary>How long a length of one is carried to be, on average along and across.</summary>
    private static double Scale(LayoutMatrix matrix) => Math.Sqrt(Math.Abs((matrix.M11 * matrix.M22) - (matrix.M12 * matrix.M21)));

    // ── What it draws with ──────────────────────────────────────────────────

    public void Select(GdiObject drawn) => _state = drawn switch
    {
        GdiPen pen => _state with { Pen = pen },
        GdiBrush brush => _state with { Brush = brush },
        GdiFont font => _state with { Font = font },
        _ => _state,
    };

    public void TextColour(uint colour) => _state = _state with { TextColour = colour };

    public void BackColour(uint colour) => _state = _state with { BackColour = colour };

    /// <summary>Whether what words and hatches leave between them is filled with the back colour (2) or left as it is (1).</summary>
    public void BackMode(int mode) => _state = _state with { Opaque = mode != 1 };

    public void TextAlign(uint align) => _state = _state with { TextAlign = align };

    /// <summary>How a figure crossing itself is filled: every other crossing (1) or all of it that winds round (2).</summary>
    public void FillMode(int mode) => _state = _state with { Winding = mode == 2 };

    public void MiterLimit(double limit) => _state = _state with { MiterLimit = limit > 0 ? limit : 10 };

    /// <summary>Which way arcs go round: counter-clockwise (1) or clockwise (2).</summary>
    public void ArcDirection(int direction) => _state = _state with { Clockwise = direction == 2 };

    public void Save() => _saved.Add(_state);

    /// <summary>A state saved put back: so many saves back where <paramref name="which"/> is negative, the one saved that many-th where positive.</summary>
    public void Restore(int which)
    {
        var at = which < 0 ? _saved.Count + which : which - 1;
        if (at < 0 || at >= _saved.Count) return;

        _state = _saved[at];
        _saved.RemoveRange(at, _saved.Count - at);
    }

    // ── Clipping ────────────────────────────────────────────────────────────

    public void IntersectClip(LayoutRect box) => Clipped(RegionAnd, _medium.Transformed(_medium.Rectangle(Normal(box)), Logical));

    public void ExcludeClip(LayoutRect box) => Clipped(RegionDiff, _medium.Transformed(_medium.Rectangle(Normal(box)), Logical));

    /// <summary>
    /// A region — rectangles in the device's units, or in the metafile's where <paramref name="logical"/> says — combined with the clip as
    /// <paramref name="mode"/> says; none, copied, clears it.
    /// </summary>
    public void SelectClipRegion(int mode, IReadOnlyList<LayoutRect> boxes, bool logical = false)
    {
        if (boxes.Count == 0)
        {
            if (mode == RegionCopy) _state = _state with { Clip = null };
            return;
        }

        Clipped(mode, Region(boxes, logical));
    }

    /// <summary>The clip as it stands made the meta region every clip after it is cut to, and the clip itself cleared.</summary>
    public void SetMetaRegion() => _state = _state with { MetaClip = Effective(), Clip = null };

    public void OffsetClip(double x, double y)
    {
        if (_state.Clip is not { } clip) return;

        var by = (_state.World * PageToDevice() * _devicePicture).Transform(new LayoutVector(x, y));
        _state = _state with { Clip = _medium.Transformed(clip, new LayoutMatrix(1, 0, 0, 1, by.X, by.Y)) };
    }

    private void Clipped(int mode, LayoutShape region)
    {
        var now = _state.Clip;
        var next = mode switch
        {
            RegionCopy => region,
            RegionAnd => now is null ? region : _medium.Combine(now, region, ShapeCombine.Intersect),
            RegionOr => now is null ? null : _medium.Combine(now, region, ShapeCombine.Union),
            RegionXor => _medium.Combine(now ?? Everywhere, region, ShapeCombine.Xor),
            RegionDiff => _medium.Combine(now ?? Everywhere, region, ShapeCombine.Exclude),
            _ => now,
        };

        _state = _state with { Clip = next };
    }

    private LayoutShape Everywhere => _medium.Rectangle(_reach);

    private LayoutShape Region(IReadOnlyList<LayoutRect> boxes, bool logical)
    {
        var carried = logical ? Logical : _devicePicture;
        var shapes = boxes.Select(box => _medium.Transformed(_medium.Rectangle(Normal(box)), carried)).ToList();
        return shapes.Count == 1 ? shapes[0] : _medium.Group(shapes, evenOdd: false);
    }

    private (LayoutShape? Meta, LayoutShape? Clip, LayoutShape? Both) _effective;

    /// <summary>
    /// The clip drawing is cut to: the meta region and the clip both, combined once for each pair of them — so what is drawn under one clip
    /// is cut to one shape, however many marks it takes.
    /// </summary>
    private LayoutShape? Effective()
    {
        var (meta, clip) = (_state.MetaClip, _state.Clip);
        if (meta is null || clip is null) return meta ?? clip;
        if (ReferenceEquals(_effective.Meta, meta) && ReferenceEquals(_effective.Clip, clip)) return _effective.Both;

        var both = _medium.Combine(meta, clip, ShapeCombine.Intersect);
        _effective = (meta, clip, both);
        return both;
    }

    // ── Paths ───────────────────────────────────────────────────────────────

    public void BeginPath()
    {
        _path = [];
        _figures = [];
        _figure = null;
        _ended = null;
    }

    public void EndPath()
    {
        if (_path is null) return;

        _ended = PathShape();
        _path = null;
        _figures = null;
        _figure = null;
    }

    public void AbortPath()
    {
        _path = null;
        _figures = null;
        _figure = null;
        _ended = null;
    }

    public void CloseFigure()
    {
        if (_figure is null) return;

        _figure.Closed = true;
        _figure = null;
    }

    public void FillPath() => DrawPath(fill: true, stroke: false);

    public void StrokePath() => DrawPath(fill: false, stroke: true);

    public void StrokeAndFillPath() => DrawPath(fill: true, stroke: true);

    public void SelectClipPath(int mode)
    {
        if (TakePath() is { } shape) Clipped(mode, shape);
    }

    private void DrawPath(bool fill, bool stroke)
    {
        if (TakePath() is not { } shape) return;

        var ink = fill ? Fill(_state.Brush) : null;
        var line = stroke ? Stroke() : null;
        if (ink is not null || line is not null) Put(new GeometryMark(shape, ink, line));
    }

    /// <summary>The path last ended — or one still open, as it stands — and the path let go of.</summary>
    private LayoutShape? TakePath()
    {
        var shape = _path is not null ? PathShape() : _ended;
        AbortPath();
        return shape;
    }

    private LayoutShape? PathShape()
    {
        var evenOdd = !_state.Winding;
        var shapes = new List<LayoutShape>(_path ?? []);
        var figures = (_figures ?? []).Where(figure => figure.Segments.Count > 0).ToList();
        if (figures.Count > 0)
        {
            var outline = _medium.Outline(evenOdd);
            foreach (var figure in figures)
            {
                outline.Begin(figure.Start, filled: true, closed: figure.Closed);
                foreach (var (curve, first, second, to) in figure.Segments)
                    if (curve) outline.BezierTo(first, second, to);
                    else outline.LineTo(to);
            }

            shapes.Add(outline.Close());
        }

        return shapes.Count switch
        {
            0 => null,
            1 => shapes[0],
            _ => _medium.Group(shapes, evenOdd),
        };
    }

    /// <summary>The figure being drawn into the open path — begun at the current position where none is.</summary>
    private Figure Drawing() => _figure ?? Begun(_state.Position);

    private Figure Begun(LayoutPoint start)
    {
        _figure = new Figure(Picture(start));
        _figures!.Add(_figure);
        return _figure;
    }

    // ── Lines ───────────────────────────────────────────────────────────────

    public void MoveTo(LayoutPoint to)
    {
        _state = _state with { Position = to };
        _figure = null;
    }

    public void LineTo(LayoutPoint to) => PolylineTo([to]);

    public void PolylineTo(IReadOnlyList<LayoutPoint> points)
    {
        if (points.Count == 0) return;

        if (_path is not null)
        {
            var figure = Drawing();
            foreach (var point in points) figure.Segments.Add((false, default, default, Picture(point)));
        }
        else Lines([_state.Position, .. points]);

        _state = _state with { Position = points[^1] };
    }

    public void PolyBezierTo(IReadOnlyList<LayoutPoint> points)
    {
        var count = points.Count / 3 * 3;
        if (count == 0) return;

        if (_path is not null)
        {
            var figure = Drawing();
            for (var at = 0; at < count; at += 3)
                figure.Segments.Add((true, Picture(points[at]), Picture(points[at + 1]), Picture(points[at + 2])));
        }
        else Curves([_state.Position, .. points.Take(count)]);

        _state = _state with { Position = points[count - 1] };
    }

    public void Polyline(IReadOnlyList<LayoutPoint> points)
    {
        if (points.Count < 2) return;

        if (_path is not null)
        {
            var figure = Begun(points[0]);
            foreach (var point in points.Skip(1)) figure.Segments.Add((false, default, default, Picture(point)));
            _figure = null;
        }
        else Lines(points);
    }

    public void PolyPolyline(IReadOnlyList<IReadOnlyList<LayoutPoint>> lines)
    {
        foreach (var line in lines) Polyline(line);
    }

    public void PolyBezier(IReadOnlyList<LayoutPoint> points)
    {
        if (points.Count < 4) return;

        if (_path is not null)
        {
            var figure = Begun(points[0]);
            for (var at = 1; at + 2 < points.Count; at += 3)
                figure.Segments.Add((true, Picture(points[at]), Picture(points[at + 1]), Picture(points[at + 2])));
            _figure = null;
        }
        else Curves(points);
    }

    public void Polygon(IReadOnlyList<LayoutPoint> points) => PolyPolygon([points]);

    public void PolyPolygon(IReadOnlyList<IReadOnlyList<LayoutPoint>> polygons)
    {
        var drawn = polygons.Where(polygon => polygon.Count >= 2).ToList();
        if (drawn.Count == 0) return;

        if (_path is not null)
        {
            foreach (var polygon in drawn)
            {
                var figure = Begun(polygon[0]);
                foreach (var point in polygon.Skip(1)) figure.Segments.Add((false, default, default, Picture(point)));
                figure.Closed = true;
            }

            _figure = null;
            return;
        }

        var outline = _medium.Outline(evenOdd: !_state.Winding);
        foreach (var polygon in drawn)
        {
            outline.Begin(Picture(polygon[0]), filled: true, closed: true);
            foreach (var point in polygon.Skip(1)) outline.LineTo(Picture(point));
        }

        Paint(outline.Close());
    }

    private void Lines(IReadOnlyList<LayoutPoint> points)
    {
        if (Stroke() is not { } line) return;

        var outline = _medium.Outline();
        outline.Begin(Picture(points[0]), filled: false, closed: false);
        foreach (var point in points.Skip(1)) outline.LineTo(Picture(point));
        Put(new GeometryMark(outline.Close(), null, line));
    }

    private void Curves(IReadOnlyList<LayoutPoint> points)
    {
        if (Stroke() is not { } line) return;

        var outline = _medium.Outline();
        outline.Begin(Picture(points[0]), filled: false, closed: false);
        for (var at = 1; at + 2 < points.Count; at += 3) outline.BezierTo(Picture(points[at]), Picture(points[at + 1]), Picture(points[at + 2]));
        Put(new GeometryMark(outline.Close(), null, line));
    }

    // ── Shapes ──────────────────────────────────────────────────────────────

    public void Rectangle(LayoutRect box) => Shaped(_medium.Rectangle(Normal(box)));

    public void RoundRectangle(LayoutRect box, double cornerAcross, double cornerDown) =>
        Shaped(_medium.Rectangle(Normal(box), Math.Abs(cornerAcross) / 2, Math.Abs(cornerDown) / 2));

    public void Ellipse(LayoutRect box) => Shaped(_medium.Ellipse(Normal(box)));

    /// <summary>
    /// The part of the ellipse in <paramref name="box"/> from where a line from its centre through <paramref name="start"/> meets it, round
    /// to where one through <paramref name="end"/> does: an arc, or closed as a chord or a pie.
    /// </summary>
    public void Arc(LayoutRect box, LayoutPoint start, LayoutPoint end, ArcKind kind)
    {
        box = Normal(box);
        var (rx, ry) = (box.Width / 2, box.Height / 2);
        if (rx <= 0 || ry <= 0) return;

        var centre = new LayoutPoint(box.X + rx, box.Y + ry);
        var from = Math.Atan2(start.Y - centre.Y, start.X - centre.X);
        var to = Math.Atan2(end.Y - centre.Y, end.X - centre.X);
        LayoutPoint On(double angle)
        {
            var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
            var reach = 1 / Math.Sqrt((cos * cos / (rx * rx)) + (sin * sin / (ry * ry)));
            return new LayoutPoint(centre.X + (reach * cos), centre.Y + (reach * sin));
        }

        // The angles are the logical space's. Where its y runs up — as it does in every metric map mode — counter-clockwise there is the
        // way the angle rises; where it runs down, the way it falls.
        var logical = Logical;
        var flipped = (logical.M11 * logical.M22) - (logical.M12 * logical.M21) < 0;
        var rising = _state.Clockwise == flipped;
        var sweep = rising ? to - from : from - to;
        while (sweep <= 1e-9) sweep += 2 * Math.PI;

        var outline = _medium.Outline(evenOdd: !_state.Winding);
        var first = On(from);
        if (kind == ArcKind.Pie)
        {
            outline.Begin(centre, filled: true, closed: true);
            outline.LineTo(first);
        }
        else outline.Begin(first, filled: kind != ArcKind.Arc, closed: kind != ArcKind.Arc);

        // In quarters at most, as béziers would be — an arc's own large and sweep flags then never have to be worked out.
        var steps = (int)Math.Ceiling(sweep / (Math.PI / 2));
        var step = (rising ? sweep : -sweep) / steps;
        for (var at = 1; at <= steps; at++)
            outline.ArcTo(On(from + (step * at)), rx, ry, 0, large: false, clockwise: rising);

        var shape = outline.Close();
        if (kind != ArcKind.Arc)
        {
            Shaped(shape);
            return;
        }

        var carried = _medium.Transformed(shape, logical);
        if (_path is not null) _path.Add(carried);
        else if (Stroke() is { } line) Put(new GeometryMark(carried, null, line));
    }

    /// <summary>A closed shape in the metafile's units: into the path where one is being drawn, else filled with the brush and outlined with the pen.</summary>
    private void Shaped(LayoutShape logical)
    {
        var shape = _medium.Transformed(logical, Logical);
        if (_path is not null) _path.Add(shape);
        else Paint(shape);
    }

    private void Paint(LayoutShape shape)
    {
        var ink = Fill(_state.Brush);
        var line = Stroke();
        if (ink is not null || line is not null) Put(new GeometryMark(shape, ink, line));
    }

    /// <summary>A region filled with <paramref name="brush"/>, with no pen round it.</summary>
    public void FillRegion(IReadOnlyList<LayoutRect> boxes, GdiBrush brush, bool logical = false)
    {
        if (boxes.Count > 0 && Fill(brush) is { } ink) Put(new GeometryMark(Region(boxes, logical), ink, null));
    }

    /// <summary>A region outlined in <paramref name="brush"/>, so many units across and down.</summary>
    public void FrameRegion(IReadOnlyList<LayoutRect> boxes, GdiBrush brush, double across, double down, bool logical = false)
    {
        if (boxes.Count == 0 || Fill(brush) is not { } ink) return;

        var region = Region(boxes, logical);
        var inner = Region([.. boxes.Select(box => Inset(Normal(box), across, down))], logical);
        Put(new GeometryMark(_medium.Combine(region, inner, ShapeCombine.Exclude), ink, null));
    }

    /// <summary>A region inverted where it is drawn over.</summary>
    public void InvertRegion(IReadOnlyList<LayoutRect> boxes, bool logical = false)
    {
        if (boxes.Count > 0) Put(new GeometryMark(Region(boxes, logical), Ink(0xFFFFFF), null), new LayoutPaint(Blend: LayoutBlend.Difference));
    }

    private static LayoutRect Inset(LayoutRect box, double across, double down) =>
        new(box.X + across, box.Y + down, Math.Max(box.Width - (2 * across), 0), Math.Max(box.Height - (2 * down), 0));
}

/// <summary>Which of GDI's arcs a part of an ellipse is drawn as.</summary>
internal enum ArcKind
{
    Arc,
    Chord,
    Pie,
}
