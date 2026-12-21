namespace Nexaflow.Markdown.Layout.Metafiles;

/// <summary>What a GDI device draws: its pens and brushes, its words and its bitmaps, laid cut to its clip.</summary>
internal sealed partial class GdiDevice
{
    // ── Pens and brushes ────────────────────────────────────────────────────

    private LayoutStroke? Stroke()
    {
        var pen = _state.Pen;
        if (pen.Kind == GdiPen.None) return null;

        // A cosmetic pen is a device pixel wide whatever the mapping; a geometric one as wide as it says, in the metafile's units.
        var width = pen.Geometric || pen.Width > 1 ? Math.Max(pen.Width * Scale(Logical), _pixel) : _pixel;

        // The medium counts dashes in widths. GDI's own are pixels for a cosmetic pen — a pixel wide — and widths for a geometric one;
        // a metafile's own are in its units.
        var geometric = pen.Geometric || pen.Width > 1;
        double[] dashes = pen.Kind switch
        {
            GdiPen.Dash => geometric ? [3, 1] : [18, 6],
            GdiPen.Dot or GdiPen.Alternate => geometric ? [1, 1] : [3, 3],
            GdiPen.DashDot => geometric ? [3, 1, 1, 1] : [9, 6, 3, 6],
            GdiPen.DashDotDot => geometric ? [3, 1, 1, 1, 1, 1] : [9, 3, 3, 3, 3, 3],
            GdiPen.UserStyle when pen.Steps is { Count: > 0 } steps =>
                [.. Enumerable.Range(0, steps.Count % 2 == 0 ? steps.Count : steps.Count * 2)
                              .Select(at => Math.Max(steps[at % steps.Count] * Scale(Logical), 1e-3) / width)],
            _ => [],
        };

        var cap = !pen.Geometric ? StrokeCap.Flat : (pen.Style & 0xF00) switch
        {
            0x100 => StrokeCap.Square,
            0x200 => StrokeCap.Flat,
            _ => StrokeCap.Round,
        };
        var join = !pen.Geometric ? StrokeJoin.Miter : (pen.Style & 0xF000) switch
        {
            0x1000 => StrokeJoin.Bevel,
            0x2000 => StrokeJoin.Miter,
            _ => StrokeJoin.Round,
        };

        return _medium.Stroke(Ink(pen.Colour), width, dashes, new StrokeEnds(cap, cap, StrokeCap.Flat, join, _state.MiterLimit));
    }

    private LayoutInk? Fill(GdiBrush brush) => brush.Style switch
    {
        GdiBrush.Solid => Ink(brush.Colour),
        GdiBrush.Hatched => Hatching(brush),
        GdiBrush.Patterned when brush.Pattern is { } pattern => Patterned(pattern, brush.PatternAcross, brush.PatternDown),
        _ => null,
    };

    /// <summary>A hatched brush: lines a device pixel wide every eight, as its style lays them, over the back colour where the device is opaque.</summary>
    private LayoutInk Hatching(GdiBrush brush) =>
        MetafileHatches.Ink(_medium, brush.Hatch, Colour(brush.Colour), _state.Opaque ? Colour(_state.BackColour) : null, _pixel, _reach);
    /// <summary>A pattern brush: its bitmap repeated, a pixel of it to a device pixel.</summary>
    private LayoutInk Patterned(LayoutPicture pattern, int across, int down)
    {
        var box = new LayoutRect(0, 0, Math.Max(across, 1) * _pixel, Math.Max(down, 1) * _pixel);
        var build = new LayoutBuilder(_medium);
        build.Open("gdi-pattern", stops: LayoutStops.None);
        build.Draw(new PictureMark(pattern, box));
        build.Covers(box);
        build.Close();
        return _medium.TileInk(build.Seal().Root, box, new LayoutVector(box.Width, box.Height), LayoutMatrix.Identity, _reach);
    }

    /// <summary>A colour as GDI writes one, 0x00BBGGRR.</summary>
    private LayoutInk Ink(uint colour) => _medium.Ink(Colour(colour));

