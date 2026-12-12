namespace Nexaflow.Markdown.Docx.Drawing;

/// <summary>
/// Reads a drawing written in VML (<c>w:pict</c>, <c>w:object</c>; ECMA-376 Part 4, 19.1) into what DrawingML draws — where it stands among
/// the text, and the shape, picture or group it draws with its fill, line, shadow and text — so it is placed, drawn and edited as every other
/// drawing is. A shape's geometry is VML's own (<see cref="VmlGeometry"/>), from the path and formulas it or the shape type it names writes.
/// </summary>
/// <param name="shapeType">The shape type (<c>v:shapetype</c>) an id names, wherever in the document Word wrote it — once, where it was first used.</param>
/// <param name="picture">Looks for the picture the relationship an id names, for the drawing to hold.</param>
internal sealed class VmlReader(Func<string, DocxElement?> shapeType, Action<string?> picture)
{
    /// <summary>A drawing VML writes nothing drawable in: placed on its line, as big as nothing.</summary>
    private static readonly DrawingPlacement Unplaced = new(true, 0, 0, default, default, "inline", "bothSides", null, false, 0, true, true, null, null, false);

    /// <summary>Where the drawing <paramref name="holder"/> writes stands among the text, and what it draws — or null for nothing drawable.</summary>
    public (DrawingPlacement Placement, DrawingObject? Graphic) Read(DocxElement holder)
    {
        foreach (var member in holder.Elements())
        {
            if (member.Space != DocxSpaces.V || member.Local == "shapetype") continue;

            var style = VmlValues.Style(member.Attribute("style"));
            if (Drawn(member, style, top: true) is not { } graphic) continue;

            return (Placement(member, style, graphic), graphic);
        }

        return (Unplaced, null);
    }

