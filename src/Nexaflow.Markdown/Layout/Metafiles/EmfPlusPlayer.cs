namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// The EMF+ records an enhanced metafile carries in its comments, played as GDI+ plays them. Once its header is read, the EMF+ records are
/// the picture and GDI's records beside them only stand in for them — skipped, but where a record hands the device back to GDI until the
/// next EMF+ one. Its units are the world's, carried by its world transform and its page's unit and scale to the reference device's pixels,
/// and from those to the picture's as the metafile's own records are.
/// </summary>
internal sealed partial class EmfPlusPlayer
{
    private const int Objects = 64;

    /// <summary>Where the world is drawn and what cuts it: what a save keeps and a restore or the end of a container puts back.</summary>
    private sealed record State(LayoutMatrix World, int PageUnit, double PageScale, LayoutShape? Clip);

    private readonly ILayoutMedium _medium;
    private readonly MetafileBytes _bytes;
    private readonly LayoutBuilder _into;
    private readonly LayoutMatrix _devicePicture;
    private readonly LayoutRect _whole;
    private readonly LayoutRect _reach;
    private readonly PlusObject?[] _objects = new PlusObject?[Objects];
    private readonly Dictionary<uint, State> _saved = [];

    private State _state = new(LayoutMatrix.Identity, 1, 1, null);
    private (double X, double Y) _dpi = (96, 96);
    private bool _video = true;

    // An object too big for one record, gathered from the records it is parted between until it is whole.
    private List<byte>? _gathering;
    private (int Kind, int Id, int Total) _gathered;

    public EmfPlusPlayer(ILayoutMedium medium, MetafileBytes bytes, LayoutBuilder into, LayoutMatrix devicePicture, LayoutRect whole)
    {
        _medium = medium;
        _bytes = bytes;
        _into = into;
        _devicePicture = devicePicture;
        _whole = whole;
        _reach = new LayoutRect(whole.X - whole.Width, whole.Y - whole.Height, whole.Width * 3, whole.Height * 3);
    }

    /// <summary>Whether an EMF+ header has been read: GDI's records then only stand in for what EMF+ draws.</summary>
    public bool Drawing { get; private set; }

    /// <summary>Whether the last EMF+ record handed the device to GDI, whose records then draw until the next EMF+ one.</summary>
    public bool HandedBack { get; private set; }

    /// <summary>The EMF+ records in a comment's <paramref name="length"/> bytes from <paramref name="at"/>.</summary>
    public void Play(int at, int length)
    {
        var bytes = _bytes;
        var end = Math.Min(at + length, bytes.Length);
        while (at + 12 <= end)
        {
            var type = bytes.U16(at);
            var flags = bytes.U16(at + 2);
            var size = (int)bytes.U32(at + 4);
            var data = (int)bytes.U32(at + 8);
            if (size < 12 || at + size > end) return;

            HandedBack = type == 0x4004;
            Record(type, flags, at + 12, Math.Min(data, size - 12));
            at += size;
        }
    }

