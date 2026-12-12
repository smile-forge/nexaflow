using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Charts;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Layout.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Charts;

/// <summary>A line as drawn: its stroke, its ink and how wide it is, in device-independent pixels.</summary>
internal sealed record ChartPen(LayoutStroke Stroke, LayoutInk Ink, double Width);

/// <summary>How a chart's text is set: its face, its size in points and in device-independent pixels, its colour and ink, and how it is turned.</summary>
internal sealed record ChartFont(LayoutFace Face, string? Family, double Points, uint Color, LayoutInk Ink, bool Bold, bool Italic, double? Rotation, string? Vertical)
{
    /// <summary>The size in device-independent pixels.</summary>
    public double Size => DocxUnits.Dip(Points);

    /// <summary>What DrawingML text set in this font takes where its own runs say nothing, aligned as <paramref name="align"/> says.</summary>
    public DrawingTextDefaults Defaults(string align) => new(Points, Color, Family, Bold, Italic, align);
}

/// <summary>
/// Words a chart draws, set: rich text laid as DrawingML sets it (its tree), or plain lines set in one font — how wide and tall they come to,
/// and how far they are turned.
/// </summary>
internal sealed record ChartWords(LayoutTree? Tree, IReadOnlyList<string> Lines, ChartFont Font, double Width, double Height, double Rotation)
{
    /// <summary>The box the words take once turned.</summary>
    public (double Width, double Height) Turned
    {
        get
        {
            var radians = Rotation * Math.PI / 180;
            var (sin, cos) = (Math.Abs(Math.Sin(radians)), Math.Abs(Math.Cos(radians)));
            return ((Width * cos) + (Height * sin), (Width * sin) + (Height * cos));
        }
    }

    /// <summary>Whether there is nothing to draw.</summary>
    public bool Empty => Tree is null && Lines.All(line => line.Length == 0);
}

/// <summary>
/// One chart being drawn: what it says, the medium and the theme it is drawn in, and what every part of the drawing asks of them — the
/// colour a series or a point takes, the ink a fill comes to, the pen a line comes to, the font an element's text is set in, and its words
/// set and placed. Every look an element does not say is taken from the chart's style, then from Office's own.
/// </summary>
internal sealed class ChartScene
{
    private readonly ContentPart _space;
    private readonly DrawingTextSetter _setter;
    private readonly Dictionary<DocxElement, ContentPart?> _parts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(string Text, LayoutFace Face, double Size), IShapedText> _shaped = [];

    public ChartScene(DocxChart chart, ContentPart space, DrawingCanvas canvas, DocxTypesetting types, double width, double height)
    {
        Chart = chart;
        Canvas = canvas;
        Types = types;
        Width = width;
        Height = height;
        _space = space;
        _setter = new DrawingTextSetter(canvas, types);
        SeriesCount = Math.Max(1, chart.AllSeries.Count());
    }

    public DocxChart Chart { get; }

    public DrawingCanvas Canvas { get; }

    public DocxTypesetting Types { get; }

    public ILayoutMedium Medium => Canvas.Medium;

    /// <summary>How wide and tall the whole chart is, in device-independent pixels.</summary>
    public double Width { get; }

    public double Height { get; }

    /// <summary>How many series the whole chart has — what the variations of its colours are counted against.</summary>
    public int SeriesCount { get; }

    /// <summary>What the chart's style says of element <paramref name="name"/>.</summary>
    public ChartStyleEntry Style(string name) => Chart.Sheet[name];

    // ── Colours, inks and pens ────────────────────────────────────────────

    /// <summary><paramref name="color"/> as drawn, <c>phClr</c> standing for <paramref name="placeholder"/>.</summary>
    public uint? Colour(DrawingColor? color, uint? placeholder = null) => color?.Resolve(Canvas.Scheme, placeholder);

    public LayoutInk Ink(uint argb) => Types.Ink(argb);

    /// <summary>The ink <paramref name="fill"/> paints <paramref name="box"/> in, or null for none.</summary>
    public LayoutInk? Fill(DrawingFill? fill, LayoutRect box, uint? placeholder) =>
        fill is null or DrawingNoFill or DrawingGroupFill ? null : DrawingPainter.Ink(fill, box, Canvas, placeholder);

    /// <summary>The pen <paramref name="line"/> draws with, or null for a line drawn with nothing.</summary>
    public ChartPen? Pen(DrawingLine? line, uint? placeholder)
    {
        if (line?.Fill is null or DrawingNoFill) return null;
        if (DrawingPainter.Ink(line.Fill, new LayoutRect(0, 0, 1, 1), Canvas, placeholder) is not { } ink) return null;

        var width = Math.Max(DocxUnits.Dip(line.Width ?? 0.75), 0.25);

        // DrawingML's preset dashes, in widths of the line.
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
        return new ChartPen(Medium.Stroke(ink, width, dashes, new StrokeEnds(cap, cap, cap, join)), ink, width);
    }

