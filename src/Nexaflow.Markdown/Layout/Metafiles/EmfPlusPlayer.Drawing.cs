namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>What EMF+ strokes with its pens, the pictures it draws and the words it sets.</summary>
internal sealed partial class EmfPlusPlayer
{
    // ── Pens ────────────────────────────────────────────────────────────────

    /// <summary>
    /// A pen as it draws now: its stroke in the picture's units — as wide as its width in its unit comes to, a pixel of the screen at least — and its ink.
    /// </summary>
    private (LayoutStroke Stroke, LayoutInk Ink, double Width)? Pen(int id, out PlusPen pen)
    {
        pen = null!;
        if (id < 0 || id >= Objects || _objects[id] is not PlusPen made || Ink(made.Brush) is not { } ink) return null;

        pen = made;
        var width = Math.Max(made.Width * WorldUnits(made.Unit) * Scale(World), GdiDevice.ScreenPixel);
        var stroke = _medium.Stroke(ink, width, made.Dashes, new StrokeEnds(made.Start, made.End, made.DashCap, made.Join, Math.Max(made.MiterLimit, 1),
                                                                            made.DashOffset));
        return (stroke, ink, width);
    }

    /// <summary>A shape in the world's units outlined with a pen.</summary>
    private void StrokeWorld(int id, LayoutShape world)
    {
        if (Pen(id, out var pen) is { } drawn) Stroke(_medium.Transformed(world, World), pen, drawn.Stroke, drawn.Ink, drawn.Width);
    }

    /// <summary>A shape outlined, or — where the pen is compound — the stripes across it its compound array names.</summary>
    private void Stroke(LayoutShape shape, PlusPen pen, LayoutStroke stroke, LayoutInk ink, double width)
    {
        if (pen.Compound.Length <= 2)
        {
            Put(new GeometryMark(shape, null, stroke));
            return;
        }

        // Each stripe edge as far from the middle as it lies across the pen, both sides alike: widened at each and taken in turn, either but
        // not both, they leave the stripes.
        var reaches = pen.Compound.Select(edge => Math.Round(Math.Abs((2 * edge) - 1), 6)).Where(reach => reach > 0).Distinct().ToList();
        LayoutShape? striped = null;
        foreach (var reach in reaches)
        {
            var band = _medium.Widen(shape, _medium.Stroke(ink, width * reach, pen.Dashes, new StrokeEnds(pen.Start, pen.End, pen.DashCap, pen.Join)));
            striped = striped is null ? band : _medium.Combine(striped, band, ShapeCombine.Xor);
        }

        if (striped is not null) Fill(striped, ink);
    }

    /// <summary>
    /// A path's figures outlined with a pen, carried into the picture point by point so the pen keeps its width whatever the world does —
    /// and where the pen has its own caps, each open figure's ends drawn with them, the figure drawn back from where the cap stands.
    /// </summary>
    private void StrokeFigures(int id, IReadOnlyList<PlusFigure> figures)
    {
        if (Pen(id, out var pen) is not { } drawn) return;

        var world = World;
        var carried = new List<PlusFigure>(figures.Count);
        var caps = new List<(LayoutShape Shape, bool Filled)>();
        foreach (var figure in figures)
        {
            var points = figure.Points.Select(world.Transform).ToList();
            if (!figure.Closed && points.Count >= 2)
            {
                if (pen.EndCap is { } end && Capped(points, end, drawn.Width, atEnd: true) is { } endShape) caps.Add(endShape);
                if (pen.StartCap is { } start && Capped(points, start, drawn.Width, atEnd: false) is { } startShape) caps.Add(startShape);
            }

            carried.Add(figure with { Points = points });
        }

        Stroke(PathShape(carried, evenOdd: true), pen, drawn.Stroke, drawn.Ink, drawn.Width);
        foreach (var (shape, filled) in caps)
            Put(new GeometryMark(shape, filled ? drawn.Ink : null, filled ? null : _medium.Stroke(drawn.Ink, drawn.Width)));
    }