    private void Record(int type, int flags, int at, int length)
    {
        var bytes = _bytes;
        var id = flags & 0xFF;
        var colour = (flags & 0x8000) != 0;
        var compressed = (flags & 0x4000) != 0;
        var relative = (flags & 0x0800) != 0;
        switch (type)
        {
            case 0x4001:
                Drawing = true;
                _video = (bytes.U32(at + 4) & 0x01) != 0;
                _dpi = (Math.Max(1, bytes.U32(at + 8)), Math.Max(1, bytes.U32(at + 12)));
                break;
            case 0x4008: Made(flags, at, length); break;
            case 0x4009: Fill(_medium.Rectangle(_whole), _medium.Ink(PlusObjects.Argb(bytes.U32(at)))); break;
            case 0x400A: FillRects(colour, bytes.U32(at), bytes.I32(at + 4), at + 8, compressed); break;
            case 0x400B: DrawRects(id, bytes.I32(at), at + 4, compressed); break;
            case 0x400C:
                var corners = Points(at + 8, bytes.I32(at + 4), compressed, relative);
                FillWorld(colour, bytes.U32(at), Outline(corners, closed: true), evenOdd: true);
                break;
            case 0x400D: StrokeFigures(id, [new PlusFigure(Points(at + 4, bytes.I32(at), compressed, relative), Lines(bytes.I32(at)), (flags & 0x2000) != 0)]); break;
            case 0x400E: FillWorld(colour, bytes.U32(at), _medium.Ellipse(Box(at + 4, compressed)), evenOdd: true); break;
            case 0x400F: StrokeWorld(id, _medium.Ellipse(Box(at, compressed))); break;
            case 0x4010: FillWorld(colour, bytes.U32(at), Arc(Box(at + 12, compressed), bytes.F32(at + 4), bytes.F32(at + 8), pie: true), evenOdd: true); break;
            case 0x4011: StrokeWorld(id, Arc(Box(at + 8, compressed), bytes.F32(at), bytes.F32(at + 4), pie: true)); break;
            case 0x4012: StrokeWorld(id, Arc(Box(at + 8, compressed), bytes.F32(at), bytes.F32(at + 4), pie: false)); break;
            case 0x4013: if (_objects[id] is PlusRegion region && Brushed(colour, bytes.U32(at)) is { } regionInk) Fill(Region(region.Root), regionInk); break;
            case 0x4014: if (_objects[id] is PlusPath filled) FillWorld(colour, bytes.U32(at), PathShape(filled.Figures, !filled.Winding), !filled.Winding); break;
            case 0x4015: if (_objects[id] is PlusPath stroked) StrokeFigures((int)bytes.U32(at), stroked.Figures); break;
            case 0x4016:
                var winding = (flags & 0x2000) != 0;
                FillWorld(colour, bytes.U32(at), Curve(Points(at + 12, bytes.I32(at + 8), compressed, relative), bytes.F32(at + 4), closed: true, !winding),
                          !winding);
                break;
            case 0x4017: StrokeWorld(id, Curve(Points(at + 8, bytes.I32(at + 4), compressed, relative), bytes.F32(at), closed: true, evenOdd: true)); break;
            case 0x4018: DrawCurve(id, at, compressed); break;
            case 0x4019:
                var count = bytes.I32(at);
                StrokeFigures(id, [new PlusFigure(Points(at + 4, count, compressed, relative), Beziers(count), false)]);
                break;
            case 0x401A: DrawImage(id, at, compressed); break;
            case 0x401B: DrawImagePoints(id, at, compressed, relative); break;
            case 0x401C: DrawString(id, colour, at); break;
            case 0x4025: _saved[bytes.U32(at)] = _state; break;
            case 0x4026 or 0x4029: Restore(bytes.U32(at)); break;
            case 0x4027: BeginContainer(id, at); break;
            case 0x4028: _saved[bytes.U32(at)] = _state; break;
            case 0x402A: _state = _state with { World = PlusObjects.Matrix(bytes, at) }; break;
            case 0x402B: _state = _state with { World = LayoutMatrix.Identity }; break;
            case 0x402C: Transform(PlusObjects.Matrix(bytes, at), flags); break;
            case 0x402D: Transform(new LayoutMatrix(1, 0, 0, 1, bytes.F32(at), bytes.F32(at + 4)), flags); break;
            case 0x402E: Transform(new LayoutMatrix(bytes.F32(at), 0, 0, bytes.F32(at + 4), 0, 0), flags); break;
            case 0x402F:
                var angle = bytes.F32(at) * Math.PI / 180;
                Transform(new LayoutMatrix(Math.Cos(angle), Math.Sin(angle), -Math.Sin(angle), Math.Cos(angle), 0, 0), flags);
                break;
            case 0x4030: _state = _state with { PageUnit = id, PageScale = bytes.F32(at) is var scale and > 0 ? scale : 1 }; break;
            case 0x4031: _state = _state with { Clip = null }; break;
            case 0x4032: Clipped((flags >> 8) & 0xF, _medium.Transformed(_medium.Rectangle(Normal(Box(at, false))), World)); break;
            case 0x4033: if (_objects[id] is PlusPath clipPath) Clipped((flags >> 8) & 0xF, PathShape(clipPath.Figures, !clipPath.Winding, World)); break;
            case 0x4034: if (_objects[id] is PlusRegion clipRegion) Clipped((flags >> 8) & 0xF, Region(clipRegion.Root)); break;
            case 0x4035: OffsetClip(bytes.F32(at), bytes.F32(at + 4)); break;
            case 0x4036: DrawDriverString(id, colour, at); break;
        }
    }