    public static LayoutColor Colour(uint colour) => new(255, (byte)colour, (byte)(colour >> 8), (byte)(colour >> 16));

    // ── Words ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Words set at <paramref name="reference"/> — or at the current position, where the alignment says to use it — in the font selected,
    /// spaced as <paramref name="advances"/> says where it says, aligned as the device says. The rectangle is filled first with the back colour
    /// where <paramref name="options"/> say opaque, and the words cut to it where they say clipped.
    /// </summary>
    public void Text(LayoutPoint reference, string said, IReadOnlyList<double>? advances, int options, LayoutRect? box)
    {
        var state = _state;
        var logical = Logical;
        var updates = (state.TextAlign & AlignUpdatesPosition) != 0;
        if (updates) reference = state.Position;

        var opaque = (options & OptionOpaque) != 0 && box is { Width: not 0, Height: not 0 } filled
            ? _medium.Transformed(_medium.Rectangle(Normal(filled)), logical) : null;
        if (opaque is not null) Put(new GeometryMark(opaque, Ink(state.BackColour), null));

        if (said.Replace("\0", string.Empty, StringComparison.Ordinal).Length == 0) return;

        // The font's height in the picture's units: the height of its characters where it is said negative, its cell where positive.
        var font = state.Font;
        var down = new LayoutVector(logical.M21, logical.M22).Length;
        var along = new LayoutVector(logical.M11, logical.M12).Length;
        var face = Face(font);
        var size = font.Height switch
        {
            < 0 => -font.Height * down,
            > 0 => font.Height * down * CellToEm(face),
            _ => 12 * _pixel,
        };
        if (size <= 0.05) return;

        said = Symbolic(said, face);
        var ink = Ink(state.TextColour);
        var lines = (font.Underline ? TextLines.Under : TextLines.None) | (font.Strikeout ? TextLines.Through : TextLines.None);

        // Each character where its advances put it, as GDI sets them — the line's height and baseline the face's at that size, whatever
        // the characters — or, with no advances, the run as it sets itself.
        (List<(string Character, double Across)> Pieces, double Width)? placed = advances is { Count: > 0 } ? Placed(said, advances, along) : null;
        var glyphs = placed is null
            ? _medium.Shape(said.Replace("\0", string.Empty, StringComparison.Ordinal), face, size, ink, lines)
            : Letter("H", face, size, lines, state.TextColour, ink);
        var width = placed?.Width ?? glyphs.WidthWithSpace;

        var at = Picture(reference);
        var left = (state.TextAlign & AlignCentre) switch
        {
            AlignCentre => -width / 2,
            AlignRight => -width,
            _ => 0,
        };
        var top = (state.TextAlign & AlignBaseline) switch
        {
            AlignBaseline => -glyphs.Baseline,
            AlignBottom => -glyphs.Height,
            _ => 0,
        };

        // Turned as the world turns the metafile's x-axis — a flip of the page leaves words upright, as GDI leaves them — and by the font's
        // own angle, tenths of a degree counter-clockwise, about where they are set.
        var axis = logical.Transform(new LayoutVector(1, 0));
        var radians = Math.Atan2(axis.Y, Math.Abs(axis.X)) - (font.Escapement / 10.0 * Math.PI / 180);
        var (cos, sin) = (Math.Cos(radians), Math.Sin(radians));
        var turn = new LayoutMatrix(1, 0, 0, 1, -at.X, -at.Y) * new LayoutMatrix(cos, sin, -sin, cos, 0, 0) * new LayoutMatrix(1, 0, 0, 1, at.X, at.Y);
        var turned = Math.Abs(radians) > 1e-4;

        var clip = (options & OptionClipped) != 0 && box is { } cut ? _medium.Transformed(_medium.Rectangle(Normal(cut)), logical) : null;
        var origin = new LayoutPoint(at.X + left, at.Y + top);
        var behind = state.Opaque && opaque is null ? Ink(state.BackColour) : null;
        Put(() =>
        {
            if (clip is not null) _into.Open("gdi-cut", stops: LayoutStops.None, paints: new LayoutPaint(Clip: clip));
            if (turned) _into.Open("gdi-words", stops: LayoutStops.None, paints: new LayoutPaint([_medium.Turn(turn)]));

            if (behind is not null) _into.Draw(new RuleMark(new LayoutRect(origin.X, origin.Y, width, glyphs.Height), behind));
            if (placed is not { } characters) _into.Draw(new TextMark(glyphs, origin, ink));
            else
                foreach (var (character, across) in characters.Pieces)
                {
                    var letter = Letter(character, face, size, lines, state.TextColour, ink);
                    _into.Draw(new TextMark(letter, new LayoutPoint(origin.X + across, origin.Y + glyphs.Baseline - letter.Baseline), ink));
                }

            if (turned) _into.Close();
            if (clip is not null) _into.Close();
        });

        if (updates && along > 0) _state = _state with { Position = new LayoutPoint(reference.X + ((left + width) / along), reference.Y) };
    }