    /// <summary>
    /// A cap drawn where a figure ends — or begins — pointing out along it, and the figure drawn back to the cap's base. An arrow is so wide and
    /// deep in the pen's widths; a cap of its own outlines has them in the pen's widths too, its y-axis running back along the line.
    /// </summary>
    private (LayoutShape Shape, bool Filled)? Capped(List<LayoutPoint> points, PlusCap cap, double width, bool atEnd)
    {
        var tipAt = atEnd ? points.Count - 1 : 0;
        var tip = points[tipAt];
        var from = tip;
        for (var index = tipAt; index >= 0 && index < points.Count && from == tip; index += atEnd ? -1 : 1) from = points[index];
        if (from == tip) return null;

        var along = new LayoutVector(tip.X - from.X, tip.Y - from.Y).Normalized();
        var across = new LayoutVector(-along.Y, along.X);
        LayoutPoint Place(double x, double y) => new(tip.X + (across.X * x * width) + (along.X * y * width), tip.Y + (across.Y * x * width) + (along.Y * y * width));

        if (cap.Fill is null && cap.Line is null)
        {
            var (half, depth) = (cap.Width / 2, cap.Height);
            if (cap.Filled) points[tipAt] = Place(0, -depth);
            var outline = _medium.Outline();
            outline.Begin(Place(-half, -depth), filled: cap.Filled, closed: cap.Filled);
            outline.LineTo(tip);
            outline.LineTo(Place(half, -depth));
            return (outline.Close(), cap.Filled);
        }

        var path = cap.Fill ?? cap.Line!;
        var placed = path.Figures.Select(figure => figure with { Points = [.. figure.Points.Select(point => Place(point.X, point.Y))] }).ToList();
        if (cap.Inset > 0) points[tipAt] = Place(0, -cap.Inset);
        return (PathShape(placed, evenOdd: !path.Winding), cap.Fill is not null);
    }

    private void DrawRects(int id, int count, int at, bool compressed)
    {
        count = Math.Clamp(count, 0, Math.Max(0, (_bytes.Length - at) / (compressed ? 8 : 16)));
        var shapes = Enumerable.Range(0, count).Select(index => _medium.Rectangle(Normal(Box(at + (index * (compressed ? 8 : 16)), compressed)))).ToList();
        if (shapes.Count > 0) StrokeWorld(id, shapes.Count == 1 ? shapes[0] : _medium.Group(shapes, evenOdd: false));
    }

    /// <summary>An open cardinal spline: its tension, then which of its segments are drawn — from the first named, so many — then its points.</summary>
    private void DrawCurve(int id, int at, bool compressed)
    {
        var bytes = _bytes;
        var points = Points(at + 16, bytes.I32(at + 12), compressed, relative: false);
        var first = Math.Clamp(bytes.I32(at + 4), 0, Math.Max(points.Length - 1, 0));
        var segments = Math.Clamp(bytes.I32(at + 8), 0, Math.Max(points.Length - 1 - first, 0));
        if (segments == 0) return;

        var t = bytes.F32(at) * 0.3;
        LayoutPoint At(int index) => points[Math.Clamp(index, 0, points.Length - 1)];
        var outline = _medium.Outline();
        outline.Begin(points[first], filled: false, closed: false);
        for (var index = first; index < first + segments; index++)
        {
            var (before, from, to, after) = (At(index - 1), At(index), At(index + 1), At(index + 2));
            outline.BezierTo(new LayoutPoint(from.X + (t * (to.X - before.X)), from.Y + (t * (to.Y - before.Y))),
                             new LayoutPoint(to.X - (t * (after.X - from.X)), to.Y - (t * (after.Y - from.Y))), to);
        }

        StrokeWorld(id, outline.Close());
    }

    // ── Pictures ────────────────────────────────────────────────────────────

    /// <summary>A picture's part drawn into a rectangle: image attributes, the source's unit and rectangle, then the destination.</summary>
    private void DrawImage(int id, int at, bool compressed)
    {
        var source = Box(at + 8, false);
        var destination = Box(at + 24, compressed);
        var (left, top) = (destination.X, destination.Y);
        Imaged(id, source, new LayoutPoint(left, top), new LayoutPoint(left + destination.Width, top), new LayoutPoint(left, top + destination.Height));
    }

    /// <summary>A picture's part drawn into a parallelogram: its top left, top right and bottom left corners.</summary>
    private void DrawImagePoints(int id, int at, bool compressed, bool relative)
    {
        var points = Points(at + 28, _bytes.I32(at + 24), compressed, relative);
        if (points.Length >= 3) Imaged(id, Box(at + 8, false), points[0], points[1], points[2]);
    }

    /// <summary>The part <paramref name="source"/> of a picture, in its pixels, drawn so its corners land on the three given, in the world's units.</summary>
    private void Imaged(int id, LayoutRect source, LayoutPoint topLeft, LayoutPoint topRight, LayoutPoint bottomLeft)
    {
        if (_objects[id] is not PlusImage image || source.Width == 0 || source.Height == 0) return;

        var (across, down) = (new LayoutVector(topRight.X - topLeft.X, topRight.Y - topLeft.Y), new LayoutVector(bottomLeft.X - topLeft.X, bottomLeft.Y - topLeft.Y));
        var (a, b) = (across.X / source.Width, across.Y / source.Width);
        var (c, d) = (down.X / source.Height, down.Y / source.Height);
        var placed = new LayoutMatrix(a, b, c, d, topLeft.X - (source.X * a) - (source.Y * c), topLeft.Y - (source.X * b) - (source.Y * d)) * World;

        var world = World;
        var area = Outline([world.Transform(topLeft), world.Transform(topRight), world.Transform(new LayoutPoint(topRight.X + down.X, topRight.Y + down.Y)),
                            world.Transform(bottomLeft)], closed: true);
        var ink = image.Laid is { } laid
            ? _medium.TileInk(laid.Tree.Root, new LayoutRect(0, 0, laid.Width, laid.Height), new LayoutVector(laid.Width, laid.Height),
                              image.LaidToPixels * placed, area.Bounds)
            : image.Picture is { } picture ? _medium.PictureInk(picture, new LayoutRect(0, 0, image.Across, image.Down), placed) : null;
        if (ink is not null) Fill(area, ink);
    }

