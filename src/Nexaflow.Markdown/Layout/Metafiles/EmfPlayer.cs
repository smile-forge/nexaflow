namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>
/// An enhanced metafile played onto a <see cref="GdiDevice"/>: its header sizes the picture — its frame, in hundredths of a millimetre — and
/// says how many of the device's pixels a millimetre is; every record after it sets the device or draws on it, as GDI plays it. EMF+ records
/// riding in its comments are played by <see cref="EmfPlusPlayer"/> where the metafile says they are all of it, or where it says GDI's
/// records only stand in for them.
/// </summary>
internal sealed class EmfPlayer
{
    private const double DipsPerMillimetre = 96 / 25.4;

    private readonly ILayoutMedium _medium;
    private readonly MetafileBytes _bytes;
    private readonly LayoutBuilder _into;
    private readonly GdiObject?[] _objects;
    private GdiDevice _device = null!;

    private EmfPlayer(ILayoutMedium medium, byte[] bytes)
    {
        _medium = medium;
        _bytes = new MetafileBytes(bytes);
        _into = new LayoutBuilder(medium);
        _objects = new GdiObject?[Math.Clamp((int)_bytes.U16(56), 1, 65535)];
    }

    /// <summary>Whether <paramref name="bytes"/> open as an enhanced metafile does: its header record, " EMF" forty bytes in.</summary>
    public static bool Names(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 88 && BitConverter.ToUInt32(bytes) == 1 && BitConverter.ToUInt32(bytes[40..]) == 0x464D4520;

    /// <summary>The metafile laid, and its size in device-independent pixels; null where its header sizes nothing.</summary>
    public static (LayoutTree Tree, double Width, double Height)? Laid(ILayoutMedium medium, byte[] bytes) =>
        Names(bytes) ? new EmfPlayer(medium, bytes).Lay() : null;

    /// <summary>
    /// How many of an enhanced metafile's reference device's pixels make an inch, and where its frame begins in them: the pixels GDI+ names
    /// a part of it in, drawing it as a picture.
    /// </summary>
    public static (double X, double Y, LayoutPoint Origin)? Resolution(byte[] bytes)
    {
        var read = new MetafileBytes(bytes);
        var (millimetresAcross, millimetresDown) = (read.I32(80), read.I32(84));
        var (x, y) = millimetresAcross > 0 && millimetresDown > 0 ? (read.I32(72) * 25.4 / millimetresAcross, read.I32(76) * 25.4 / millimetresDown) : (0, 0);
        if (x <= 0 || y <= 0) return null;

        return (x, y, new LayoutPoint(read.I32(24) / 2540.0 * x, read.I32(28) / 2540.0 * y));
    }

    private (LayoutTree Tree, double Width, double Height)? Lay()
    {
        var bytes = _bytes;

        // How many of the reference device's pixels make a millimetre: from its size in micrometres where the header is long enough to
        // say, else from its size in whole millimetres.
        var (pixelsAcross, pixelsDown) = (bytes.I32(72), bytes.I32(76));
        var headerSize = bytes.U32(4);
        var (microAcross, microDown) = headerSize >= 108 ? (bytes.I32(100), bytes.I32(104)) : (0, 0);
        var (millimetresAcross, millimetresDown) = microAcross > 0 && microDown > 0
            ? (microAcross / 1000.0, microDown / 1000.0)
            : (bytes.I32(80), bytes.I32(84));
        if (pixelsAcross <= 0 || pixelsDown <= 0 || millimetresAcross <= 0 || millimetresDown <= 0) return null;

        var perMillimetre = (pixelsAcross / millimetresAcross, pixelsDown / millimetresDown);

        // The frame — inclusive, in hundredths of a millimetre — is the picture; where it is empty, the bounds of what is drawn, in pixels.
        var (left, top, right, bottom) = (bytes.I32(24) / 100.0, bytes.I32(28) / 100.0, bytes.I32(32) / 100.0, bytes.I32(36) / 100.0);
        if (right <= left || bottom <= top)
        {
            (left, top) = (bytes.I32(8) / perMillimetre.Item1, bytes.I32(12) / perMillimetre.Item2);
            (right, bottom) = ((bytes.I32(16) + 1) / perMillimetre.Item1, (bytes.I32(20) + 1) / perMillimetre.Item2);
        }

        var width = (right - left) * DipsPerMillimetre;
        var height = (bottom - top) * DipsPerMillimetre;
        if (width <= 0 || height <= 0 || width > 100_000 || height > 100_000) return null;

        var across = DipsPerMillimetre / perMillimetre.Item1;
        var down = DipsPerMillimetre / perMillimetre.Item2;
        var devicePicture = new LayoutMatrix(across, 0, 0, down, -left * DipsPerMillimetre, -top * DipsPerMillimetre);
        var whole = new LayoutRect(0, 0, width, height);
        _device = new GdiDevice(_medium, _into, devicePicture, whole, perMillimetre);

        _into.Open("emf-picture", stops: LayoutStops.None, paints: new LayoutPaint(Clip: _medium.Rectangle(whole)));
        var plus = new EmfPlusPlayer(_medium, _bytes, _into, devicePicture, whole);
        Play(plus);
        _device.Flush();
        _into.Covers(whole);
        _into.Close();

        return (_into.Seal(), width, height);
    }

    private void Play(EmfPlusPlayer plus)
    {
        var bytes = _bytes;
        for (var at = 0; bytes.Has(at, 8);)
        {
            var type = bytes.U32(at);
            var size = (int)bytes.U32(at + 4);
            if (size < 8 || !bytes.Has(at, size)) return;
            if (type == 14) return;

            // EMF+ rides in comments; where it draws, GDI's records that stand in for it are skipped until it hands the device back.
            if (type == 70 && size >= 16 && bytes.U32(at + 12) == 0x2B464D45)
            {
                _device.Flush();
                plus.Play(at + 16, Math.Min((int)bytes.U32(at + 8), size - 12) - 4);
            }
            else if (!plus.Drawing || plus.HandedBack) Record(type, at, size);

            at += size;
        }
    }

    private void Record(uint type, int at, int size)
    {
        var bytes = _bytes;
        var device = _device;
        switch (type)
        {
            case 2: device.PolyBezier(Points(at + 28, bytes.I32(at + 24), wide: true)); break;
            case 3: device.Polygon(Points(at + 28, bytes.I32(at + 24), wide: true)); break;
            case 4: device.Polyline(Points(at + 28, bytes.I32(at + 24), wide: true)); break;
            case 5: device.PolyBezierTo(Points(at + 28, bytes.I32(at + 24), wide: true)); break;
            case 6: device.PolylineTo(Points(at + 28, bytes.I32(at + 24), wide: true)); break;
            case 7: device.PolyPolyline(Polys(at, wide: true)); break;
            case 8: device.PolyPolygon(Polys(at, wide: true)); break;
            case 9: device.WindowExtent(bytes.I32(at + 8), bytes.I32(at + 12)); break;
            case 10: device.WindowOrigin(bytes.I32(at + 8), bytes.I32(at + 12)); break;
            case 11: device.ViewportExtent(bytes.I32(at + 8), bytes.I32(at + 12)); break;
            case 12: device.ViewportOrigin(bytes.I32(at + 8), bytes.I32(at + 12)); break;
            case 15: device.FillRegion([new LayoutRect(bytes.I32(at + 8), bytes.I32(at + 12), 1, 1)], new GdiBrush(GdiBrush.Solid, bytes.U32(at + 16) & 0xFFFFFF, 0), logical: true); break;
            case 17: device.MapMode(bytes.I32(at + 8)); break;
            case 18: device.BackMode(bytes.I32(at + 8)); break;
            case 19: device.FillMode(bytes.I32(at + 8)); break;
            case 22: device.TextAlign(bytes.U32(at + 8)); break;
            case 24: device.TextColour(bytes.U32(at + 8)); break;
            case 25: device.BackColour(bytes.U32(at + 8)); break;
            case 26: device.OffsetClip(bytes.I32(at + 8), bytes.I32(at + 12)); break;
            case 27: device.MoveTo(Point(at + 8)); break;
            case 28: device.SetMetaRegion(); break;
            case 29: device.ExcludeClip(Box(at + 8)); break;
            case 30: device.IntersectClip(Box(at + 8)); break;
            case 31: device.ScaleViewportExtent(bytes.I32(at + 8), bytes.I32(at + 12), bytes.I32(at + 16), bytes.I32(at + 20)); break;
            case 32: device.ScaleWindowExtent(bytes.I32(at + 8), bytes.I32(at + 12), bytes.I32(at + 16), bytes.I32(at + 20)); break;
            case 33: device.Save(); break;
            case 34: device.Restore(bytes.I32(at + 8)); break;
            case 35: device.World(Matrix(at + 8)); break;
            case 36: device.ModifyWorld(Matrix(at + 8), bytes.I32(at + 32)); break;
            case 37: Selected(bytes.U32(at + 8)); break;
            case 38: Made(bytes.U32(at + 8), new GdiPen((int)bytes.U32(at + 12), bytes.I32(at + 16), bytes.U32(at + 24), Geometric: false)); break;
            case 39: Made(bytes.U32(at + 8), Brush((int)bytes.U32(at + 12), bytes.U32(at + 16), (int)bytes.U32(at + 20))); break;
            case 40: Deleted(bytes.U32(at + 8)); break;
            case 41: AngleArc(at); break;
            case 42: device.Ellipse(Box(at + 8)); break;
            case 43: device.Rectangle(Box(at + 8)); break;
            case 44: device.RoundRectangle(Box(at + 8), bytes.I32(at + 24), bytes.I32(at + 28)); break;
            case 45: device.Arc(Box(at + 8), Point(at + 24), Point(at + 32), ArcKind.Arc); break;
            case 46: device.Arc(Box(at + 8), Point(at + 24), Point(at + 32), ArcKind.Chord); break;
            case 47: device.Arc(Box(at + 8), Point(at + 24), Point(at + 32), ArcKind.Pie); break;
            case 49 or 99 or 122: Made(bytes.U32(at + 8), GdiKept.Instance); break;
            case 54: device.LineTo(Point(at + 8)); break;
            case 55: ArcTo(at); break;
            case 56: PolyDraw(at, wide: true); break;
            case 57: device.ArcDirection(bytes.I32(at + 8)); break;
            case 58: device.MiterLimit(bytes.U32(at + 8)); break;
            case 59: device.BeginPath(); break;
            case 60: device.EndPath(); break;
            case 61: device.CloseFigure(); break;
            case 62: device.FillPath(); break;
            case 63: device.StrokeAndFillPath(); break;
            case 64: device.StrokePath(); break;
            case 67: device.SelectClipPath(bytes.I32(at + 8)); break;
            case 68: device.AbortPath(); break;
            case 71: if (Object(bytes.U32(at + 28)) is GdiBrush filled) device.FillRegion(Region(at + 32, (int)bytes.U32(at + 24)), filled); break;
            case 72:
                if (Object(bytes.U32(at + 28)) is GdiBrush framed)
                    device.FrameRegion(Region(at + 40, (int)bytes.U32(at + 24)), framed, bytes.I32(at + 32), bytes.I32(at + 36));
                break;
            case 73: device.InvertRegion(Region(at + 28, (int)bytes.U32(at + 24))); break;
            case 74: device.FillRegion(Region(at + 28, (int)bytes.U32(at + 24)), CurrentBrush); break;
            case 75: device.SelectClipRegion(bytes.I32(at + 12), Region(at + 16, (int)bytes.U32(at + 8))); break;
            case 76: Blitted(at, size, stretched: false, alpha: false); break;
            case 77: Blitted(at, size, stretched: true, alpha: false); break;
            case 80: DibitsToDevice(at); break;
            case 81: StretchDibits(at); break;
            case 82: Made(bytes.U32(at + 8), Font(at + 12)); break;
            case 83: Words(at, wide: false); break;
            case 84: Words(at, wide: true); break;
            case 85: device.PolyBezier(Points(at + 28, bytes.I32(at + 24), wide: false)); break;
            case 86: device.Polygon(Points(at + 28, bytes.I32(at + 24), wide: false)); break;
            case 87: device.Polyline(Points(at + 28, bytes.I32(at + 24), wide: false)); break;
            case 88: device.PolyBezierTo(Points(at + 28, bytes.I32(at + 24), wide: false)); break;
            case 89: device.PolylineTo(Points(at + 28, bytes.I32(at + 24), wide: false)); break;
            case 90: device.PolyPolyline(Polys(at, wide: false)); break;
            case 91: device.PolyPolygon(Polys(at, wide: false)); break;
            case 92: PolyDraw(at, wide: false); break;
            case 93 or 94: Made(bytes.U32(at + 8), PatternBrush(at)); break;
            case 95: Made(bytes.U32(at + 8), ExtendedPen(at)); break;
            case 96 or 97: PolyWords(at, wide: type == 97); break;
            case 114: Blitted(at, size, stretched: true, alpha: true); break;
            case 116: Blitted(at, size, stretched: true, alpha: false, transparent: true); break;
            case 118: Gradient(at); break;
        }
    }

    // ── Objects ─────────────────────────────────────────────────────────────

    private GdiBrush CurrentBrush => _current ?? GdiBrush.White;

    private GdiBrush? _current;

    private void Made(uint index, GdiObject made)
    {
        if (index < _objects.Length) _objects[index] = made;
    }

    private void Deleted(uint index)
    {
        if (index < _objects.Length) _objects[index] = null;
    }

    /// <summary>The object an index names: one of the stock objects where its high bit is set, else one the metafile made.</summary>
    private GdiObject? Object(uint index) =>
        (index & 0x80000000) != 0 ? GdiStock.Of((int)(index & 0x7FFFFFFF)) : index < _objects.Length ? _objects[index] : null;

    private void Selected(uint index)
    {
        if (Object(index) is not { } chosen) return;

        if (chosen is GdiBrush brush) _current = brush;
        _device.Select(chosen);
    }

    private static GdiBrush Brush(int style, uint colour, int hatch) => style switch
    {
        0 => new GdiBrush(GdiBrush.Solid, colour & 0xFFFFFF, 0),
        2 => new GdiBrush(GdiBrush.Hatched, colour & 0xFFFFFF, hatch),
        _ => new GdiBrush(GdiBrush.None, 0, 0),
    };

    private GdiBrush PatternBrush(int at)
    {
        var bytes = _bytes;
        var info = bytes.Slice(at + (int)bytes.U32(at + 16), (int)bytes.U32(at + 20));
        var bits = bytes.Slice(at + (int)bytes.U32(at + 24), (int)bytes.U32(at + 28));
        var (across, down) = DeviceBitmaps.Size(info);
        return DeviceBitmaps.Picture(_medium, info, bits, alpha: false) is { } pattern
            ? new GdiBrush(GdiBrush.Patterned, 0, 0, pattern, across, down)
            : new GdiBrush(GdiBrush.Solid, 0, 0);
    }

    /// <summary>A pen made with its full description: geometric where its type says, its brush's colour, its width in the metafile's units.</summary>
    private GdiPen ExtendedPen(int at)
    {
        var bytes = _bytes;
        var style = (int)bytes.U32(at + 28);
        var geometric = (style & 0x00010000) != 0;
        var brushStyle = bytes.U32(at + 36);
        var steps = (style & 0xF) == GdiPen.UserStyle
            ? Enumerable.Range(0, Math.Clamp((int)bytes.U32(at + 48), 0, 16)).Select(index => (double)bytes.U32(at + 52 + (index * 4))).ToArray()
            : null;
        return new GdiPen(brushStyle == 1 ? GdiPen.None | (style & ~0xF) : style & 0xFFFF, bytes.U32(at + 32), bytes.U32(at + 40) & 0xFFFFFF, geometric,
                          steps);
    }

    /// <summary>A font as its LOGFONTW says: height, angle, weight, slant, lines and its face's name, thirty-two characters at most.</summary>
    private GdiFont Font(int at)
    {
        var bytes = _bytes;
        return new GdiFont(bytes.I32(at), bytes.I32(at + 8), bytes.I32(at + 16), bytes.U8(at + 20) != 0, bytes.U8(at + 21) != 0,
                           bytes.U8(at + 22) != 0, bytes.Named(at + 28, 32, wide: true), bytes.U8(at + 23));
    }

    // ── Geometry ────────────────────────────────────────────────────────────

    private LayoutPoint Point(int at) => new(_bytes.I32(at), _bytes.I32(at + 4));

    /// <summary>A rectangle written left, top, right, bottom.</summary>
    private LayoutRect Box(int at)
    {
        var bytes = _bytes;
        var (left, top) = (bytes.I32(at), bytes.I32(at + 4));
        return new LayoutRect(left, top, bytes.I32(at + 8) - left, bytes.I32(at + 12) - top);
    }

    private LayoutMatrix Matrix(int at)
    {
        var bytes = _bytes;
        return new LayoutMatrix(bytes.F32(at), bytes.F32(at + 4), bytes.F32(at + 8), bytes.F32(at + 12), bytes.F32(at + 16), bytes.F32(at + 20));
    }

    private LayoutPoint[] Points(int at, int count, bool wide)
    {
        var step = wide ? 8 : 4;
        count = Math.Clamp(count, 0, Math.Max(0, (_bytes.Length - at) / step));
        var points = new LayoutPoint[count];
        for (var index = 0; index < count; index++)
        {
            var from = at + (index * step);
            points[index] = wide ? new LayoutPoint(_bytes.I32(from), _bytes.I32(from + 4)) : new LayoutPoint(_bytes.I16(from), _bytes.I16(from + 2));
        }

        return points;
    }

    /// <summary>Several polygons or lines: how many there are, how many points each has, then all their points.</summary>
    private List<IReadOnlyList<LayoutPoint>> Polys(int at, bool wide)
    {
        var bytes = _bytes;
        var count = Math.Clamp(bytes.I32(at + 24), 0, Math.Max(0, (bytes.Length - at - 32) / 4));
        var points = Points(at + 32 + (count * 4), bytes.I32(at + 28), wide);
        var polys = new List<IReadOnlyList<LayoutPoint>>(count);
        var taken = 0;
        for (var index = 0; index < count; index++)
        {
            var many = Math.Clamp((int)bytes.U32(at + 32 + (index * 4)), 0, points.Length - taken);
            polys.Add(new ArraySegment<LayoutPoint>(points, taken, many));
            taken += many;
        }

        return polys;
    }

    /// <summary>A region's rectangles, in the device's units: after its header, as many as it counts.</summary>
    private List<LayoutRect> Region(int at, int length)
    {
        var bytes = _bytes;
        var count = Math.Clamp((int)bytes.U32(at + 8), 0, Math.Max(0, (length - 32) / 16));
        var boxes = new List<LayoutRect>(count);
        for (var index = 0; index < count; index++) boxes.Add(Box(at + 32 + (index * 16)));
        return boxes;
    }

    /// <summary>A straight line from the current position to where an arc of a circle begins, and the arc, swept counter-clockwise by its angle.</summary>
    private void AngleArc(int at)
    {
        var bytes = _bytes;
        var centre = Point(at + 8);
        var radius = bytes.U32(at + 16);
        var start = bytes.F32(at + 20) * Math.PI / 180;
        var sweep = bytes.F32(at + 24) * Math.PI / 180;
        if (radius == 0) return;

        // As béziers, a quarter at most each: GDI's angles rise counter-clockwise on a page whose y runs down, so y falls as they do.
        var steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2)));
        var step = sweep / steps;
        LayoutPoint On(double angle) => new(centre.X + (radius * Math.Cos(angle)), centre.Y - (radius * Math.Sin(angle)));

        var points = new List<LayoutPoint>();
        var kappa = 4.0 / 3 * Math.Tan(step / 4);
        for (var index = 0; index < steps; index++)
        {
            var (a, b) = (start + (step * index), start + (step * (index + 1)));
            var (p0, p3) = (On(a), On(b));
            points.Add(new LayoutPoint(p0.X - (kappa * radius * Math.Sin(a)), p0.Y - (kappa * radius * Math.Cos(a))));
            points.Add(new LayoutPoint(p3.X + (kappa * radius * Math.Sin(b)), p3.Y + (kappa * radius * Math.Cos(b))));
            points.Add(p3);
        }

        _device.LineTo(On(start));
        _device.PolyBezierTo(points);
    }

    /// <summary>A line to where an arc begins, the arc, and the current position left where it ends.</summary>
    private void ArcTo(int at)
    {
        var box = Box(at + 8);
        var (start, end) = (Point(at + 24), Point(at + 32));
        var centre = new LayoutPoint(box.X + (box.Width / 2), box.Y + (box.Height / 2));
        LayoutPoint On(LayoutPoint through)
        {
            var angle = Math.Atan2(through.Y - centre.Y, through.X - centre.X);
            var (rx, ry) = (Math.Abs(box.Width / 2), Math.Abs(box.Height / 2));
            var (cos, sin) = (Math.Cos(angle), Math.Sin(angle));
            var reach = rx > 0 && ry > 0 ? 1 / Math.Sqrt((cos * cos / (rx * rx)) + (sin * sin / (ry * ry))) : 0;
            return new LayoutPoint(centre.X + (reach * cos), centre.Y + (reach * sin));
        }

        _device.LineTo(On(start));
        _device.Arc(box, start, end, ArcKind.Arc);
        _device.MoveTo(On(end));
    }

    /// <summary>Points each with what it does: moved to, a line to, a bézier to — and whether it closes its figure.</summary>
    private void PolyDraw(int at, bool wide)
    {
        var count = _bytes.I32(at + 24);
        var points = Points(at + 28, count, wide);
        var kinds = at + 28 + (points.Length * (wide ? 8 : 4));
        for (var index = 0; index < points.Length; index++)
        {
            var kind = _bytes.U8(kinds + index);
            switch (kind & 0x06)
            {
                case 0x06: _device.MoveTo(points[index]); break;
                case 0x02: _device.LineTo(points[index]); break;
                case 0x04 when index + 2 < points.Length:
                    _device.PolyBezierTo([points[index], points[index + 1], points[index + 2]]);
                    index += 2;
                    kind = _bytes.U8(kinds + index);
                    break;
            }

            if ((kind & 0x01) != 0) _device.CloseFigure();
        }
    }

    // ── Words ───────────────────────────────────────────────────────────────

    private void Words(int at, bool wide) => Text(at, at + 36, wide);

    /// <summary>Several runs of words, each an EMRTEXT, one after another.</summary>
    private void PolyWords(int at, bool wide)
    {
        var count = Math.Clamp(_bytes.I32(at + 36), 0, 1024);
        for (var index = 0; index < count; index++) Text(at, at + 40 + (index * 40), wide);
    }

    /// <summary>An EMRTEXT at <paramref name="text"/>: where, how many characters, their offset, the options, the rectangle, the advances.</summary>
    private void Text(int record, int text, bool wide)
    {
        var bytes = _bytes;
        var count = Math.Clamp(bytes.I32(text + 8), 0, 65536);
        var said = wide ? bytes.Utf16(record + (int)bytes.U32(text + 12), count) : bytes.Said(record + (int)bytes.U32(text + 12), count, _device.Font.Charset);
        var options = (int)bytes.U32(text + 16);
        var box = Box(text + 20);
        var advances = (int)bytes.U32(text + 36) is var dx and > 0 && count > 0 ? Advances(record + dx, count, (options & 0x2000) != 0) : null;
        _device.Text(Point(text), said, advances, options, box);
    }

    private double[] Advances(int at, int count, bool paired)
    {
        var step = paired ? 8 : 4;
        count = Math.Clamp(count, 0, Math.Max(0, (_bytes.Length - at) / step));
        var advances = new double[count];
        for (var index = 0; index < count; index++) advances[index] = _bytes.I32(at + (index * step));
        return advances;
    }

    // ── Bitmaps ─────────────────────────────────────────────────────────────

    /// <summary>
    /// A bit-block transfer: the destination, its raster operation, the source's corner, and — stretched — the source's size, then the bitmap.
    /// Blended with alpha, the raster operation's place holds how; transparent, the colour that is not drawn.
    /// </summary>
    private void Blitted(int at, int size, bool stretched, bool alpha, bool transparent = false)
    {
        var bytes = _bytes;
        var destination = new LayoutRect(bytes.I32(at + 24), bytes.I32(at + 28), bytes.I32(at + 32), bytes.I32(at + 36));
        var (x, y) = (bytes.I32(at + 44), bytes.I32(at + 48));
        var info = bytes.Slice(at + (int)bytes.U32(at + 84), (int)bytes.U32(at + 88));
        var bits = bytes.Slice(at + (int)bytes.U32(at + 92), (int)bytes.U32(at + 96));
        var (across, down) = DeviceBitmaps.Size(info);
        var (wide, tall) = stretched && size >= 108 ? (bytes.I32(at + 100), bytes.I32(at + 104)) : ((int)destination.Width, (int)destination.Height);
        var part = new LayoutRect(x, y, wide, tall);

        if (!alpha && !transparent)
        {
            _device.Bitmap(destination, info, bits, part, bytes.U32(at + 40));
            return;
        }

        var picture = DeviceBitmaps.Picture(_medium, info, bits, alpha: alpha && bytes.U8(at + 43) == 1, clear: transparent ? bytes.U32(at + 40) & 0xFFFFFF : null);
        if (picture is not null) _device.Picture(destination, picture, part, across, down, alpha ? bytes.U8(at + 42) / 255.0 : 1);
    }

    private void StretchDibits(int at)
    {
        var bytes = _bytes;
        var info = bytes.Slice(at + (int)bytes.U32(at + 48), (int)bytes.U32(at + 52));
        var bits = bytes.Slice(at + (int)bytes.U32(at + 56), (int)bytes.U32(at + 60));
        var operation = bytes.U32(at + 68);
        var destination = new LayoutRect(bytes.I32(at + 24), bytes.I32(at + 28), bytes.I32(at + 72), bytes.I32(at + 76));
        var source = DeviceBitmaps.Source(info, bytes.I32(at + 32), bytes.I32(at + 36), bytes.I32(at + 40), bytes.I32(at + 44));
        Dibits(destination, info, bits, source, operation);
    }

    private void DibitsToDevice(int at)
    {
        var bytes = _bytes;
        var info = bytes.Slice(at + (int)bytes.U32(at + 48), (int)bytes.U32(at + 52));
        var bits = bytes.Slice(at + (int)bytes.U32(at + 56), (int)bytes.U32(at + 60));
        var (wide, tall) = (bytes.I32(at + 40), bytes.I32(at + 44));
        var destination = new LayoutRect(bytes.I32(at + 24), bytes.I32(at + 28), wide, tall);
        var source = DeviceBitmaps.Source(info, bytes.I32(at + 32), bytes.I32(at + 36), wide, tall);
        Dibits(destination, info, bits, source, GdiRaster.SourceCopy);
    }

    private void Dibits(LayoutRect destination, byte[] info, byte[] bits, LayoutRect source, uint operation) =>
        _device.Bitmap(destination, info, bits, source, operation);

    /// <summary>Rectangles or triangles shaded between the colours of their corners, sixteen bits to a channel.</summary>
    private void Gradient(int at)
    {
        var bytes = _bytes;
        var vertices = Math.Clamp((int)bytes.U32(at + 24), 0, Math.Max(0, (bytes.Length - at - 36) / 16));
        var shapes = (int)bytes.U32(at + 28);
        var mode = bytes.U32(at + 32);
        LayoutPoint Corner(uint index) => index < vertices ? Point(at + 36 + ((int)index * 16)) : default;
        LayoutColor Colour(uint index)
        {
            if (index >= vertices) return default;
            var from = at + 36 + ((int)index * 16) + 8;
            return new LayoutColor(255, (byte)(bytes.U16(from) >> 8), (byte)(bytes.U16(from + 2) >> 8), (byte)(bytes.U16(from + 4) >> 8));
        }

        var shapesAt = at + 36 + (vertices * 16);
        if (mode == 2)
        {
            for (var index = 0; index < shapes && bytes.Has(shapesAt + (index * 12), 12); index++)
            {
                var (a, b, c) = (bytes.U32(shapesAt + (index * 12)), bytes.U32(shapesAt + (index * 12) + 4), bytes.U32(shapesAt + (index * 12) + 8));
                _device.Triangle(Corner(a), Colour(a), Corner(b), Colour(b), Corner(c), Colour(c));
            }

            return;
        }

        for (var index = 0; index < shapes && bytes.Has(shapesAt + (index * 8), 8); index++)
        {
            var (first, last) = (bytes.U32(shapesAt + (index * 8)), bytes.U32(shapesAt + (index * 8) + 4));
            _device.Gradient(Corner(first), Colour(first), Corner(last), Colour(last), down: mode == 1);
        }
    }
}