    // ── Objects ─────────────────────────────────────────────────────────────

    /// <summary>An object made: read whole, or gathered from the records it is parted between and read once whole.</summary>
    private void Made(int flags, int at, int length)
    {
        var (kind, id) = ((flags >> 8) & 0x7F, flags & 0xFF);
        if ((flags & 0x8000) == 0)
        {
            _gathering = null;
            _objects[id] = PlusObjects.Read(_medium, _bytes, kind, at, length);
            return;
        }

        var total = (int)_bytes.U32(at);
        if (_gathering is null || _gathered != (kind, id, total))
        {
            _gathering = new List<byte>(Math.Clamp(total, 0, 64 * 1024 * 1024));
            _gathered = (kind, id, total);
        }

        _gathering.AddRange(_bytes.Slice(at + 4, length - 4));
        if (_gathering.Count < total) return;

        var whole = new MetafileBytes([.. _gathering]);
        _gathering = null;
        _objects[id] = PlusObjects.Read(_medium, whole, kind, 0, whole.Length);
    }

    // ── Where the world is drawn ────────────────────────────────────────────

    /// <summary>How many of the reference device's pixels one of a unit is: 1 display, 2 pixel, 3 point, 4 inch, 5 document, 6 millimetre.</summary>
    private (double X, double Y) UnitPixels(int unit) => unit switch
    {
        1 => _video ? (1, 1) : (_dpi.X / 100, _dpi.Y / 100),
        3 => (_dpi.X / 72, _dpi.Y / 72),
        4 => (_dpi.X, _dpi.Y),
        5 => (_dpi.X / 300, _dpi.Y / 300),
        6 => (_dpi.X / 25.4, _dpi.Y / 25.4),
        _ => (1, 1),
    };

    /// <summary>The world's units to the picture's, as they stand now.</summary>
    private LayoutMatrix World
    {
        get
        {
            var (x, y) = UnitPixels(_state.PageUnit);
            return _state.World * new LayoutMatrix(x * _state.PageScale, 0, 0, y * _state.PageScale, 0, 0) * _devicePicture;
        }
    }

    /// <summary>How many of the world's units one of <paramref name="unit"/> is, down the page.</summary>
    private double WorldUnits(int unit) => unit == 0 ? 1 : UnitPixels(unit).Y / (UnitPixels(_state.PageUnit).Y * _state.PageScale);

    private static double Scale(LayoutMatrix matrix) => Math.Sqrt(Math.Abs((matrix.M11 * matrix.M22) - (matrix.M12 * matrix.M21)));

    /// <summary>The world transform with <paramref name="by"/> after it where the flags say append, else before it.</summary>
    private void Transform(LayoutMatrix by, int flags) =>
        _state = _state with { World = (flags & 0x2000) != 0 ? _state.World * by : by * _state.World };

    private void Restore(uint index)
    {
        if (!_saved.Remove(index, out var state)) return;
        _state = state;
    }

    /// <summary>A container begun: the state saved, and the world mapped so its source rectangle, in its unit, lands on its destination.</summary>
    private void BeginContainer(int unit, int at)
    {
        var bytes = _bytes;
        var destination = Box(at, false);
        var source = Box(at + 16, false);
        _saved[bytes.U32(at + 32)] = _state;
        if (source.Width == 0 || source.Height == 0) return;

        var units = WorldUnits(unit);
        var (across, down) = (destination.Width / (source.Width * units), destination.Height / (source.Height * units));
        var container = new LayoutMatrix(1, 0, 0, 1, -source.X * units, -source.Y * units)
                        * new LayoutMatrix(across, 0, 0, down, destination.X, destination.Y);
        _state = _state with { World = container * _state.World };
    }

