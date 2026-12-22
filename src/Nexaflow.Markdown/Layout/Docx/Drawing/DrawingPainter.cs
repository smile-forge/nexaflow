using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Drawing;

/// <summary>
/// What a drawing is painted with besides itself: the medium, the theme's colours and styles, the pictures its parts name, and what lays the
/// story a text box holds — a story laid at a width, as its tree and how tall it came to.
/// </summary>
internal sealed record DrawingCanvas(ILayoutMedium Medium, DocxTheme Theme, IReadOnlyDictionary<string, LayoutPicture> Pictures,
                                     Func<ContentNode, double, (LayoutTree Tree, double Height)?> Story, DocxStandIns StandIns)
{
    /// <summary>A scheme's colour by its name, as the theme says it — the colours a drawing names <c>accent1</c>, <c>tx1</c>.</summary>
    public uint? Scheme(string name) => Theme.Color(name);

    /// <summary>A face a drawing's words are set in, in the face Word draws <paramref name="family"/> in.</summary>
    public LayoutFace Face(string family, int weight = 400, bool italic = false) => Medium.Face(StandIns.For(family), weight, italic);
}

/// <summary>
/// Paints DrawingML (20.1): each shape's geometry filled and outlined as its own properties say, over what the theme's styles it names say;
/// its effects behind it; a picture cut to its crop; a group's members placed in its own space; a shape's text set inside its insets — all in
/// device-independent pixels, a point to every 96/72 of them.
/// </summary>
internal static class DrawingPainter
{
    /// <summary>
    /// Lays <paramref name="graphic"/> into <paramref name="into"/> filling <paramref name="box"/> — the drawing's box, in the frame of whatever
    /// is open — turned and mirrored as its transform says; <paramref name="group"/> is the fill of the group it stands in, where it does.
    /// </summary>
    public static void Paint(LayoutBuilder into, DrawingObject graphic, LayoutRect box, DrawingCanvas canvas, DrawingFill? group = null)
    {
        var medium = canvas.Medium;
        var transform = graphic.Transform;

        var turns = new List<LayoutTurn>();
        var centre = new LayoutPoint(box.Width / 2, box.Height / 2);
        if (transform is { FlipH: true } || transform is { FlipV: true })
        {
            var mirror = LayoutMatrix.Translation(-centre.X, -centre.Y) * LayoutMatrix.Scaling(transform.FlipH ? -1 : 1, transform.FlipV ? -1 : 1)
                         * LayoutMatrix.Translation(centre.X, centre.Y);
            turns.Add(medium.Turn(mirror));
        }

        if (transform is { Rotation: not 0 } turned) turns.Insert(0, medium.Rotation(turned.Rotation, centre));

        into.Open(DocxPieceKinds.Drawing, null, box.TopLeft, LayoutStops.None, paints: turns.Count > 0 ? new LayoutPaint(turns) : null);

        switch (graphic)
        {
            case DrawingShape shape:
                Shape(into, shape, box.Width, box.Height, canvas, group);
                break;

            case DrawingPicture picture:
                Picture(into, picture, box.Width, box.Height, canvas);
                break;

            case DrawingGroup members:
                Group(into, members, box.Width, box.Height, canvas);
                break;
        }

        into.Covers(new LayoutRect(0, 0, box.Width, box.Height));
        into.Close();
    }

    // ── Groups ──────────────────────────────────────────────────────────────

    private static void Group(LayoutBuilder into, DrawingGroup group, double width, double height, DrawingCanvas canvas)
    {
        var space = group.Transform;
        var scaleX = space is { ChildWidth: > 0 } ? width / DocxUnits.Dip(space.ChildWidth) : 1;
        var scaleY = space is { ChildHeight: > 0 } ? height / DocxUnits.Dip(space.ChildHeight) : 1;

        foreach (var member in group.Members)
        {
            if (member.Transform is not { } placed) continue;

            var box = new LayoutRect(
                (DocxUnits.Dip(placed.X - (space?.ChildX ?? 0))) * scaleX, (DocxUnits.Dip(placed.Y - (space?.ChildY ?? 0))) * scaleY,
                DocxUnits.Dip(placed.Width) * scaleX, DocxUnits.Dip(placed.Height) * scaleY);
            Paint(into, member, box, canvas, group.Fill);
        }
    }

