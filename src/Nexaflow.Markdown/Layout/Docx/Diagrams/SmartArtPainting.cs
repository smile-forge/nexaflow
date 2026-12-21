using System.Globalization;
using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Diagrams;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Layout.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Diagrams;

/// <summary>
/// Paints a laid diagram, and measures its text for the laying: each shape in the order Office draws them — its geometry filled, outlined and
/// shaded as its quick style label names the theme's styles, in the colours the colour definition gives its place among the shapes taking that
/// label, under what somebody set on it themselves — and the text of the points it shows over it: each point's paragraphs set by DrawingML's own
/// text setting in the size its fitting settled, its levels below the first indented and bulleted as its algorithm says, the whole stood in
/// the shape's text box as its anchor says. Connectors are drawn as the lines they run, block arrows as the shapes they are.
/// </summary>
internal sealed class SmartArtPainting : ISmartArtTextFit
{
    private readonly SmartArtDiagram _diagram;
    private readonly DrawingCanvas _canvas;
    private readonly DrawingTextSetter _setter;
    private readonly Dictionary<string, ContentPart> _texts = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Point, double Size, double Width, double Indent, string Align), double> _heights = [];
    private readonly Dictionary<(string Point, double Size), double> _widest = [];

    public SmartArtPainting(SmartArtDiagram diagram, DrawingCanvas canvas, DocxTypesetting types, ContentPart? data)
    {
        _diagram = diagram;
        _canvas = canvas;
        _setter = new DrawingTextSetter(canvas, types);

        // The text each point holds, as the part of the data part standing for it — what the setter lays, so a caret stands in it.
        if (data is not null)
            foreach (var part in data.SelfAndDescendants())
                if (part.Node is DocxElement { Space: DocxSpaces.Dgm, Local: "pt" } point && point.Attribute("modelId") is { } id
                    && part.Children.FirstOrDefault(child => child.Node is DocxElement { Space: DocxSpaces.Dgm, Local: "t" }) is { } text)
                    _texts.TryAdd(id, text);
    }

    private ILayoutMedium Medium => _canvas.Medium;

    // ── Text ────────────────────────────────────────────────────────────────

    /// <summary>One point's text as a shape sets it: the part it is written in, its level, its size, its bullet, its indent, its alignment and the room after it.</summary>
    private sealed record Entry(SmartArtPoint Point, ContentPart Part, int Level, double Size, bool Bulleted, double Indent, string Align, double After);

    /// <summary>How the text a shape shows is set: its face, its colour, and an entry for each point with something to say.</summary>
    private (string Face, uint Color, List<Entry> Entries) Setting(SmartArtLaid laid)
    {
        var algorithm = laid.Node.Algorithm;
        var bulletsFrom = algorithm.Parameters.TryGetValue("stBulletLvl", out var level) ? SmartArtNumbers.Whole(level, 1)
                        : SmartArtNumbers.Switch(laid.Node.Variable("bulletEnabled"), false) ? 1 : int.MaxValue;
        var primary = laid.FontSize;
        var secondary = laid.Value("secFontSz") ?? Math.Round(primary * SmartArtFit.SecondaryShare);

        var style = Style(laid.Node.StyleLabel);
        var face = style.Font?.Index == "major" ? "+mj-lt" : "+mn-lt";
        var color = Picked(Colors(laid)?.TextFill, laid) ?? style.Font?.Color;
        var argb = color?.Resolve(_canvas.Scheme) ?? _canvas.Scheme("tx1") ?? 0xFF000000;

        var entries = new List<Entry>();
        foreach (var shown in laid.Node.Text)
        {
            if (!shown.Point.HasText || !_texts.TryGetValue(shown.Point.ModelId, out var part)) continue;

            var size = shown.Level == 0 ? primary : secondary;
            var bulleted = shown.Level >= bulletsFrom;
            var indent = bulleted ? (Math.Max(0, shown.Level - bulletsFrom) * size * 0.6) + Bullet(face, size).Advance : 0;
            var align = shown.Level == 0 ? algorithm.Parameter("parTxLTRAlign", "ctr") : algorithm.Parameter("shpTxLTRAlignCh", "l");
            var share = shown.Level == 0 ? algorithm.Number("lnSpAfParP", 0) : algorithm.Number("lnSpAfChP", 0);
            entries.Add(new Entry(shown.Point, part, shown.Level, size, bulleted, indent, align == "just" ? "l" : align, size * 1.2 * share / 100));
        }

        return (face, argb, entries);
    }

    /// <summary>The bullet set before a paragraph of <paramref name="size"/> points in <paramref name="face"/>, and how far it reaches.</summary>
    private (IShapedText Glyphs, double Advance) Bullet(string face, double size)
    {
        var shaped = Medium.Shape("\u2022", Face(face, false, false), DocxUnits.Dip(size), _canvas.Medium.Ink(default));
        return (shaped, (shaped.Width / DocxUnits.PerPoint) + (size * 0.3));
    }

    private LayoutFace Face(string themed, bool bold, bool italic) =>
        _canvas.Face(_canvas.Theme.Face(themed) ?? DocxTypesetting.UsualFace, bold ? 700 : 400, italic);

    /// <summary>The box a shape's text is set in, in points: its geometry's text box, less the margins its constraints give it.</summary>
    private static (double X, double Y, double Width, double Height) TextBox(SmartArtLaid laid)
    {
        var (x, y, width, height) = laid.GeometryTextBox();
        var (marginLeft, marginTop) = (laid.Value("lMarg") ?? 0, laid.Value("tMarg") ?? 0);
        var (marginRight, marginBottom) = (laid.Value("rMarg") ?? 0, laid.Value("bMarg") ?? 0);
        return (x + marginLeft, y + marginTop, Math.Max(1, width - marginLeft - marginRight), Math.Max(1, height - marginTop - marginBottom));
    }

    /// <summary>How tall an entry's paragraphs come to, in points, set <paramref name="width"/> points wide.</summary>
    private double Height(Entry entry, double width, string face, uint color)
    {
        var key = (entry.Point.ModelId, entry.Size, Math.Round(width * 4) / 4, entry.Indent, entry.Align);
        if (_heights.TryGetValue(key, out var known)) return known;

        var (_, height) = _setter.Lay(entry.Part, DocxUnits.Dip(width), 0, Body(entry), Defaults(entry, face, color));
        return _heights[key] = height / DocxUnits.PerPoint;
    }

    /// <summary>The widest word of an entry's paragraphs, in points, with its indent — what the text box must be at least as wide as.</summary>
    private double Widest(Entry entry, string face)
    {
        var key = (entry.Point.ModelId, entry.Size);
        if (_widest.TryGetValue(key, out var known)) return known + entry.Indent;

        var widest = 0.0;
        foreach (var paragraph in entry.Point.Paragraphs)
            foreach (var run in paragraph.Runs)
            {
                var size = run.Size ?? entry.Size;
                var measure = Medium.Measuring(Face(face, run.Bold == true, run.Italic == true), DocxUnits.Dip(size));
                foreach (var word in run.Text.Split([' ', '\n'], StringSplitOptions.RemoveEmptyEntries))
                    widest = Math.Max(widest, measure.Of(word).Width / DocxUnits.PerPoint);
            }

        _widest[key] = widest;
        return widest + entry.Indent;
    }

    private static DrawingTextBody Body(Entry entry) => DrawingTextBody.Usual with { Left = entry.Indent, Top = 0, Right = 0, Bottom = 0, Anchor = "t" };

    private static DrawingTextDefaults Defaults(Entry entry, string face, uint color) => new(entry.Size, color, face, false, false, entry.Align);

    public bool Fits(SmartArtLaid laid)
    {
        var (face, color, entries) = Setting(laid);
        if (entries.Count == 0) return true;

        var (_, _, width, height) = TextBox(laid);
        var tall = 0.0;
        foreach (var entry in entries)
        {
            if (Widest(entry, face) > width + 0.5) return false;
            tall += Height(entry, width, face, color) + entry.After;
        }

        return tall <= height + 0.5;
    }

    public double Needed(SmartArtLaid laid)
    {
        var (face, color, entries) = Setting(laid);
        var (_, _, width, height) = TextBox(laid);
        var tall = entries.Sum(entry => Height(entry, width, face, color) + entry.After);
        return laid.Height - height + tall;
    }

    // ── Painting ────────────────────────────────────────────────────────────

    /// <summary>Paints <paramref name="root"/> — laid in points — into <paramref name="build"/>, the diagram's box at <paramref name="box"/>.</summary>
    public void Paint(LayoutBuilder build, SmartArtLaid root, LayoutRect box)
    {
        build.Open(DocxPieceKinds.Drawing, null, box.TopLeft, LayoutStops.None);

        if (_diagram.Data is { } data && (DrawingFill.In(data.Background) is { } || data.Whole is not null))
        {
            var backdrop = new DrawingShape(null, null, null, DrawingShapeGeometry.Rectangle, DrawingFill.In(data.Background) ?? DrawingFill.In(data.Whole),
                                            DrawingLine.Of(data.Whole?.Child(DocxSpaces.A, "ln")), null, null, DrawingTextBody.Usual, null, null);
            DrawingPainter.Paint(build, backdrop, new LayoutRect(0, 0, box.Width, box.Height), _canvas);
        }

        foreach (var laid in Drawn(root))
        {
            if (laid.Draws) Shape(build, laid);
            if (laid.Shows) Text(build, laid);
        }

        build.Covers(new LayoutRect(0, 0, box.Width, box.Height));
        build.Close();
    }

    /// <summary>The shapes in the order they are drawn: each before what it holds, its children last first where it says so, each moved on as far as its shape's <c>zOrderOff</c> says.</summary>
    private static IEnumerable<SmartArtLaid> Drawn(SmartArtLaid root)
    {
        yield return root;

        IEnumerable<SmartArtLaid> children = root.Node.ChildrenTopFirst ? Enumerable.Reverse(root.Children) : root.Children;
        var ordered = children.Select((child, at) => (Child: child, Order: at + (child.Node.Shape?.ZOrderOffset ?? 0) + (at * 1e-6)))
                              .OrderBy(entry => entry.Order)
                              .Select(entry => entry.Child);

        foreach (var child in ordered)
            foreach (var drawn in Drawn(child))
                yield return drawn;
    }

    private static LayoutRect Dip(double x, double y, double width, double height) =>
        new(DocxUnits.Dip(x), DocxUnits.Dip(y), DocxUnits.Dip(Math.Max(0, width)), DocxUnits.Dip(Math.Max(0, height)));

    private void Shape(LayoutBuilder build, SmartArtLaid laid)
    {
        var own = laid.Node.Presentation?.ShapeProperties;
        var colors = Colors(laid);
        var style = Style(laid.Node.StyleLabel);
        var refs = new DrawingStyleRefs(
            style.Line is { } line ? (line.Index, Picked(colors?.Line, laid) ?? line.Color) : null,
            style.Fill is { } fill ? (fill.Index, Picked(colors?.Fill, laid) ?? fill.Color) : null,
            style.Effect is { } effect ? (effect.Index, Picked(colors?.Effect, laid) ?? effect.Color) : null,
            style.Font);

        var transform = new DrawingTransform(0, 0, 0, 0, laid.Rotation, laid.FlipH, laid.FlipV, 0, 0, 0, 0);
        var ownLine = DrawingLine.Of(own?.Child(DocxSpaces.A, "ln"));
        var effects = DrawingEffects.Of(own?.Child(DocxSpaces.A, "effectLst"));

        if (laid.Connector is { } path)
        {
            // A line through its points, in the box they span, with its arrowheads.
            var arrow = new DrawingLineEnd("triangle", "med", "med");
            var ends = new DrawingLine(null, null, null, null, null, null, null, path.ArrowAtStart ? arrow : null, path.ArrowAtEnd ? arrow : null);
            var connector = new DrawingShape(null, null, null, new DrawingShapeGeometry(null, Path(path, laid), []), DrawingNoFill.Instance,
                                             ownLine?.Over(ends) ?? ends, effects, refs, DrawingTextBody.Usual, null, null);
            DrawingPainter.Paint(build, connector, Dip(laid.X, laid.Y, laid.Width, laid.Height), _canvas);
            return;
        }

        var kind = laid.Node.Shape!;
        var geometry = own?.Child(DocxSpaces.A, "prstGeom") is not null || own?.Child(DocxSpaces.A, "custGeom") is not null
            ? DrawingShapeGeometry.Of(own)
            : new DrawingShapeGeometry(laid.Preset, null, laid.Adjusts ?? kind.Adjusts);

        var shape = new DrawingShape(transform, null, null, geometry, DrawingFill.In(own), ownLine, effects, refs, DrawingTextBody.Usual, null, null);
        DrawingPainter.Paint(build, shape, Dip(laid.X, laid.Y, laid.Width, laid.Height), _canvas);
    }

    /// <summary>A connector's way as a geometry of its own: its points, in device-independent pixels from its box's corner.</summary>
    private static DrawingGeometryDefinition Path(SmartArtConnectorPath path, SmartArtLaid laid)
    {
        static string Written(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        IReadOnlyList<string> At((double X, double Y) point) => [Written(DocxUnits.Dip(point.X - laid.X)), Written(DocxUnits.Dip(point.Y - laid.Y))];

        var commands = new List<DrawingPathCommand> { new("moveTo", At(path.Points[0])) };
        if (path.Curved && path.Points.Count == 3)
        {
            // The curve's control point, so it passes through its middle point.
            var (begin, middle, end) = (path.Points[0], path.Points[1], path.Points[2]);
            var control = ((2 * middle.X) - ((begin.X + end.X) / 2), (2 * middle.Y) - ((begin.Y + end.Y) / 2));
            commands.Add(new DrawingPathCommand("quadBezTo", [.. At(control), .. At(end)]));
        }
        else
            for (var at = 1; at < path.Points.Count; at++) commands.Add(new DrawingPathCommand("lnTo", At(path.Points[at])));

        return new DrawingGeometryDefinition([], [], null, [new DrawingPath(null, null, "none", true, commands)]);
    }

    private void Text(LayoutBuilder build, SmartArtLaid laid)
    {
        var (face, color, entries) = Setting(laid);
        if (entries.Count == 0) return;

        var (x, y, width, height) = TextBox(laid);
        var heights = entries.Select(entry => Height(entry, width, face, color)).ToList();
        var tall = heights.Sum() + entries.Sum(entry => entry.After);

        var algorithm = laid.Node.Algorithm;
        var anchor = entries.Any(entry => entry.Level > 0) && algorithm.Parameters.ContainsKey("txAnchorVertCh")
            ? algorithm.Parameter("txAnchorVertCh", "mid")
            : algorithm.Parameter("txAnchorVert", "mid");
        var top = y + anchor switch
        {
            "t" => 0,
            "b" => height - tall,
            _ => (height - tall) / 2,
        };

        var turn = Upright(laid.Rotation, algorithm.Parameter("autoTxRot", "upr"));
        var centre = new LayoutPoint(DocxUnits.Dip(laid.CentreX), DocxUnits.Dip(laid.CentreY));
        build.Open(DocxPieceKinds.Drawing, null, default, LayoutStops.None,
                   paints: turn != 0 ? new LayoutPaint([Medium.Rotation(turn, centre)]) : null);

        var ink = _canvas.Medium.Ink(new LayoutColor((byte)(color >> 24), (byte)(color >> 16), (byte)(color >> 8), (byte)color));
        for (var at = 0; at < entries.Count; at++)
        {
            var entry = entries[at];
            var (tree, _) = _setter.Lay(entry.Part, DocxUnits.Dip(width), 0, Body(entry), Defaults(entry, face, color));

            if (entry.Bulleted)
            {
                var bullet = Medium.Shape("\u2022", Face(face, false, false), DocxUnits.Dip(entry.Size), ink);
                var bulletX = x + entry.Indent - Bullet(face, entry.Size).Advance;
                build.Open(DocxPieceKinds.Words, null, new LayoutPoint(DocxUnits.Dip(bulletX), DocxUnits.Dip(top)), LayoutStops.None);
                build.Draw(new TextMark(bullet, default, ink));
                build.Close();
            }

            build.Mount(new LayoutMount(tree), new LayoutPoint(DocxUnits.Dip(x), DocxUnits.Dip(top)));
            top += heights[at] + entry.After;
        }

        build.Close();
    }

    /// <summary>How far a shape's text is turned with it (<c>autoTxRot</c>): not at all, or as the shape is but never so far it reads upside down.</summary>
    private static double Upright(double rotation, string rule)
    {
        if (rule == "none") return 0;

        var turned = ((rotation % 360) + 360) % 360;
        if (turned > 90 && turned <= 270) turned -= 180;
        else if (turned > 270) turned -= 360;
        return turned;
    }

    // ── Looks ───────────────────────────────────────────────────────────────

    /// <summary>The theme styles a label names: its quick style's, else what a quick style gives a label it does not name.</summary>
    private DrawingStyleRefs Style(string? label) =>
        _diagram.Style.Of(label) ?? new DrawingStyleRefs((2, null), (1, null), (0, null), ("minor", null));

    private SmartArtColorLabel? Colors(SmartArtLaid laid) => _diagram.Colors.Of(laid.Node.StyleLabel);

    /// <summary>
    /// The colour of <paramref name="list"/> for <paramref name="laid"/>'s place among the shapes taking its label: the list repeated, or a
    /// colour between two of it as its place falls across the list — spread over the shapes, or gone round — turning hue the way it says.
    /// </summary>
    private DrawingColor? Picked(SmartArtColorList? list, SmartArtLaid laid)
    {
        if (list is not { Colors.Count: > 0 } colors) return null;

        var (index, count) = (Math.Max(0, laid.Node.StyleIndex), Math.Max(1, laid.Node.StyleCount));
        var listed = colors.Colors;
        if (listed.Count == 1) return listed[0];

        switch (colors.Method)
        {
            case "repeat":
                return listed[index % listed.Count];

            case "cycle":
                var round = (double)index / count * listed.Count;
                return Between(listed[(int)round % listed.Count], listed[((int)round + 1) % listed.Count], round - Math.Floor(round), colors.HueDirection);

            default:
                var across = count > 1 ? (double)index / (count - 1) * (listed.Count - 1) : 0;
                var from = Math.Min((int)across, listed.Count - 1);
                return Between(listed[from], listed[Math.Min(from + 1, listed.Count - 1)], across - from, colors.HueDirection);
        }
    }

    /// <summary>The colour <paramref name="share"/> of the way from <paramref name="from"/> to <paramref name="to"/>, its hue turning <paramref name="direction"/>.</summary>
    private DrawingColor Between(DrawingColor from, DrawingColor to, double share, string direction)
    {
        if (share <= 1e-9) return from;
        if (from.Resolve(_canvas.Scheme) is not { } first || to.Resolve(_canvas.Scheme) is not { } second) return from;

        var (h1, s1, l1) = DocxColours.ToHsl(first);
        var (h2, s2, l2) = DocxColours.ToHsl(second);
        var turn = h2 - h1;
        if (direction == "ccw" && turn > 0) turn -= 1;
        else if (direction != "ccw" && turn < 0) turn += 1;

        var hue = ((h1 + (turn * share)) % 1 + 1) % 1;
        var alpha = ((first >> 24) * (1 - share)) + ((second >> 24) * share);
        var mixed = DocxColours.FromHsl(hue, s1 + ((s2 - s1) * share), l1 + ((l2 - l1) * share), (byte)Math.Round(alpha));

        var written = (mixed & 0xFFFFFF).ToString("X6", CultureInfo.InvariantCulture);
        return new DrawingColor("srgbClr", written, alpha >= 254.5 ? [] : [("alpha", alpha / 255 * 100000)]);
    }
}