    // ── Clipping ────────────────────────────────────────────────────────────

    /// <summary>A shape, in the picture's units, combined with the clip: 0 replacing it, 1 cut to, 2 added, 3 either not both, 4 taken from it, 5 less it.</summary>
    private void Clipped(int combine, LayoutShape shape)
    {
        var now = _state.Clip;
        var next = combine switch
        {
            0 => shape,
            1 => now is null ? shape : _medium.Combine(now, shape, ShapeCombine.Intersect),
            2 => now is null ? null : _medium.Combine(now, shape, ShapeCombine.Union),
            3 => _medium.Combine(now ?? Everywhere, shape, ShapeCombine.Xor),
            4 => _medium.Combine(now ?? Everywhere, shape, ShapeCombine.Exclude),
            5 => now is null ? _medium.Rectangle(default) : _medium.Combine(shape, now, ShapeCombine.Exclude),
            _ => now,
        };

        _state = _state with { Clip = next };
    }

    private LayoutShape Everywhere => _medium.Rectangle(_reach);

    private void OffsetClip(double x, double y)
    {
        if (_state.Clip is not { } clip) return;

        var by = World.Transform(new LayoutVector(x, y));
        _state = _state with { Clip = _medium.Transformed(clip, new LayoutMatrix(1, 0, 0, 1, by.X, by.Y)) };
    }

    /// <summary>A region in the picture's units: its rectangles and paths as the world carries them, combined as its tree says.</summary>
    private LayoutShape Region(PlusRegionNode node) => node switch
    {
        PlusRegionBox box => _medium.Transformed(_medium.Rectangle(Normal(box.Box)), World),
        PlusRegionPath path => PathShape(path.Path.Figures, !path.Path.Winding, World),
        PlusRegionEverything { Empty: true } => _medium.Rectangle(default),
        PlusRegionEverything => Everywhere,
        PlusRegionCombined combined => combined.Combine switch
        {
            1 => _medium.Combine(Region(combined.Left), Region(combined.Right), ShapeCombine.Intersect),
            2 => _medium.Combine(Region(combined.Left), Region(combined.Right), ShapeCombine.Union),
            3 => _medium.Combine(Region(combined.Left), Region(combined.Right), ShapeCombine.Xor),
            4 => _medium.Combine(Region(combined.Left), Region(combined.Right), ShapeCombine.Exclude),
            _ => _medium.Combine(Region(combined.Right), Region(combined.Left), ShapeCombine.Exclude),
        },
        _ => Everywhere,
    };

    // ── Shapes ──────────────────────────────────────────────────────────────

    private LayoutRect Box(int at, bool compressed) => compressed
        ? new LayoutRect(_bytes.I16(at), _bytes.I16(at + 2), _bytes.I16(at + 4), _bytes.I16(at + 6))
        : new LayoutRect(_bytes.F32(at), _bytes.F32(at + 4), _bytes.F32(at + 8), _bytes.F32(at + 12));

    private LayoutPoint[] Points(int at, int count, bool compressed, bool relative) =>
        PlusObjects.Points(_bytes, ref at, count, compressed, relative);

    private static bool[] Lines(int count) => new bool[Math.Max(count, 0)];

    /// <summary>Which points of a run of béziers — a start, then three to each — are a bézier's.</summary>
    private static bool[] Beziers(int count) => [.. Enumerable.Range(0, Math.Max(count, 0)).Select(index => index > 0)];

    private LayoutShape Outline(IReadOnlyList<LayoutPoint> points, bool closed)
    {
        var outline = _medium.Outline();
        if (points.Count == 0) return outline.Close();

        outline.Begin(points[0], filled: closed, closed: closed);
        foreach (var point in points.Skip(1)) outline.LineTo(point);
        return outline.Close();
    }