    /// <summary><paramref name="shape"/> filled and outlined as <paramref name="looks"/> say, its fill spread over <paramref name="box"/>.</summary>
    public void Draw(LayoutBuilder into, LayoutShape shape, ChartLooks looks, LayoutRect box, uint? placeholder)
    {
        var fill = Fill(looks.Fill, box, placeholder);
        var pen = Pen(looks.Line, placeholder);
        if (fill is null && pen is null) return;

        into.Draw(new GeometryMark(shape, fill, pen?.Stroke));
    }

    /// <summary>A line from <paramref name="from"/> to <paramref name="to"/> drawn with <paramref name="pen"/>.</summary>
    public void Rule(LayoutBuilder into, LayoutPoint from, LayoutPoint to, ChartPen pen) =>
        into.Draw(new GeometryMark(Medium.Line(from, to), null, pen.Stroke));

    /// <summary>The looks element <paramref name="name"/> of the chart's style gives, under what <paramref name="own"/> says.</summary>
    public ChartLooks Looks(ChartLooks? own, string name) => (own ?? ChartLooks.None).Over(Style(name).Looks);

    /// <summary>The colour standing for the placeholder of the style's element <paramref name="name"/>'s line, <paramref name="series"/> where it is the series' own.</summary>
    public uint? LinePlaceholder(string name, uint? series = null)
    {
        var entry = Style(name);
        return entry.LineAuto ? series : Colour(entry.LineColor, series) ?? series;
    }

    /// <summary>The colour standing for the placeholder of the style's element <paramref name="name"/>'s fill.</summary>
    public uint? FillPlaceholder(string name, uint? series = null)
    {
        var entry = Style(name);
        return entry.FillAuto ? series : Colour(entry.FillColor, series) ?? series;
    }

    // ── Series ────────────────────────────────────────────────────────────

    /// <summary>The colour a series takes where it names none — or, where its plot colours each point its own, point <paramref name="point"/>'s of <paramref name="points"/>.</summary>
    public uint SeriesColour(ChartPlot plot, ChartSeries series, int point = -1, int points = 0)
    {
        var colour = plot.VaryColors && point >= 0 && (plot.Round || plot.Series.Count == 1)
            ? Chart.Palette.Color(point, Math.Max(points, point + 1))
            : Chart.Palette.Color(series.Index, SeriesCount);

        return Colour(colour) ?? 0xFF4472C4;
    }

    /// <summary>
    /// How point <paramref name="point"/> of <paramref name="series"/> is drawn as the style's element <paramref name="element"/>
    /// (<c>dataPoint</c>, <c>dataPointLine</c>): its own looks over its series' over the style's, and the colour standing for the placeholder.
    /// </summary>
    public (ChartLooks Looks, uint Colour) PointLooks(ChartPlot plot, ChartSeries series, int point, int points, string element)
    {
        var colour = SeriesColour(plot, series, point, points);
        var own = point >= 0 && series.Point(point) is { } written ? written.Looks.Over(series.Looks) : series.Looks;
        return (own.Over(Style(element).Looks), colour);
    }

    // ── Text ──────────────────────────────────────────────────────────────

    /// <summary>
    /// The font element <paramref name="name"/>'s text is set in: what <paramref name="own"/> says, over what the chart's text says — its size
    /// taken in the proportion the style sets this element against the chart's — over the style's.
    /// </summary>
    public ChartFont Font(string name, ChartTextLook? own)
    {
        var entry = Style(name);
        var chartWide = Chart.Text;
        var usual = entry.Text.Size ?? 10;
        var areaSize = Style("chartArea").Text.Size ?? 10;
        var size = own?.Size ?? (chartWide.Size is { } chartSize ? chartSize * usual / areaSize : usual);

        var look = (own ?? ChartTextLook.None).Over(chartWide);
        var face = look.Face is { Length: > 0 } written ? (written.StartsWith('+') ? Canvas.Theme.Face(written) : written) : null;
        face ??= Canvas.Theme.Face("+mn-lt") ?? DocxTypesetting.UsualFace;

        var bold = look.Bold ?? entry.Text.Bold ?? false;
        var italic = look.Italic ?? entry.Text.Italic ?? false;
        var colour = look.Fill is DrawingSolidFill { Color: { } solid } ? Colour(solid)
                   : entry.Text.Fill is DrawingSolidFill { Color: { } styled } ? Colour(styled, Colour(entry.FontColor))
                   : Colour(entry.FontColor);

        var argb = colour ?? 0xFF595959;
        return new ChartFont(Medium.Face(face, bold ? 700 : 400, italic), face, Math.Max(1, size), argb, Ink(argb), bold, italic, look.Rotation, look.Vertical);
    }

    /// <summary>One line of plain text as shaped in <paramref name="font"/>.</summary>
    public IShapedText Shaped(string text, ChartFont font)
    {
        var key = (text, font.Face, font.Size);
        if (!_shaped.TryGetValue(key, out var shaped)) _shaped[key] = shaped = Medium.Shape(text, font.Face, font.Size, font.Ink);

        return shaped;
    }

    /// <summary>How tall a line of <paramref name="font"/> is.</summary>
    public double LineHeight(ChartFont font) => Shaped(" ", font).Height;