    // ── Shapes ──────────────────────────────────────────────────────────────

    private static void Shape(LayoutBuilder into, DrawingShape shape, double width, double height, DrawingCanvas canvas, DrawingFill? group)
    {
        var medium = canvas.Medium;
        var (line, linePlaceholder) = Lined(shape, canvas);
        var stroke = Stroke(line, canvas, linePlaceholder, out var lineInk, out var lineWidth);
        var outlines = shape.Geometry.OutlinesAt(width, height, stroke is null ? 0 : lineWidth, medium);

        // WordArt draws its text bent to what the geometry draws, in place of it: filled, lined and shadowed as the shape would be.
        if (shape.TextPath is { } text)
            outlines = DrawingTextWarp.Warped(medium, text with { Family = canvas.StandIns.For(text.Family) }, [.. outlines.Select(outline => outline.Shape)], width, height) is { } warped
                ? [(warped, "norm", true)]
                : [];

        var (fill, fillPlaceholder) = Filled(shape, canvas);
        if (fill is DrawingGroupFill) fill = group;

        var effects = shape.Effects ?? Effected(shape, canvas, out _);

        var box = new LayoutRect(0, 0, width, height);
        var ink = Ink(fill, box, canvas, fillPlaceholder);

        if (effects?.Shadow is { Inner: false } shadow) Shadowed(into, outlines, shadow, canvas, ink is not null);
        if (effects?.Glow is { } glow) Glowed(into, outlines, glow, canvas);

        foreach (var (outline, mode, stroked) in outlines)
        {
            var shaded = mode switch
            {
                "none" => null,
                "lighten" => Toned(ink, fill, canvas, fillPlaceholder, "lumMod", 0.6, 0.4),
                "lightenLess" => Toned(ink, fill, canvas, fillPlaceholder, "lumMod", 0.8, 0.2),
                "darken" => Toned(ink, fill, canvas, fillPlaceholder, "lumMod", 0.6, 0),
                "darkenLess" => Toned(ink, fill, canvas, fillPlaceholder, "lumMod", 0.8, 0),
                _ => ink,
            };

            if (shaded is not null) into.Draw(new GeometryMark(outline, shaded, null));
            if (stroked && stroke is not null && lineInk is not null) Outlined(into, outline, line!, stroke, lineInk, lineWidth, medium);
        }

        if (line is not null && lineInk is not null && (line.Head is not null || line.Tail is not null))
            Arrows(into, outlines, line, lineInk, lineWidth, medium);

        if (shape.Story is { } story) Story(into, story, shape.Body, width, height, canvas);
    }

    /// <summary>A shape's fill: its own, else the theme's its style names — with the colour standing for the style's placeholder.</summary>
    private static (DrawingFill? Fill, uint? Placeholder) Filled(DrawingShape shape, DrawingCanvas canvas)
    {
        var placeholder = shape.Style?.Fill?.Color?.Resolve(canvas.Scheme);
        if (shape.Fill is not null) return (shape.Fill, placeholder);

        if (shape.Style?.Fill is not { Index: > 0 } reference) return (null, placeholder);

        var fills = reference.Index >= 1000 ? canvas.Theme.BackgroundFills : canvas.Theme.Fills;
        var at = (reference.Index >= 1000 ? reference.Index - 1000 : reference.Index) - 1;
        return (at >= 0 && at < fills.Count ? DrawingFill.In(Wrapped(fills[at])) : null, placeholder);
    }