    private readonly Dictionary<(string Name, int Weight, bool Italic), LayoutFace> _faces = [];

    /// <summary>The face a font asks for, opened once however often it is selected.</summary>
    private LayoutFace Face(GdiFont font)
    {
        var key = (font.Face.Length > 0 ? font.Face : GdiFont.Usual.Face, font.Weight > 0 ? font.Weight : 400, font.Italic);
        if (!_faces.TryGetValue(key, out var face)) _faces[key] = face = _medium.Face(key.Item1, key.Item2, key.Italic);
        return face;
    }

    private readonly Dictionary<(string Character, LayoutFace Face, double Size, TextLines Lines, uint Colour), IShapedText> _letters = [];

    /// <summary>A character set on its own, shaped once for each face, size and colour it is set in: a page of words sets few of them many times.</summary>
    private IShapedText Letter(string character, LayoutFace face, double size, TextLines lines, uint colour, LayoutInk ink)
    {
        var key = (character, face, size, lines, colour);
        if (!_letters.TryGetValue(key, out var letter)) _letters[key] = letter = _medium.Shape(character, face, size, ink, lines);
        return letter;
    }

    private readonly Dictionary<(LayoutFace Face, char Character), bool> _drawn = [];

    /// <summary>
    /// Words read a byte to a character, put where a symbol font keeps them: a font with no letter for a byte but one at that byte past
    /// U+F000 — Symbol, Wingdings — is drawn from there, as GDI draws it.
    /// </summary>
    private string Symbolic(string said, LayoutFace face)
    {
        bool Draws(char character)
        {
            if (!_drawn.TryGetValue((face, character), out var drawn))
                _drawn[(face, character)] = drawn = _medium.Character(face, character, 1, default) is not null;
            return drawn;
        }

        char[]? moved = null;
        for (var index = 0; index < said.Length; index++)
        {
            var character = said[index];
            if (character is < ' ' or > '\u00FF' || Draws(character) || !Draws((char)(0xF000 | character))) continue;

            moved ??= said.ToCharArray();
            moved[index] = (char)(0xF000 | character);
        }

        return moved is null ? said : new string(moved);
    }

    /// <summary>
    /// Where each character of <paramref name="said"/> is set along its line, in the picture's units, by the advances a metafile gives — one
    /// to each character, a pair's two together — and how far they reach in all. Spaces and noughts are stepped over, not drawn.
    /// </summary>
    private static (List<(string Character, double Across)> Pieces, double Width) Placed(string said, IReadOnlyList<double> advances, double along)
    {
        var pieces = new List<(string, double)>(said.Length);
        var across = 0.0;
        for (var index = 0; index < said.Length; index++)
        {
            var pair = char.IsHighSurrogate(said[index]) && index + 1 < said.Length && char.IsLowSurrogate(said[index + 1]);
            var character = said.Substring(index, pair ? 2 : 1);
            if (!string.IsNullOrWhiteSpace(character) && character != "\0") pieces.Add((character, across));

            across += (index < advances.Count ? advances[index] : 0) * along;
            if (pair && index + 1 < advances.Count) across += advances[++index] * along;
            else if (pair) index++;
        }

        return (pieces, across);
    }