    // ── Words ───────────────────────────────────────────────────────────────

    /// <summary>A font as it is set now: its face, its size in the world's units, and the lines its style draws.</summary>
    private (LayoutFace Face, double Size, TextLines Lines)? Font(int id)
    {
        if (_objects[id] is not PlusFont font || font.Size <= 0) return null;

        var face = _medium.Face(font.Family.Length > 0 ? font.Family : "Arial", (font.Style & 1) != 0 ? 700 : 400, (font.Style & 2) != 0);
        var lines = ((font.Style & 4) != 0 ? TextLines.Under : TextLines.None) | ((font.Style & 8) != 0 ? TextLines.Through : TextLines.None);
        return (face, font.Size * WorldUnits(font.Unit), lines);
    }

    /// <summary>
    /// The turn about <paramref name="at"/> that sets upright words as <paramref name="carried"/> turns, skews and mirrors the world, its scale
    /// taken out — the words are set at their size in the picture's units — or null where it turns nothing.
    /// </summary>
    private (LayoutMatrix Turn, LayoutMatrix Back)? Turning(LayoutMatrix carried, LayoutPoint at)
    {
        var scale = Scale(carried);
        if (scale <= 0) return null;

        var linear = new LayoutMatrix(carried.M11 / scale, carried.M12 / scale, carried.M21 / scale, carried.M22 / scale, 0, 0);
        if (Math.Abs(linear.M11 - 1) < 1e-4 && Math.Abs(linear.M22 - 1) < 1e-4 && Math.Abs(linear.M12) < 1e-4 && Math.Abs(linear.M21) < 1e-4) return null;

        var turn = new LayoutMatrix(1, 0, 0, 1, -at.X, -at.Y) * linear * new LayoutMatrix(1, 0, 0, 1, at.X, at.Y);
        return (turn, turn.Inverted());
    }

    /// <summary>
    /// Words set in a rectangle: the brush, the format, how many characters, the rectangle, the characters. Set as GDI+ sets them — broken onto
    /// lines at spaces to fit across it unless the format says not, each line aligned across and the lines down it as the format says, cut to
    /// it unless the format says not.
    /// </summary>
    private void DrawString(int id, bool colour, int at)
    {
        var bytes = _bytes;
        if (Font(id) is not { } font || Brushed(colour, bytes.U32(at)) is not { } ink) return;

        var format = bytes.U32(at + 4) < Objects && _objects[bytes.U32(at + 4)] is PlusFormat named ? named : PlusFormat.Usual;
        var box = Box(at + 12, false);
        var said = bytes.Utf16(at + 28, bytes.I32(at + 8)).Replace("\r", string.Empty, StringComparison.Ordinal);
        if (said.Length == 0) return;

        var world = World;
        var scale = Scale(world);
        var size = font.Size * scale;
        if (size <= 0.05) return;

        var (wide, tall) = (box.Width * scale, box.Height * scale);
        var (leading, trailing) = (format.Leading * size, format.Trailing * size);
        var room = wide > 0 && (format.Flags & PlusFormat.NoWrap) == 0 ? wide - leading - trailing : double.PositiveInfinity;
        var lines = Broken(said, font.Face, size, ink, font.Lines, room);
        var height = lines.Sum(line => line.Height);

        var origin = world.Transform(new LayoutPoint(box.X, box.Y));
        var top = format.LineAlign switch
        {
            1 => tall > 0 ? (tall - height) / 2 : -height / 2,
            2 => tall > 0 ? tall - height : -height,
            _ => 0,
        };

        var turning = Turning(world, origin);
        var clip = (format.Flags & PlusFormat.NoClip) == 0 && wide > 0 && tall > 0 ? _medium.Transformed(_medium.Rectangle(Normal(box)), world) : null;
        Put(() =>
        {
            if (clip is not null) _into.Open("emf-plus-cut", stops: LayoutStops.None, paints: new LayoutPaint(Clip: clip));
            if (turning is { } turned) _into.Open("emf-plus-words", stops: LayoutStops.None, paints: new LayoutPaint([_medium.Turn(turned.Turn)]));

            var y = origin.Y + top;
            foreach (var line in lines)
            {
                var x = format.Align switch
                {
                    1 => wide > 0 ? leading + ((wide - leading - trailing - line.Width) / 2) : -line.Width / 2,
                    2 => wide > 0 ? wide - trailing - line.Width : -line.Width - trailing,
                    _ => leading,
                };
                _into.Draw(new TextMark(line, new LayoutPoint(origin.X + x, y), ink));
                y += line.Height;
            }

            if (turning is not null) _into.Close();
            if (clip is not null) _into.Close();
        });
    }