    /// <summary>A path's figures as one shape, in the world's units — or carried by <paramref name="by"/>, point by point, where it is given.</summary>
    private LayoutShape PathShape(IReadOnlyList<PlusFigure> figures, bool evenOdd, LayoutMatrix? by = null)
    {
        var outline = _medium.Outline(evenOdd);
        LayoutPoint Put(LayoutPoint point) => by is { } matrix ? matrix.Transform(point) : point;
        foreach (var figure in figures)
        {
            var points = figure.Points;
            if (points.Count == 0) continue;

            outline.Begin(Put(points[0]), filled: true, closed: figure.Closed);
            for (var index = 1; index < points.Count; index++)
                if (figure.Curves[index] && index + 2 < points.Count && figure.Curves[index + 1] && figure.Curves[index + 2])
                {
                    outline.BezierTo(Put(points[index]), Put(points[index + 1]), Put(points[index + 2]));
                    index += 2;
                }
                else outline.LineTo(Put(points[index]));
        }

        return outline.Close();
    }

    /// <summary>The part of the ellipse in <paramref name="box"/> from <paramref name="start"/> degrees round <paramref name="sweep"/>, clockwise — closed to its centre where a pie.</summary>
    private LayoutShape Arc(LayoutRect box, double start, double sweep, bool pie)
    {
        var (rx, ry) = (box.Width / 2, box.Height / 2);
        var centre = new LayoutPoint(box.X + rx, box.Y + ry);
        LayoutPoint On(double degrees)
        {
            // GDI+ measures an ellipse's angles as a circle's, then squeezes the circle to the ellipse.
            var radians = degrees * Math.PI / 180;
            var (cos, sin) = (Math.Cos(radians), Math.Sin(radians));
            var reach = rx > 0 && ry > 0 ? 1 / Math.Sqrt((cos * cos / (rx * rx)) + (sin * sin / (ry * ry))) : 0;
            return new LayoutPoint(centre.X + (reach * cos), centre.Y + (reach * sin));
        }

        sweep = Math.Clamp(sweep, -360, 360);
        var outline = _medium.Outline();
        if (pie)
        {
            outline.Begin(centre, filled: true, closed: true);
            outline.LineTo(On(start));
        }
        else outline.Begin(On(start), filled: false, closed: false);

        var steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / 90));
        for (var index = 1; index <= steps; index++)
            outline.ArcTo(On(start + (sweep * index / steps)), rx, ry, 0, large: false, clockwise: sweep > 0);
        return outline.Close();
    }

    /// <summary>A cardinal spline through the points as béziers, as GDI+ draws one: each control point a tenth-of-three of its tension along the chord about it.</summary>
    private LayoutShape Curve(IReadOnlyList<LayoutPoint> points, double tension, bool closed, bool evenOdd)
    {
        var outline = _medium.Outline(evenOdd);
        if (points.Count < 2) return outline.Close();

        var count = points.Count;
        var t = tension * 0.3;
        LayoutPoint At(int index) => closed ? points[((index % count) + count) % count] : points[Math.Clamp(index, 0, count - 1)];
        outline.Begin(points[0], filled: closed, closed: closed);
        var segments = closed ? count : count - 1;
        for (var index = 0; index < segments; index++)
        {
            var (before, from, to, after) = (At(index - 1), At(index), At(index + 1), At(index + 2));
            var first = new LayoutPoint(from.X + (t * (to.X - before.X)), from.Y + (t * (to.Y - before.Y)));
            var second = new LayoutPoint(to.X - (t * (after.X - from.X)), to.Y - (t * (after.Y - from.Y)));
            outline.BezierTo(first, second, to);
        }

        return outline.Close();
    }

    private static LayoutRect Normal(LayoutRect box) =>
        new(Math.Min(box.X, box.X + box.Width), Math.Min(box.Y, box.Y + box.Height), Math.Abs(box.Width), Math.Abs(box.Height));

    // ── Filling ─────────────────────────────────────────────────────────────

    /// <summary>The ink a brush paints in, its own space carried as the world is now — or the colour itself, where the record says it gives one.</summary>
    private LayoutInk? Brushed(bool colour, uint brush) =>
        colour ? _medium.Ink(PlusObjects.Argb(brush)) : brush < Objects && _objects[brush] is PlusBrush made ? Ink(made) : null;

    private LayoutInk? Ink(PlusBrush brush)
    {
        var world = World;
        return brush switch
        {
            PlusSolid solid => _medium.Ink(solid.Colour),
            PlusHatch hatch => MetafileHatches.Ink(_medium, hatch.Style, hatch.Fore, hatch.Back, GdiDevice.ScreenPixel, _reach),
            PlusLinear linear => _medium.LinearGradient(linear.Stops, new LayoutPoint(linear.Box.X, linear.Box.Y),
                                                        new LayoutPoint(linear.Box.X + linear.Box.Width, linear.Box.Y), linear.Transform * world),
            PlusPathGradient gradient => _medium.RadialGradient(gradient.Stops,
                new LayoutPoint(gradient.Around.X + (gradient.Around.Width / 2), gradient.Around.Y + (gradient.Around.Height / 2)),
                Math.Max(gradient.Around.Width / 2, 1e-3), Math.Max(gradient.Around.Height / 2, 1e-3), gradient.Centre, gradient.Transform * world),
            PlusTexture texture => Tiled(texture.Image, texture.Transform * world),
            _ => null,
        };
    }

    /// <summary>A picture repeated, a pixel of it to a unit of the space <paramref name="placement"/> carries.</summary>
    private LayoutInk? Tiled(PlusImage image, LayoutMatrix placement)
    {
        var box = new LayoutRect(0, 0, image.Across, image.Down);
        if (image.Laid is { } laid)
            return _medium.TileInk(laid.Tree.Root, new LayoutRect(0, 0, laid.Width, laid.Height), new LayoutVector(laid.Width, laid.Height),
                                   image.LaidToPixels * placement, _reach);
        if (image.Picture is not { } picture) return null;

        var build = new LayoutBuilder(_medium);
        build.Open("emf-plus-texture", stops: LayoutStops.None);
        build.Draw(new PictureMark(picture, box));
        build.Covers(box);
        build.Close();
        return _medium.TileInk(build.Seal().Root, box, new LayoutVector(box.Width, box.Height), placement, _reach);
    }

    /// <summary>A shape in the world's units filled with a brush or a colour.</summary>
    private void FillWorld(bool colour, uint brush, LayoutShape world, bool evenOdd)
    {
        if (Brushed(colour, brush) is { } ink) Fill(_medium.Transformed(world, World), ink);
    }

    private void FillRects(bool colour, uint brush, int count, int at, bool compressed)
    {
        if (Brushed(colour, brush) is not { } ink) return;

        count = Math.Clamp(count, 0, Math.Max(0, (_bytes.Length - at) / (compressed ? 8 : 16)));
        var world = World;
        var shapes = new List<LayoutShape>(count);
        for (var index = 0; index < count; index++)
            shapes.Add(_medium.Transformed(_medium.Rectangle(Normal(Box(at + (index * (compressed ? 8 : 16)), compressed))), world));
        if (shapes.Count > 0) Fill(shapes.Count == 1 ? shapes[0] : _medium.Group(shapes, evenOdd: false), ink);
    }

    private void Fill(LayoutShape shape, LayoutInk ink) => Put(new GeometryMark(shape, ink, null));

    // ── Laying ──────────────────────────────────────────────────────────────

    private void Put(LayoutMark mark) => Put(() => _into.Draw(mark));

    /// <summary>What <paramref name="draw"/> lays, cut to the clip as it stands.</summary>
    private void Put(Action draw)
    {
        var clip = _state.Clip;
        if (clip is not null) _into.Open("emf-plus-clip", stops: LayoutStops.None, paints: new LayoutPaint(Clip: clip));
        draw();
        if (clip is not null) _into.Close();
    }
}