    /// <summary>How much of a font's cell — from above its tallest letters to below its lowest — its em is.</summary>
    private double CellToEm(LayoutFace face)
    {
        if (_cells.TryGetValue(face, out var known)) return known;

        var probe = _medium.Shape("Hg", face, 100, Ink(0));
        return _cells[face] = probe.Height > 0 ? 100 / probe.Height : 1;
    }

    // ── Bitmaps ─────────────────────────────────────────────────────────────

    /// <summary>One raster operation of a run: its source's pixels, where it has a source, and its pattern's colour.</summary>
    private sealed record RasterStep(uint Operation, byte[]? Source, uint Pattern);

    /// <summary>
    /// Raster operations waiting to be drawn together: into one destination, under one mapping and one clip, over one grid of pixels — a
    /// source's, or a single pixel's while none of them has a source.
    /// </summary>
    private sealed record RasterRun(LayoutRect Destination, LayoutMatrix Logical, LayoutShape? Clip, LayoutRect Part, int Across, int Down,
                                    bool Sourced, List<RasterStep> Steps);

    private RasterRun? _run;

    /// <summary>
    /// A raster operation into <paramref name="destination"/>, in the metafile's units: its source the part <paramref name="part"/> of
    /// <paramref name="source"/>, where it has one, its pattern the brush. Kept with the operations before it into the same rectangle, and
    /// drawn with them once something else is drawn.
    /// </summary>
    public void Raster(LayoutRect destination, LayoutPixels? source, LayoutRect part, uint operation)
    {
        FlushShading();

        // A pattern that is more than one colour is laid as itself: drawn whole, with nothing to work it out with.
        var brush = _state.Brush;
        if (source is null && UsesPattern(operation) && brush.Style is GdiBrush.Hatched or GdiBrush.Patterned)
        {
            Flush();
            if (Fill(brush) is { } ink) Put(new GeometryMark(_medium.Transformed(_medium.Rectangle(Normal(destination)), Logical), ink, null));
            return;
        }

        if (source is not null && (part.Width == 0 || part.Height == 0)) return;

        var logical = Logical;
        var clip = Effective();
        var pattern = brush.Style == GdiBrush.Solid ? brush.Colour : 0xFFFFFF;
        var run = _run;
        var joins = run is not null && run.Destination == destination && run.Logical == logical && ReferenceEquals(run.Clip, clip)
                    && (source is null || !run.Sourced || (run.Part == part && run.Across == source.Across && run.Down == source.Down));
        if (!joins)
        {
            Flush();
            run = _run = source is null
                ? new RasterRun(destination, logical, clip, new LayoutRect(0, 0, 1, 1), 1, 1, false, [])
                : new RasterRun(destination, logical, clip, part, source.Across, source.Down, true, []);
        }
        else if (source is not null && !run!.Sourced) run = _run = run with { Part = part, Across = source.Across, Down = source.Down, Sourced = true };

        run!.Steps.Add(new RasterStep(operation, source?.Bytes, pattern));
    }

    /// <summary>Whether a raster operation reads its pattern: whether its truth table changes when the pattern's bit does.</summary>
    private static bool UsesPattern(uint operation)
    {
        var table = (operation >> 16) & 0xFF;
        return ((table >> 4) & 0x0F) != (table & 0x0F);
    }

    /// <summary>What is still waiting to be drawn together — raster operations into one rectangle, or a shaded mesh — drawn.</summary>
    public void Flush()
    {
        FlushRaster();
        FlushShading();
    }

    private GdiShading? _shading;