    /// <summary>How wide <paramref name="text"/> is in <paramref name="font"/>.</summary>
    public double Advance(string text, ChartFont font) => text.Length == 0 ? 0 : Medium.Measuring(font.Face, font.Size).Of(text).Advance;

    /// <summary><paramref name="text"/> broken into lines at its line ends, and at spaces where a line is wider than <paramref name="room"/>.</summary>
    public List<string> Wrapped(string text, ChartFont font, double room)
    {
        var lines = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            if (Advance(paragraph, font) <= room || !paragraph.Contains(' '))
            {
                lines.Add(paragraph);
                continue;
            }

            var line = string.Empty;
            foreach (var word in paragraph.Split(' '))
            {
                var tried = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Advance(tried, font) > room)
                {
                    lines.Add(line);
                    line = word;
                }
                else line = tried;
            }

            lines.Add(line);
        }

        return lines;
    }

    /// <summary>Plain words set in <paramref name="font"/>, broken to fit <paramref name="room"/>, turned <paramref name="rotation"/> degrees.</summary>
    public ChartWords Plain(string text, ChartFont font, double room, double rotation = 0)
    {
        var lines = Wrapped(text, font, room);
        var width = lines.Count == 0 ? 0 : lines.Max(line => Advance(line, font));
        return new ChartWords(null, lines, font, width, lines.Count * LineHeight(font), rotation);
    }

    /// <summary>
    /// The words <paramref name="text"/> says — rich text set as DrawingML sets it, else its plain words — or <paramref name="fallback"/> where
    /// it says none, in <paramref name="font"/>, at most <paramref name="room"/> wide, turned <paramref name="rotation"/> degrees.
    /// </summary>
    public ChartWords Words(ChartText? text, string fallback, ChartFont font, double room, double rotation = 0)
    {
        room = Math.Max(room, 8);
        if (text?.Rich is { } rich && PartOf(rich) is { } part)
        {
            var body = text.Body with { Wraps = true };

            // Laid once at the room to find how wide its lines come to, then again that wide, so the words stand centred in their own width.
            var (wide, _) = _setter.Lay(part, room, 0, body with { Left = 0, Right = 0 }, font.Defaults("l"));
            var natural = Math.Min(room, Reach(wide) + DocxUnits.Dip(body.Left + body.Right) + 0.5);
            var (tree, height) = _setter.Lay(part, natural, 0, body, font.Defaults("ctr"));
            return new ChartWords(tree, [], font, natural, height, rotation);
        }

        return Plain(text?.Plain is { Length: > 0 } plain ? plain : fallback, font, room, rotation);
    }

    /// <summary>How far right the words of a laid tree reach.</summary>
    private static double Reach(LayoutTree tree)
    {
        var reach = 0.0;
        foreach (var piece in tree.Root.SelfAndDescendants())
            if (piece.Kind == DocxPieceKinds.Words && !piece.Bounds.IsEmpty) reach = Math.Max(reach, piece.Bounds.Right);

        return reach;
    }

    /// <summary>
    /// Draws <paramref name="words"/> centred on <paramref name="centre"/>, turned about it; plain lines each aligned in the words' width as
    /// <paramref name="align"/> says (<c>l</c>, <c>ctr</c>, <c>r</c>).
    /// </summary>
    public void Place(LayoutBuilder into, ChartWords words, LayoutPoint centre, string align = "ctr")
    {
        if (words.Empty) return;

        var turned = words.Rotation != 0;
        if (turned) into.Open(DocxPieceKinds.Drawing, null, default, LayoutStops.None, paints: new LayoutPaint([Medium.Rotation(words.Rotation, centre)]));

        var left = centre.X - (words.Width / 2);
        var top = centre.Y - (words.Height / 2);

        if (words.Tree is { } tree) into.Mount(new LayoutMount(tree), new LayoutPoint(left, top));
        else
        {
            var lineHeight = LineHeight(words.Font);
            for (var at = 0; at < words.Lines.Count; at++)
            {
                var line = words.Lines[at];
                if (line.Length == 0) continue;

                var shaped = Shaped(line, words.Font);
                var x = align switch
                {
                    "l" => left,
                    "r" => left + words.Width - shaped.Width,
                    _ => left + ((words.Width - shaped.Width) / 2),
                };

                into.Draw(new TextMark(shaped, new LayoutPoint(x, top + (at * lineHeight)), words.Font.Ink));
            }
        }

        if (turned) into.Close();
    }

    /// <summary>The part standing for <paramref name="element"/> in the chart part, found once — passing over the data caches no text stands in.</summary>
    private ContentPart? PartOf(DocxElement element)
    {
        if (_parts.TryGetValue(element, out var known)) return known;

        var found = Find(_space, element);
        _parts[element] = found;
        return found;

        static ContentPart? Find(ContentPart from, DocxElement wanted)
        {
            if (ReferenceEquals(from.Node, wanted)) return from;

            foreach (var child in from.Children)
            {
                if (child.Node is not DocxElement element || element.Local is "numRef" or "strRef" or "numLit" or "strLit" or "multiLvlStrRef" or "extLst") continue;
                if (Find(child, wanted) is { } found) return found;
            }

            return null;
        }
    }
}