    /// <summary>A shape's line: its own over the theme's its style names.</summary>
    private static (DrawingLine? Line, uint? Placeholder) Lined(DrawingShape shape, DrawingCanvas canvas)
    {
        var placeholder = shape.Style?.Line?.Color?.Resolve(canvas.Scheme);
        DrawingLine? themed = null;
        if (shape.Style?.Line is { Index: > 0 } reference && reference.Index - 1 < canvas.Theme.Lines.Count)
            themed = DrawingLine.Of(canvas.Theme.Lines[reference.Index - 1]);

        return (shape.Line?.Over(themed) ?? themed, placeholder);
    }

    private static DrawingEffects? Effected(DrawingShape shape, DrawingCanvas canvas, out uint? placeholder)
    {
        placeholder = shape.Style?.Effect?.Color?.Resolve(canvas.Scheme);
        if (shape.Style?.Effect is not { Index: > 0 } reference || reference.Index - 1 >= canvas.Theme.Effects.Count) return null;

        return DrawingEffects.Of(canvas.Theme.Effects[reference.Index - 1].Child(DocxSpaces.A, "effectLst"));
    }

    /// <summary>A theme's style entry is itself the fill; reading one from it asks its holder, which it is to itself.</summary>
    private static DocxElement Wrapped(DocxElement fill) => new(ContentNode.Branch(DocxKinds.Element, [fill]), DocxSpaces.A, "fill", [], false);

    // ── Inks ────────────────────────────────────────────────────────────────

    /// <summary>The ink <paramref name="fill"/> paints over <paramref name="box"/> in, or null for none.</summary>
    public static LayoutInk? Ink(DrawingFill? fill, LayoutRect box, DrawingCanvas canvas, uint? placeholder)
    {
        var medium = canvas.Medium;
        switch (fill)
        {
            case DrawingSolidFill solid when solid.Color?.Resolve(canvas.Scheme, placeholder) is { } argb:
                return Colour(medium, argb);

            case DrawingGradientFill gradient when gradient.Stops.Count > 0:
                var stops = gradient.Stops.Select(stop => (Colour(stop.Color?.Resolve(canvas.Scheme, placeholder) ?? 0xFF000000), stop.At)).ToList();
                if (gradient.Path is null)
                {
                    var radians = gradient.Angle * Math.PI / 180;
                    var (dx, dy) = (Math.Cos(radians) / 2, Math.Sin(radians) / 2);
                    return medium.Gradient(stops, new LayoutPoint(0.5 - dx, 0.5 - dy), new LayoutPoint(0.5 + dx, 0.5 + dy));
                }

                // Out from the rectangle the gradient names, to the box's farthest corner from it.
                var (l, t, r, b) = gradient.FillTo;
                var focus = new LayoutPoint(box.X + (box.Width * (l + (1 - l - r) / 2)), box.Y + (box.Height * (t + (1 - t - b) / 2)));
                var reachX = Math.Max(focus.X - box.X, box.Right - focus.X) * (gradient.Path == "circle" ? Math.Sqrt(2) : 1);
                var reachY = Math.Max(focus.Y - box.Y, box.Bottom - focus.Y) * (gradient.Path == "circle" ? Math.Sqrt(2) : 1);
                return medium.RadialGradient([.. stops.Select(stop => (stop.Item1, 1 - stop.At)).Reverse()], focus, reachX, reachY, focus, LayoutMatrix.Identity);

            case DrawingPatternFill pattern:
                return Pattern(pattern, box, canvas, placeholder);

            case DrawingPictureFill picture when (picture.Embed ?? picture.Link) is { } id && canvas.Pictures.TryGetValue(id, out var found):
                var shown = Cropped(box, picture);
                return medium.PictureInk(found, shown, LayoutMatrix.Identity);

            default:
                return null;
        }
    }