    /// <summary>The shaded triangles waiting, shaded into one picture and drawn, cut to the clip they were drawn under.</summary>
    private void FlushShading()
    {
        if (_shading is not { } shading) return;
        _shading = null;

        if (shading.Shaded() is { } shaded) Laid(new PictureMark(_medium.Picture(shaded.Pixels), shaded.Box), null, shading.Clip);
    }

    /// <summary>The raster operations waiting, worked out together and drawn — each layer they come to over the run's rectangle.</summary>
    private void FlushRaster()
    {
        if (_run is not { } run) return;
        _run = null;

        var area = _medium.Transformed(_medium.Rectangle(Normal(run.Destination)), run.Logical);

        // A bitmap copied as it is, and nothing done with it after, comes to its own pixels: drawn as they are, with nothing to work out.
        if (run.Steps is [{ Source: { } copied } alone] && ((alone.Operation >> 16) & 0xFF) == ((GdiRaster.SourceCopy >> 16) & 0xFF))
        {
            var copy = _medium.PictureInk(_medium.Picture(new LayoutPixels(copied, run.Across, run.Down)), new LayoutRect(0, 0, run.Across, run.Down),
                                          Placement(run.Destination, run.Part, run.Logical));
            Laid(new GeometryMark(area, copy, null), null, run.Clip);
            return;
        }

        var raster = new GdiRaster(run.Across, run.Down);
        foreach (var step in run.Steps) raster.Apply(step.Operation, step.Source, step.Pattern);

        var (over, multiplied, differenced) = raster.Layers();

        // With no source, every pixel comes to the same: drawn in that colour, as wide as the rectangle is however thin it is.
        if (!run.Sourced)
        {
            foreach (var (pixels, blend) in new[] { (over, LayoutBlend.Normal), (multiplied, LayoutBlend.Multiply), (differenced, LayoutBlend.Difference) })
                if (pixels is { Bytes: var only })
                {
                    var alpha = only[3];
                    var colour = alpha == 0 ? default : new LayoutColor(alpha, (byte)(only[2] * 255 / alpha), (byte)(only[1] * 255 / alpha), (byte)(only[0] * 255 / alpha));
                    Laid(new GeometryMark(area, _medium.Ink(colour), null), blend == LayoutBlend.Normal ? null : new LayoutPaint(Blend: blend), run.Clip);
                }

            return;
        }
        var placement = Placement(run.Destination, run.Part, run.Logical);
        var box = new LayoutRect(0, 0, run.Across, run.Down);
        foreach (var (pixels, blend) in new[] { (over, LayoutBlend.Normal), (multiplied, LayoutBlend.Multiply), (differenced, LayoutBlend.Difference) })
        {
            if (pixels is null) continue;

            var ink = _medium.PictureInk(_medium.Picture(pixels), box, placement);
            Laid(new GeometryMark(area, ink, null), blend == LayoutBlend.Normal ? null : new LayoutPaint(Blend: blend), run.Clip);
        }
    }

    /// <summary>
    /// A picture drawn as it is into <paramref name="destination"/>, in the metafile's units — its part <paramref name="part"/>, of
    /// <paramref name="across"/> by <paramref name="down"/> pixels — at <paramref name="opacity"/>: one blended with its own alpha, one with a
    /// colour left out, or one only a codec reads, which no raster operation works with.
    /// </summary>
    public void Picture(LayoutRect destination, LayoutPicture picture, LayoutRect part, int across, int down, double opacity = 1)
    {
        if (across <= 0 || down <= 0 || part.Width == 0 || part.Height == 0) return;

        var logical = Logical;
        var area = _medium.Transformed(_medium.Rectangle(Normal(destination)), logical);
        var ink = _medium.PictureInk(picture, new LayoutRect(0, 0, across, down), Placement(destination, part, logical));
        if (opacity < 1) ink = _medium.Faded(ink, opacity);
        Put(new GeometryMark(area, ink, null));
    }