    /// <summary>Words broken onto lines: at each line break, and at the last space that keeps a line within <paramref name="room"/>.</summary>
    private List<IShapedText> Broken(string said, LayoutFace face, double size, LayoutInk ink, TextLines lines, double room)
    {
        var broken = new List<IShapedText>();
        foreach (var paragraph in said.Split('\n'))
        {
            var words = paragraph.Split(' ');
            var line = string.Empty;
            foreach (var word in words)
            {
                var longer = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && _medium.Shape(longer.TrimEnd(), face, size, ink, lines).Width > room)
                {
                    broken.Add(_medium.Shape(line, face, size, ink, lines));
                    line = word;
                }
                else line = longer;
            }

            broken.Add(_medium.Shape(line, face, size, ink, lines));
        }

        return broken;
    }

    /// <summary>
    /// Glyphs each put where the record says: the brush, the options — characters rather than glyph numbers (1), only the first placed and the
    /// rest following on (4) — whether a matrix follows, how many, the glyphs, where each stands on its baseline, then the matrix, which
    /// carries them and where they stand.
    /// </summary>
    private void DrawDriverString(int id, bool colour, int at)
    {
        var bytes = _bytes;
        if (Font(id) is not { } font || Brushed(colour, bytes.U32(at)) is not { } ink) return;

        var options = bytes.U32(at + 4);
        var count = Math.Clamp(bytes.I32(at + 12), 0, Math.Max(0, (bytes.Length - at - 16) / 10));
        if (count == 0) return;

        var glyphs = new ushort[count];
        for (var index = 0; index < count; index++) glyphs[index] = bytes.U16(at + 16 + (index * 2));
        var placed = at + 16 + (count * 2);
        var positions = new LayoutPoint[count];
        for (var index = 0; index < count; index++) positions[index] = new LayoutPoint(bytes.F32(placed + (index * 8)), bytes.F32(placed + (index * 8) + 4));

        var carried = (bytes.U32(at + 8) != 0 ? PlusObjects.Matrix(bytes, placed + (count * 8)) : LayoutMatrix.Identity) * World;
        var size = font.Size * Scale(carried);
        if (size <= 0.05) return;

        // Set upright about the first glyph, each where its own place falls once the turn is taken back out.
        var first = carried.Transform(positions[0]);
        var turning = Turning(carried, first);
        var upright = positions.Select(position => turning is { } turned ? turned.Back.Transform(carried.Transform(position)) : carried.Transform(position)).ToArray();
        var characters = (options & 0x01) != 0;
        var following = (options & 0x04) != 0;

        Put(() =>
        {
            if (turning is { } turned) _into.Open("emf-plus-glyphs", stops: LayoutStops.None, paints: new LayoutPaint([_medium.Turn(turned.Turn)]));

            if (characters && following)
            {
                var run = _medium.Shape(new string([.. glyphs.Select(glyph => (char)glyph)]), font.Face, size, ink, font.Lines);
                _into.Draw(new TextMark(run, new LayoutPoint(first.X, first.Y - run.Baseline), ink));
            }
            else if (characters)
            {
                for (var index = 0; index < count; index++)
                {
                    var letter = _medium.Shape(((char)glyphs[index]).ToString(), font.Face, size, ink, font.Lines);
                    _into.Draw(new TextMark(letter, new LayoutPoint(upright[index].X, upright[index].Y - letter.Baseline), ink));
                }
            }
            else if (!following)
            {
                // Glyph numbers, each placed: the run's advances are the steps between them, and the last one's none, as nothing follows it.
                var advances = new double[count];
                var offsets = new LayoutVector[count];
                for (var index = 0; index < count; index++)
                {
                    advances[index] = index + 1 < count ? upright[index + 1].X - upright[index].X : 0;
                    offsets[index] = new LayoutVector(0, upright[index].Y - upright[0].Y);
                }

                _into.Draw(new GlyphMark(_medium.Glyphs(font.Face, size, upright[0], glyphs, advances, offsets), ink));
            }

            if (turning is not null) _into.Close();
        });
    }
}