    private static LayoutColor Colour(uint argb) => new((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static LayoutInk Colour(ILayoutMedium medium, uint argb) => medium.Ink(Colour(argb));

    /// <summary>A path filled lighter or darker than the shape (<c>lighten</c>, <c>darken</c>): its solid colour toned; any other fill as it is.</summary>
    private static LayoutInk? Toned(LayoutInk? ink, DrawingFill? fill, DrawingCanvas canvas, uint? placeholder, string transform, double scale, double offset)
    {
        if (fill is not DrawingSolidFill { Color: { } color } || color.Resolve(canvas.Scheme, placeholder) is not { } argb) return ink;

        var toned = DrawingColors.Transformed(argb, transform, scale * 100000);
        if (offset > 0) toned = DrawingColors.Transformed(toned, "lumOff", offset * 100000);
        return Colour(canvas.Medium, toned);
    }

    /// <summary>
    /// A pattern (20.1.10.51): its cell of eight by eight dots, each in the foreground or the background colour, repeated across the shape —
    /// a dot of the cell a device-independent pixel.
    /// </summary>
    private static LayoutInk? Pattern(DrawingPatternFill pattern, LayoutRect box, DrawingCanvas canvas, uint? placeholder)
    {
        var medium = canvas.Medium;
        var foreground = Colour(medium, pattern.Foreground?.Resolve(canvas.Scheme, placeholder) ?? 0xFF000000);
        var background = Colour(medium, pattern.Background?.Resolve(canvas.Scheme, placeholder) ?? 0xFFFFFFFF);
        var rows = DrawingPatterns.Cell(pattern.Pattern);

        var cell = new LayoutBuilder(medium);
        cell.Open(DocxPieceKinds.Drawing, stops: LayoutStops.None);
        cell.Draw(new RuleMark(new LayoutRect(0, 0, 8, 8), background));
        for (var y = 0; y < 8; y++)
            for (var x = 0; x < 8; x++)
                if ((rows[y] & (0x80 >> x)) != 0) cell.Draw(new RuleMark(new LayoutRect(x, y, 1, 1), foreground));
        cell.Covers(new LayoutRect(0, 0, 8, 8));
        cell.Close();

        return medium.TileInk(cell.Seal().Root, new LayoutRect(0, 0, 8, 8), new LayoutVector(8, 8), LayoutMatrix.Identity, box);
    }

    /// <summary>Where a whole picture stands so that the part of it its crop keeps fills <paramref name="box"/>.</summary>
    private static LayoutRect Cropped(LayoutRect box, DrawingPictureFill picture)
    {
        var (l, t, r, b) = picture.Crop;
        var keptX = 1 - l - r;
        var keptY = 1 - t - b;
        if (keptX <= 0 || keptY <= 0) return box;

        var (sl, st, sr, sb) = picture.StretchTo;
        var into = new LayoutRect(box.X + (box.Width * sl), box.Y + (box.Height * st), box.Width * (1 - sl - sr), box.Height * (1 - st - sb));
        var wholeWidth = into.Width / keptX;
        var wholeHeight = into.Height / keptY;
        return new LayoutRect(into.X - (wholeWidth * l), into.Y - (wholeHeight * t), wholeWidth, wholeHeight);
    }

    // ── Lines ───────────────────────────────────────────────────────────────

    /// <summary>The stroke a line is drawn with, its ink and its width in device-independent pixels — none for a line filled with nothing.</summary>
    private static LayoutStroke? Stroke(DrawingLine? line, DrawingCanvas canvas, uint? placeholder, out LayoutInk? ink, out double width)
    {
        ink = null;
        width = 0;
        if (line is null) return null;

        var box = new LayoutRect(0, 0, 1, 1);
        ink = line.Fill is null or DrawingNoFill ? null : Ink(line.Fill, box, canvas, placeholder);
        if (ink is null) return null;

        width = Math.Max(DocxUnits.Dip(line.Width ?? 0.75), 0.25);

        double[] dashes = line.CustomDash is { Count: > 0 } custom ? [.. custom] : line.Dash switch
        {
            "dot" => [1, 1],
            "dash" => [4, 3],
            "lgDash" => [8, 3],
            "dashDot" => [4, 3, 1, 3],
            "lgDashDot" => [8, 3, 1, 3],
            "lgDashDotDot" => [8, 3, 1, 3, 1, 3],
            "sysDash" => [3, 1],
            "sysDot" => [1, 1],
            "sysDashDot" => [3, 1, 1, 1],
            "sysDashDotDot" => [3, 1, 1, 1, 1, 1],
            _ => [],
        };

        var cap = line.Cap switch { "rnd" => StrokeCap.Round, "sq" => StrokeCap.Square, _ => StrokeCap.Flat };
        var join = line.Join switch { "round" => StrokeJoin.Round, "bevel" => StrokeJoin.Bevel, _ => StrokeJoin.Miter };

        return canvas.Medium.Stroke(ink, width, dashes, new StrokeEnds(cap, cap, cap == StrokeCap.Flat ? StrokeCap.Flat : cap, join));
    }

    /// <summary>
    /// Strokes <paramref name="outline"/> as <paramref name="line"/> says: once, or as the bands of a compound line — two thirds of a double
    /// line's width inked either side of a gap, a triple line's middle band and its two outer ones.
    /// </summary>
    private static void Outlined(LayoutBuilder into, LayoutShape outline, DrawingLine line, LayoutStroke stroke, LayoutInk ink, double width, ILayoutMedium medium)
    {
        switch (line.Compound)
        {
            case "dbl" or "thickThin" or "thinThick":
                // The bands either side of the line's middle: what the whole width covers, less its middle third.
                var gap = line.Compound == "dbl" ? 1.0 / 3 : 0.2;
                into.Draw(new GeometryMark(medium.Combine(medium.Widen(outline, width), medium.Widen(outline, width * gap), ShapeCombine.Exclude), ink, null));
                return;

            case "tri":
                into.Draw(new GeometryMark(medium.Combine(medium.Widen(outline, width), medium.Widen(outline, width * 0.6), ShapeCombine.Exclude), ink, null));
                into.Draw(new GeometryMark(medium.Widen(outline, width * 0.2), ink, null));
                return;

            default:
                into.Draw(new GeometryMark(outline, null, stroke));
                return;
        }
    }
    /// <summary>The arrowheads at a line's ends, sized by its width, pointing along where it starts and ends.</summary>
    private static void Arrows(LayoutBuilder into, IReadOnlyList<(LayoutShape Shape, string Fill, bool Stroke)> outlines, DrawingLine line, LayoutInk ink,
                               double width, ILayoutMedium medium)
    {
        var stroked = outlines.Where(outline => outline.Stroke).Select(outline => outline.Shape).ToList();
        if (stroked.Count == 0) return;

        var figures = medium.Flattened(stroked[0], 0.25);
        if (figures.Count == 0 || figures[0].Points.Length < 2) return;

        var points = figures[0].Points;
        if (line.Head is { } head) Arrow(into, head, points[0], points[1], ink, width, medium);
        var last = figures[^1].Points;
        if (line.Tail is { } tail && last.Length >= 2) Arrow(into, tail, last[^1], last[^2], ink, width, medium);
    }

    private static void Arrow(LayoutBuilder into, DrawingLineEnd end, LayoutPoint tip, LayoutPoint toward, LayoutInk ink, double width, ILayoutMedium medium)
    {
        double Size(string written) => written switch { "sm" => 2, "lg" => 5, _ => 3 };

        var length = Size(end.Length) * Math.Max(width, 1);
        var half = Size(end.Width) * Math.Max(width, 1) / 2;
        var (dx, dy) = (toward.X - tip.X, toward.Y - tip.Y);
        var distance = Math.Sqrt((dx * dx) + (dy * dy));
        if (distance <= 0) return;

        var (ux, uy) = (dx / distance, dy / distance);
        var (nx, ny) = (-uy, ux);
        LayoutPoint Along(double back, double side) => new(tip.X + (ux * back) + (nx * side), tip.Y + (uy * back) + (ny * side));

        var outline = medium.Outline(evenOdd: false);
        switch (end.Kind)
        {
            case "oval":
                into.Draw(new GeometryMark(medium.Ellipse(Along(length / 2, 0), length / 2, half), ink, null));
                return;

            case "diamond":
                outline.Begin(tip);
                outline.LineTo(Along(length / 2, half));
                outline.LineTo(Along(length, 0));
                outline.LineTo(Along(length / 2, -half));
                break;

            case "stealth":
                outline.Begin(tip);
                outline.LineTo(Along(length, half));
                outline.LineTo(Along(length * 0.6, 0));
                outline.LineTo(Along(length, -half));
                break;

            case "arrow":
                outline.Begin(Along(length, half), filled: false, closed: false);
                outline.LineTo(tip);
                outline.LineTo(Along(length, -half));
                into.Draw(new GeometryMark(outline.Close(), null, medium.Stroke(ink, width)));
                return;

            default:
                outline.Begin(tip);
                outline.LineTo(Along(length, half));
                outline.LineTo(Along(length, -half));
                break;
        }

        into.Draw(new GeometryMark(outline.Close(), ink, null));
    }

    // ── Effects ─────────────────────────────────────────────────────────────

    /// <summary>A shadow: the shape's outline, in the shadow's colour, moved as far and as the way it falls, its blur spread as fading rings.</summary>
    private static void Shadowed(LayoutBuilder into, IReadOnlyList<(LayoutShape Shape, string Fill, bool Stroke)> outlines, DrawingShadow shadow,
                                 DrawingCanvas canvas, bool filled)
    {
        if (shadow.Color?.Resolve(canvas.Scheme) is not { } argb) return;

        var medium = canvas.Medium;
        var radians = shadow.Direction * Math.PI / 180;
        var distance = DocxUnits.Dip(shadow.Distance);
        var moved = LayoutMatrix.Translation(Math.Cos(radians) * distance, Math.Sin(radians) * distance);
        var blur = DocxUnits.Dip(shadow.Blur);

        foreach (var (outline, mode, _) in outlines)
        {
            if (mode == "none" && filled) continue;

            var cast = medium.Transformed(outline, moved);
            if (blur <= 0.5)
            {
                into.Draw(new GeometryMark(cast, Colour(medium, argb), null));
                continue;
            }

            // A blur is drawn as the shadow's edge spread over its radius: rings of falling strength laid on the core.
            const int Rings = 4;
            var alpha = (argb >> 24) / 255.0;
            into.Draw(new GeometryMark(cast, Colour(medium, Faded(argb, alpha * 0.5)), null));
            for (var ring = 1; ring <= Rings; ring++)
            {
                var spread = medium.Widen(cast, blur * ring / Rings);
                into.Draw(new GeometryMark(spread, Colour(medium, Faded(argb, alpha * 0.5 / Rings)), null));
            }
        }
    }

    private static void Glowed(LayoutBuilder into, IReadOnlyList<(LayoutShape Shape, string Fill, bool Stroke)> outlines, (DrawingColor? Color, double Radius) glow, DrawingCanvas canvas)
    {
        if (glow.Color?.Resolve(canvas.Scheme) is not { } argb || glow.Radius <= 0) return;

        var medium = canvas.Medium;
        var radius = DocxUnits.Dip(glow.Radius);
        var alpha = (argb >> 24) / 255.0;
        const int Rings = 4;
        foreach (var (outline, _, _) in outlines)
            for (var ring = Rings; ring >= 1; ring--)
                into.Draw(new GeometryMark(medium.Widen(outline, radius * 2 * ring / Rings), Colour(medium, Faded(argb, alpha / Rings)), null));
    }

    private static uint Faded(uint argb, double alpha) => ((uint)Math.Clamp(Math.Round(alpha * 255), 0, 255) << 24) | (argb & 0x00FFFFFF);

    // ── Pictures ────────────────────────────────────────────────────────────

    private static void Picture(LayoutBuilder into, DrawingPicture picture, double width, double height, DrawingCanvas canvas)
    {
        var medium = canvas.Medium;
        var box = new LayoutRect(0, 0, width, height);
        var id = picture.Fill.Embed ?? picture.Fill.Link;
        var stroke = Stroke(picture.Line, canvas, null, out var lineInk, out var lineWidth);
        var outlines = picture.Geometry.OutlinesAt(width, height, stroke is null ? 0 : lineWidth, medium);

        if (picture.Effects?.Shadow is { Inner: false } shadow) Shadowed(into, outlines, shadow, canvas, filled: true);

        if (id is not null && canvas.Pictures.TryGetValue(id, out var found))
        {
            var shown = Cropped(box, picture.Fill);
            var clip = picture.Geometry.Preset is null or "rect" && shown == box ? null : outlines.Count > 0 ? outlines[0].Shape : medium.Rectangle(box);

            into.Open(DocxPieceKinds.Drawing, null, default, LayoutStops.None,
                      paints: new LayoutPaint(Clip: clip ?? medium.Rectangle(box), Opacity: picture.Fill.Opacity));
            into.Draw(new PictureMark(found, shown));
            into.Covers(box);
            into.Close();
        }

        if (stroke is not null && lineInk is not null)
            foreach (var (outline, _, stroked) in outlines)
                if (stroked) Outlined(into, outline, picture.Line!, stroke, lineInk, lineWidth, medium);
    }

    // ── Text ────────────────────────────────────────────────────────────────

    /// <summary>
    /// A text box's story, laid inside the shape's insets and stood up and down as its body anchors it — turned a quarter where its text runs
    /// down the page.
    /// </summary>
    private static void Story(LayoutBuilder into, ContentNode story, DrawingTextBody body, double width, double height, DrawingCanvas canvas)
    {
        var (left, top, right, bottom) = (DocxUnits.Dip(body.Left), DocxUnits.Dip(body.Top), DocxUnits.Dip(body.Right), DocxUnits.Dip(body.Bottom));
        var upright = body.Vertical == "horz";
        var (room, across) = upright ? (width - left - right, height - top - bottom) : (height - top - bottom, width - left - right);

        if (canvas.Story(story, Math.Max(room, 4)) is not { } laid) return;

        var free = across - laid.Height;
        var down = body.Anchor switch
        {
            "ctr" => Math.Max(0, free / 2),
            "b" => Math.Max(0, free),
            _ => 0,
        };

        // A box its words do not grow shows those within its insets, and cuts the rest.
        var cut = free < -0.01 && body.Fit != "shape";
        if (cut) into.Open(DocxPieceKinds.Drawing, null, default, LayoutStops.None, paints: new LayoutPaint(Clip: canvas.Medium.Rectangle(new LayoutRect(0, 0, width, Math.Max(height - bottom, 0)))));

        if (upright)
        {
            into.Mount(new LayoutMount(laid.Tree), new LayoutPoint(left, top + down));
            if (cut) into.Close();
            return;
        }

        // Text running down the page: laid across, then turned a quarter clockwise (or back, for text read bottom to top) about the box.
        var turn = body.Vertical is "vert270" ? -90 : 90;
        var origin = turn == 90 ? new LayoutPoint(width - right - down, top) : new LayoutPoint(left + down, height - bottom);
        into.Open(DocxPieceKinds.Drawing, null, origin, LayoutStops.None, paints: new LayoutPaint([canvas.Medium.Rotation(turn, default)]));
        into.Mount(new LayoutMount(laid.Tree), default);
        into.Close();
        if (cut) into.Close();
    }
}