    /// <summary>
    /// What <paramref name="member"/> draws: a shape, a picture, or a group of them — placed where its style says in the coordinate space of
    /// the group holding it, or, for a drawing's own shape (<paramref name="top"/>), at the origin, as big as its style says in points.
    /// </summary>
    private DrawingObject? Drawn(DocxElement member, IReadOnlyDictionary<string, string> style, bool top)
    {
        var type = member.Local == "shape" && member.Attribute("type") is { Length: > 1 } named ? shapeType(named.TrimStart('#')) : null;
        var unit = top ? VmlValues.PixelPoints : 1;

        var (x, y, width, height) = Box(member, style, unit);
        var (flipH, flipV) = Flipped(style);
        var rotation = VmlValues.Angle(style.GetValueOrDefault("rotation")) ?? 0;

        // A line's own ends say which way it runs; its box is what they span.
        if (member.Local == "line")
        {
            var from = VmlValues.Pair(member.Attribute("from"), unit, (0, 0));
            var to = VmlValues.Pair(member.Attribute("to"), unit, (0, 0));
            (x, y, width, height) = (Math.Min(from.X, to.X) + x, Math.Min(from.Y, to.Y) + y, Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
            flipH ^= to.X < from.X;
            flipV ^= to.Y < from.Y;
        }

        var transform = top
            ? new DrawingTransform(0, 0, width, height, rotation, flipH, flipV, 0, 0, width, height)
            : new DrawingTransform(x, y, width, height, rotation, flipH, flipV, 0, 0, width, height);

        var name = member.Attribute("id");
        var description = member.Attribute("alt");

        if (member.Local == "group") return Group(member, transform, name, description);

        var geometry = Geometry(member, type, width, height, unit);
        if (geometry is null) return null;

        var effects = Shadow(member, type);
        if (member.Local == "image" || member.Child(DocxSpaces.V, "imagedata") is not null)
        {
            var data = member.Local == "image" ? member : member.Child(DocxSpaces.V, "imagedata")!;
            return Picture(member, type, data, transform, name, description, geometry, effects);
        }

        var textbox = member.Child(DocxSpaces.V, "textbox");
        return new DrawingShape(transform, name, description, geometry, Fill(member, type), Line(member, type), effects, null,
                                Body(style, textbox), textbox?.Child(DocxSpaces.W, "txbxContent"), null, TextPath(member, type));
    }

    /// <summary>
    /// Where <paramref name="member"/>'s style puts it and how big — <c>left</c> and <c>margin-left</c>, <c>top</c> and <c>margin-top</c>,
    /// <c>width</c>, <c>height</c> — each <paramref name="unit"/> points to what it writes without a unit.
    /// </summary>
    private static (double X, double Y, double Width, double Height) Box(DocxElement member, IReadOnlyDictionary<string, string> style, double unit)
    {
        double Of(string name) => VmlValues.Length(style.GetValueOrDefault(name), unit) ?? 0;

        return (Of("left") + Of("margin-left"), Of("top") + Of("margin-top"), Math.Max(0, Of("width")), Math.Max(0, Of("height")));
    }

    private static (bool H, bool V) Flipped(IReadOnlyDictionary<string, string> style)
    {
        var flip = style.GetValueOrDefault("flip") ?? string.Empty;
        return (flip.Contains('x', StringComparison.OrdinalIgnoreCase), flip.Contains('y', StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A group (<c>v:group</c>): its members, each placed in the space its <c>coordorigin</c> and <c>coordsize</c> lay over its box.</summary>
    private DrawingGroup Group(DocxElement group, DrawingTransform transform, string? name, string? description)
    {
        var origin = VmlValues.Pair(group.Attribute("coordorigin"), 1, (0, 0));
        var size = VmlValues.Pair(group.Attribute("coordsize"), 1, (1000, 1000));

        var members = new List<DrawingObject>();
        foreach (var member in group.Elements())
        {
            if (member.Space != DocxSpaces.V || member.Local == "shapetype") continue;

            if (Drawn(member, VmlValues.Style(member.Attribute("style")), top: false) is { } drawn) members.Add(drawn);
        }

        return new DrawingGroup(transform with { ChildX = origin.X, ChildY = origin.Y, ChildWidth = size.X, ChildHeight = size.Y },
                                name, description, members, null);
    }

    /// <summary>
    /// The geometry <paramref name="member"/> is drawn in: a rectangle, a rounded one, an ellipse or a line as its element names, the points of
    /// a polyline, or — for a <c>v:shape</c> — the path, formulas and adjust values it writes over those of the shape type it names.
    /// </summary>
    private static DrawingShapeGeometry? Geometry(DocxElement member, DocxElement? type, double width, double height, double unit)
    {
        switch (member.Local)
        {
            case "rect" or "image":
                return DrawingShapeGeometry.Rectangle;

            case "roundrect":
                // The corners' radius is the arc size's share of half the shorter side; DrawingML's is its share of the whole of it.
                var arc = VmlValues.Fraction(member.Attribute("arcsize")) ?? 0.2;
                return new DrawingShapeGeometry("roundRect", null, [new DrawingGuide("adj", $"val {Math.Round(arc * 50000)}")]);

            case "oval":
                return new DrawingShapeGeometry("ellipse", null, []);

            case "line":
                return new DrawingShapeGeometry("line", null, []);

            case "polyline":
                return Polyline(member, unit);

            case "shape":
                break;

            default:
                return null;
        }

        var path = member.Child(DocxSpaces.V, "path") ?? type?.Child(DocxSpaces.V, "path");
        var written = member.Attribute("path") ?? path?.Attribute("v") ?? type?.Attribute("path");
        if (written is null) return DrawingShapeGeometry.Rectangle;

        var origin = VmlValues.Pair(member.Attribute("coordorigin") ?? type?.Attribute("coordorigin"), 1, (0, 0));
        var size = VmlValues.Pair(member.Attribute("coordsize") ?? type?.Attribute("coordsize"), 1, (1000, 1000));
        var formulas = (member.Child(DocxSpaces.V, "formulas") ?? type?.Child(DocxSpaces.V, "formulas"))?.Elements(DocxSpaces.V, "f")
                           .Select(formula => formula.Attribute("eqn") ?? string.Empty).ToArray() ?? [];

        return new DrawingShapeGeometry(null, null, [], new VmlGeometry(origin.X, origin.Y, size.X, size.Y, written, formulas,
            Adjusts(member.Attribute("adj"), type?.Attribute("adj")),
            VmlValues.Switch(path?.Attribute("fillok")) != false, VmlValues.Switch(path?.Attribute("strokeok")) != false));
    }

    /// <summary>The adjust values a shape writes, each standing for its shape type's where it writes one — a value left out keeping the type's.</summary>
    private static IReadOnlyList<double> Adjusts(string? own, string? usual)
    {
        static string[] Split(string? written) => written?.Split(',') ?? [];

        var (mine, theirs) = (Split(own), Split(usual));
        var adjusts = new double[Math.Max(mine.Length, theirs.Length)];
        for (var at = 0; at < adjusts.Length; at++)
            adjusts[at] = (at < mine.Length ? VmlValues.Length(mine[at], 1) : null) ?? (at < theirs.Length ? VmlValues.Length(theirs[at], 1) : null) ?? 0;

        return adjusts;
    }

    /// <summary>A polyline's points (<c>points</c>), as a path over the box they span.</summary>
    private static DrawingShapeGeometry Polyline(DocxElement member, double unit)
    {
        var numbers = (member.Attribute("points") ?? string.Empty).Split([',', ' '], StringSplitOptions.RemoveEmptyEntries)
                                                                   .Select(written => VmlValues.Length(written, unit) ?? 0).ToArray();
        var points = new List<(double X, double Y)>();
        for (var at = 0; at + 1 < numbers.Length; at += 2) points.Add((numbers[at], numbers[at + 1]));
        if (points.Count < 2) return new DrawingShapeGeometry("line", null, []);

        var (left, top) = (points.Min(point => point.X), points.Min(point => point.Y));
        var (width, height) = (points.Max(point => point.X) - left, points.Max(point => point.Y) - top);

        static string Number(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        var commands = points.Select((point, at) => new DrawingPathCommand(at == 0 ? "moveTo" : "lnTo", [Number(point.X - left), Number(point.Y - top)])).ToList();
        var closed = points[0] == points[^1];
        if (closed) commands.Add(new DrawingPathCommand("close", []));

        var definition = new DrawingGeometryDefinition([], [], null, [new DrawingPath(Math.Max(width, 1e-6), Math.Max(height, 1e-6), closed ? "norm" : "none", true, commands)]);
        return new DrawingShapeGeometry(null, definition, []);
    }

    /// <summary>
    /// How <paramref name="member"/> is filled: not at all where it or its type says <c>filled="f"</c>; else in its fill colour (white where
    /// none is written), as a gradient to a second colour, or with a picture tiled or stretched — as its <c>v:fill</c> says.
    /// </summary>
    private DrawingFill Fill(DocxElement member, DocxElement? type)
    {
        var fill = member.Child(DocxSpaces.V, "fill") ?? type?.Child(DocxSpaces.V, "fill");
        if (VmlValues.Switch(member.Attribute("filled") ?? type?.Attribute("filled")) == false || VmlValues.Switch(fill?.Attribute("on")) == false)
            return DrawingNoFill.Instance;

        var color = VmlValues.Color(fill?.Attribute("color") ?? member.Attribute("fillcolor") ?? type?.Attribute("fillcolor")) ?? 0xFFFFFFFF;
        var opacity = VmlValues.Fraction(fill?.Attribute("opacity")) ?? 1;

        switch (fill?.Attribute("type"))
        {
            case "gradient" or "gradientRadial":
                return Gradient(fill, color, opacity);

            case "tile" or "frame" or "pattern" when (fill.Attribute(DocxSpaces.R, "id") ?? fill.Attribute(DocxSpaces.O, "relid")) is { } id:
                picture(id);
                return new DrawingPictureFill(id, null, default, fill.Attribute("type") != "frame", default, opacity);

            default:
                return new DrawingSolidFill(Colour(color, opacity));
        }
    }

    /// <summary>
    /// A gradient (<c>type="gradient"</c>, <c>"gradientRadial"</c>): from the fill colour to <c>color2</c>, or through the stops <c>colors</c>
    /// lists — mirrored about where <c>focus</c> puts the second colour — at the angle it says, or out from where <c>focusposition</c> says.
    /// </summary>
    private static DrawingGradientFill Gradient(DocxElement fill, uint color, double opacity)
    {
        var second = VmlValues.Color(fill.Attribute("color2"), color) ?? 0xFFFFFFFF;
        var secondOpacity = VmlValues.Fraction(fill.Attribute(DocxSpaces.O, "opacity2")) ?? opacity;

        var stops = new List<(double At, DrawingColor? Color)>();
        if (fill.Attribute("colors") is { Length: > 0 } listed)
            foreach (var stop in listed.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var words = stop.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                if (words.Length == 2 && VmlValues.Fraction(words[0]) is { } at && VmlValues.Color(words[1], color) is { } listedColor)
                    stops.Add((at, Colour(listedColor, opacity)));
            }

        if (stops.Count == 0) stops = [(0, Colour(color, opacity)), (1, Colour(second, secondOpacity))];

        // The focus says where the second colour stands: at the end for none, at the start for all of it, between for a band — the gradient
        // mirrored about it, the colours turned about where it is written below nought.
        var focus = Math.Clamp(VmlValues.Fraction(fill.Attribute("focus")) ?? 0, -1, 1);
        if (focus != 0)
        {
            var band = 1 - Math.Abs(focus);
            var (outer, inner) = focus > 0 ? (stops[0].Color, stops[^1].Color) : (stops[^1].Color, stops[0].Color);
            stops = band <= 0 ? [(0, inner), (1, outer)] : [(0, outer), (band, inner), (1, outer)];
        }

        if (fill.Attribute("type") == "gradientRadial")
        {
            var (x, y) = VmlValues.Pair(fill.Attribute("focusposition"), 1, (0, 0));
            return new DrawingGradientFill(stops, 0, false, "rect", (x, y, 1 - x, 1 - y), true);
        }

        // VML turns its gradient counter-clockwise from running top to bottom; DrawingML turns its clockwise from running left to right.
        var angle = VmlValues.Angle(fill.Attribute("angle")) ?? 0;
        return new DrawingGradientFill(stops, ((90 - angle) % 360 + 360) % 360, false, null, default, true);
    }

    /// <summary>
    /// How <paramref name="member"/>'s outline is drawn, or null where it or its type says <c>stroked="f"</c>: its colour and weight —
    /// black, three quarters of a point, where none is written — its dashes, ends, joins and arrowheads, as its <c>v:stroke</c> says.
    /// </summary>
    private static DrawingLine? Line(DocxElement member, DocxElement? type)
    {
        var stroke = member.Child(DocxSpaces.V, "stroke") ?? type?.Child(DocxSpaces.V, "stroke");
        if (VmlValues.Switch(member.Attribute("stroked") ?? type?.Attribute("stroked")) == false || VmlValues.Switch(stroke?.Attribute("on")) == false)
            return null;

        var fill = VmlValues.Color(member.Attribute("fillcolor") ?? type?.Attribute("fillcolor"));
        var color = VmlValues.Color(stroke?.Attribute("color") ?? member.Attribute("strokecolor") ?? type?.Attribute("strokecolor"), fill) ?? 0xFF000000;
        var weight = VmlValues.Length(stroke?.Attribute("weight") ?? member.Attribute("strokeweight") ?? type?.Attribute("strokeweight"), VmlValues.EmuPoints) ?? 0.75;
        var opacity = VmlValues.Fraction(stroke?.Attribute("opacity")) ?? 1;

        var dash = stroke?.Attribute("dashstyle") switch
        {
            "shortdash" => "sysDash",
            "shortdot" => "sysDot",
            "shortdashdot" => "sysDashDot",
            "shortdashdotdot" => "sysDashDotDot",
            "dot" => "dot",
            "dash" => "dash",
            "longdash" => "lgDash",
            "dashdot" => "dashDot",
            "longdashdot" => "lgDashDot",
            "longdashdotdot" => "lgDashDotDot",
            _ => null,
        };

        var compound = stroke?.Attribute("linestyle") switch
        {
            "thinThin" => "dbl",
            "thinThick" => "thinThick",
            "thickThin" => "thickThin",
            "thickBetweenThin" => "tri",
            _ => null,
        };

        var cap = stroke?.Attribute("endcap") switch { "round" => "rnd", "square" => "sq", "flat" => "flat", _ => null };
        var join = stroke?.Attribute("joinstyle") is "round" or "bevel" or "miter" ? stroke.Attribute("joinstyle") : null;

        return new DrawingLine(weight, new DrawingSolidFill(Colour(color, opacity)), dash, null, cap, join, compound,
                               Arrow(stroke, "start"), Arrow(stroke, "end"));
    }

    /// <summary>The arrowhead <paramref name="stroke"/> draws at one end of its line (<c>startarrow</c>, <c>endarrow</c>), or null for none.</summary>
    private static DrawingLineEnd? Arrow(DocxElement? stroke, string end)
    {
        var kind = stroke?.Attribute(end + "arrow") switch
        {
            "block" => "triangle",
            "classic" => "stealth",
            "oval" => "oval",
            "diamond" => "diamond",
            "open" => "arrow",
            _ => null,
        };

        if (kind is null) return null;

        static string Size(string? written) => written switch { "narrow" or "short" => "sm", "wide" or "long" => "lg", _ => "med" };

        return new DrawingLineEnd(kind, Size(stroke!.Attribute(end + "arrowwidth")), Size(stroke.Attribute(end + "arrowlength")));
    }

    /// <summary>The shadow <paramref name="member"/> casts (<c>v:shadow on="t"</c>): grey, two points down and right, where it says no other.</summary>
    private static DrawingEffects? Shadow(DocxElement member, DocxElement? type)
    {
        var shadow = member.Child(DocxSpaces.V, "shadow") ?? type?.Child(DocxSpaces.V, "shadow");
        if (shadow is null || VmlValues.Switch(shadow.Attribute("on")) != true) return null;

        var color = VmlValues.Color(shadow.Attribute("color")) ?? 0xFF808080;
        var opacity = VmlValues.Fraction(shadow.Attribute("opacity")) ?? 1;
        var (x, y) = VmlValues.Pair(shadow.Attribute("offset"), VmlValues.EmuPoints, (2, 2));

        return new DrawingEffects(new DrawingShadow(Colour(color, opacity), 0, Math.Sqrt((x * x) + (y * y)), Math.Atan2(y, x) * 180 / Math.PI, false, 1, 1),
                                  null, null, null);
    }

    /// <summary>
    /// A picture (<c>v:imagedata</c>, <c>v:image</c>): the part its relationship names, cropped as it says, filling the shape's geometry — with
    /// the shape's line where it draws one.
    /// </summary>
    private DrawingPicture Picture(DocxElement member, DocxElement? type, DocxElement data, DrawingTransform transform, string? name, string? description,
                                   DrawingShapeGeometry geometry, DrawingEffects? effects)
    {
        var id = data.Attribute(DocxSpaces.R, "id") ?? data.Attribute(DocxSpaces.O, "relid") ?? data.Attribute(DocxSpaces.R, "pict");
        var link = data.Attribute(DocxSpaces.R, "href");
        picture(id);
        picture(link);

        double Crop(string side) => VmlValues.Fraction(data.Attribute("crop" + side)) ?? 0;

        var fill = new DrawingPictureFill(id, link, (Crop("left"), Crop("top"), Crop("right"), Crop("bottom")), false, default, 1);
        return new DrawingPicture(transform, name, description ?? data.Attribute(DocxSpaces.O, "title"), fill, geometry, Line(member, type), effects);
    }

    /// <summary>
    /// How a text box's story is set in its shape (<c>v:textbox</c>): its insets — a tenth of an inch across and a twentieth down where it
    /// writes none — where it stands up and down (<c>v-text-anchor</c>), whether it wraps, which way it runs, and whether the shape grows to it.
    /// </summary>
    private static DrawingTextBody Body(IReadOnlyDictionary<string, string> style, DocxElement? textbox)
    {
        var usual = DrawingTextBody.Usual;
        if (textbox is null) return usual;

        var inset = (textbox.Attribute("inset") ?? string.Empty).Split(',');
        double Inset(int at, double fallback) => at < inset.Length ? VmlValues.Length(inset[at], VmlValues.EmuPoints) ?? fallback : fallback;

        var own = VmlValues.Style(textbox.Attribute("style"));
        var anchor = style.GetValueOrDefault("v-text-anchor") ?? "top";
        var flow = own.GetValueOrDefault("layout-flow");
        var vertical = flow is "vertical" or "vertical-ideographic"
            ? own.GetValueOrDefault("mso-layout-flow-alt") == "bottom-to-top" ? "vert270" : "vert"
            : "horz";

        return usual with
        {
            Left = Inset(0, usual.Left),
            Top = Inset(1, usual.Top),
            Right = Inset(2, usual.Right),
            Bottom = Inset(3, usual.Bottom),
            Anchor = anchor.StartsWith("middle", StringComparison.Ordinal) ? "ctr" : anchor.StartsWith("bottom", StringComparison.Ordinal) ? "b" : "t",
            AnchorCentred = anchor.EndsWith("-center", StringComparison.Ordinal),
            Wraps = style.GetValueOrDefault("mso-wrap-style") != "none",
            Vertical = vertical,
            Fit = VmlValues.Switch(own.GetValueOrDefault("mso-fit-shape-to-text")) == true ? "shape" : "none",
        };
    }

    /// <summary>
    /// The WordArt text <paramref name="member"/> draws in place of its outline (<c>v:textpath on="t"</c>), as it or the shape type it names
    /// writes it — or null where it draws none.
    /// </summary>
    private static VmlTextPath? TextPath(DocxElement member, DocxElement? type)
    {
        var own = member.Child(DocxSpaces.V, "textpath");
        var usual = type?.Child(DocxSpaces.V, "textpath");
        if (VmlValues.Switch(own?.Attribute("on") ?? usual?.Attribute("on")) != true) return null;

        var text = own?.Attribute("string") ?? usual?.Attribute("string");
        if (string.IsNullOrEmpty(text)) return null;

        var style = VmlValues.Style(own?.Attribute("style") ?? usual?.Attribute("style"));
        var family = (style.GetValueOrDefault("font-family") ?? "Arial").Trim().Trim('"', '\'').Trim();
        var weight = style.GetValueOrDefault("font-weight");

        return new VmlTextPath(text, family.Length > 0 ? family : "Arial",
                               weight is "bold" or "bolder" || (int.TryParse(weight, out var heavy) && heavy >= 600),
                               style.GetValueOrDefault("font-style") is "italic" or "oblique",
                               VmlValues.Switch(own?.Attribute("trim") ?? usual?.Attribute("trim")) == true,
                               style.GetValueOrDefault("v-text-align") ?? "center");
    }

    /// <summary>
    /// Where a drawing's own shape stands among the text: on its line where its style is not <c>position:absolute</c>; else floating, placed
    /// from what <c>mso-position-horizontal-relative</c> and <c>-vertical-relative</c> name — the column and the paragraph where they name
    /// none — aligned or offset as they say, the text kept off it as its <c>w10:wrap</c> says (in front of it where it says nothing), behind
    /// the text where its <c>z-index</c> is below nought.
    /// </summary>
    private static DrawingPlacement Placement(DocxElement member, IReadOnlyDictionary<string, string> style, DrawingObject graphic)
    {
        var (width, height) = (graphic.Transform?.Width ?? 0, graphic.Transform?.Height ?? 0);
        var hidden = style.GetValueOrDefault("visibility") == "hidden";

        if (style.GetValueOrDefault("position") != "absolute")
            return Unplaced with { Width = width, Height = height, Hidden = hidden };

        double Distance(string side, double usual) => VmlValues.Length(style.GetValueOrDefault("mso-wrap-distance-" + side), VmlValues.PixelPoints) ?? usual;

        var (x, y, _, _) = Box(member, style, VmlValues.PixelPoints);
        if (member.Local == "line")
        {
            var from = VmlValues.Pair(member.Attribute("from"), VmlValues.PixelPoints, (0, 0));
            var to = VmlValues.Pair(member.Attribute("to"), VmlValues.PixelPoints, (0, 0));
            (x, y) = (x + Math.Min(from.X, to.X), y + Math.Min(from.Y, to.Y));
        }

        var horizontal = new DrawingPosition(
            style.GetValueOrDefault("mso-position-horizontal-relative") switch
            {
                "margin" => "margin",
                "page" => "page",
                "char" => "character",
                "left-margin-area" => "leftMargin",
                "right-margin-area" => "rightMargin",
                "inner-margin-area" => "insideMargin",
                "outer-margin-area" => "outsideMargin",
                _ => "column",
            },
            style.GetValueOrDefault("mso-position-horizontal") is "left" or "center" or "right" or "inside" or "outside" ? style["mso-position-horizontal"] : null,
            x, Percent(style.GetValueOrDefault("mso-left-percent")));

        var vertical = new DrawingPosition(
            style.GetValueOrDefault("mso-position-vertical-relative") switch
            {
                "margin" => "margin",
                "page" => "page",
                "line" => "line",
                "top-margin-area" => "topMargin",
                "bottom-margin-area" => "bottomMargin",
                "inner-margin-area" => "insideMargin",
                "outer-margin-area" => "outsideMargin",
                _ => "paragraph",
            },
            style.GetValueOrDefault("mso-position-vertical") is "top" or "center" or "bottom" or "inside" or "outside" ? style["mso-position-vertical"] : null,
            y, Percent(style.GetValueOrDefault("mso-top-percent")));

        var wrap = member.Child(DocxSpaces.W10, "wrap");
        var order = long.TryParse(style.GetValueOrDefault("z-index"), out var z) ? z : 0;

        return new DrawingPlacement(
            false, width, height, default,
            (Distance("top", 0), Distance("bottom", 0), Distance("left", 9), Distance("right", 9)),
            wrap?.Attribute("type") switch
            {
                "square" => "square",
                "tight" => "tight",
                "through" => "through",
                "topAndBottom" => "topAndBottom",
                _ => "none",
            },
            wrap?.Attribute("side") switch { "left" => "left", "right" => "right", "largest" => "largest", _ => "bothSides" },
            null, order < 0, order,
            VmlValues.Switch(member.Attribute(DocxSpaces.O, "allowoverlap")) != false,
            VmlValues.Switch(member.Attribute(DocxSpaces.O, "allowincell")) != false,
            horizontal, vertical, hidden);

        // A share of what it is placed from, written in tenths of a percent; Word writes -10001 for none.
        static double? Percent(string? written) => VmlValues.Length(written, 1) is { } tenths && Math.Abs(tenths) <= 1000 ? tenths / 1000 : null;
    }

    /// <summary>A colour as DrawingML holds one: its red, green and blue, and how opaque it is where it is not wholly.</summary>
    private static DrawingColor Colour(uint argb, double opacity) =>
        new("srgbClr", (argb & 0xFFFFFF).ToString("X6", System.Globalization.CultureInfo.InvariantCulture),
            opacity < 1 ? [("alpha", Math.Clamp(opacity, 0, 1) * 100000)] : []);
}

/// <summary>
/// WordArt's text (<c>v:textpath</c>): what it says, the face it is drawn in, whether it spans its letters' ink alone or the whole height of
/// its lines (<c>trim</c>), and how lines shorter than the longest stand among them (<c>v-text-align</c>).
/// </summary>
internal sealed record VmlTextPath(string Text, string Family, bool Bold, bool Italic, bool Trim, string Align);