    /// <summary>
    /// A bitmap — its header and colour table, then its pixels — drawn into <paramref name="destination"/> by a raster operation, its part
    /// <paramref name="part"/>; or, with none, the operation drawn with the brush alone. One only a codec reads is drawn as it is.
    /// </summary>
    public void Bitmap(LayoutRect destination, byte[] info, byte[] bits, LayoutRect part, uint operation)
    {
        if (info.Length == 0)
        {
            Raster(destination, null, part, operation);
            return;
        }

        if (DeviceBitmaps.Pixels(info, bits) is { } pixels)
        {
            Raster(destination, pixels, part, operation);
            return;
        }

        var (across, down) = DeviceBitmaps.Size(info);
        if (DeviceBitmaps.Picture(_medium, info, bits) is { } coded) Picture(destination, coded, part, across, down);
    }
    /// <summary>A bitmap's pixels, one to a unit, carried so its part named lands on the destination, and on into the picture's units.</summary>
    private static LayoutMatrix Placement(LayoutRect destination, LayoutRect part, LayoutMatrix logical) =>
        new LayoutMatrix(1, 0, 0, 1, -part.X, -part.Y)
        * new LayoutMatrix(destination.Width / part.Width, 0, 0, destination.Height / part.Height, destination.X, destination.Y)
        * logical;
    /// <summary>A rectangle shaded from one colour to another, across or down.</summary>
    public void Gradient(LayoutPoint from, LayoutColor fromColour, LayoutPoint to, LayoutColor toColour, bool down)
    {
        var box = Normal(new LayoutRect(from.X, from.Y, to.X - from.X, to.Y - from.Y));
        if (box.Width <= 0 || box.Height <= 0) return;

        var start = Picture(from);
        var end = Picture(down ? new LayoutPoint(from.X, to.Y) : new LayoutPoint(to.X, from.Y));
        var ink = _medium.LinearGradient([(fromColour, 0), (toColour, 1)], start, end, LayoutMatrix.Identity);
        Put(new GeometryMark(_medium.Transformed(_medium.Rectangle(box), Logical), ink, null));
    }

    /// <summary>
    /// A triangle shaded between the colours of its corners, kept with the triangles shaded before it under the same clip and shaded with
    /// them into one picture once something else is drawn.
    /// </summary>
    public void Triangle(LayoutPoint a, LayoutColor aColour, LayoutPoint b, LayoutColor bColour, LayoutPoint c, LayoutColor cColour)
    {
        var clip = Effective();
        if (_shading is null || !ReferenceEquals(_shading.Clip, clip))
        {
            Flush();
            _shading = new GdiShading(clip);
        }

        _shading.Add(Picture(a), aColour, Picture(b), bColour, Picture(c), cColour);
    }

    // ── Laying ──────────────────────────────────────────────────────────────

    private void Put(LayoutMark mark, LayoutPaint? paint = null) => Put(() => Painted(mark, paint));

    /// <summary>What <paramref name="draw"/> lays, cut to the clip as it stands — after any raster operations still waiting.</summary>
    private void Put(Action draw)
    {
        Flush();
        Laid(draw, Effective());
    }

    private void Laid(LayoutMark mark, LayoutPaint? paint, LayoutShape? clip) => Laid(() => Painted(mark, paint), clip);

    private void Painted(LayoutMark mark, LayoutPaint? paint)
    {
        if (paint is not null) _into.Open("gdi-blend", stops: LayoutStops.None, paints: paint);
        _into.Draw(mark);
        if (paint is not null) _into.Close();
    }

    private void Laid(Action draw, LayoutShape? clip)
    {
        if (clip is not null) _into.Open("gdi-clip", stops: LayoutStops.None, paints: new LayoutPaint(Clip: clip));
        draw();
        if (clip is not null) _into.Close();
    }

    private static LayoutRect Normal(LayoutRect box) =>
        new(Math.Min(box.X, box.X + box.Width), Math.Min(box.Y, box.Y + box.Height), Math.Abs(box.Width), Math.Abs(box.Height));
}
