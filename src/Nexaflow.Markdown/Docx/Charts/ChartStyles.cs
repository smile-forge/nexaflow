using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Docx.Charts;

/// <summary>
/// What a chart's style part says one kind of its elements looks like where the chart says nothing (<c>cs:chartStyle</c>'s entries —
/// <c>cs:title</c>, <c>cs:gridlineMajor</c>, <c>cs:dataPoint</c>…): its fill and line, the colour each stands for where they name the
/// placeholder, and its text's run defaults and colour.
/// </summary>
/// <param name="LineColor">The colour standing for the line's placeholder (<c>cs:lnRef</c>), or null.</param>
/// <param name="LineAuto">Whether the line's placeholder is the series' own colour (<c>cs:styleClr val="auto"</c>).</param>
/// <param name="FillColor">The colour standing for the fill's placeholder (<c>cs:fillRef</c>), or null.</param>
/// <param name="FillAuto">Whether the fill's placeholder is the series' own colour.</param>
/// <param name="FontColor">The colour its text is set in (<c>cs:fontRef</c>), or null.</param>
internal sealed record ChartStyleEntry(DrawingColor? LineColor, bool LineAuto, DrawingColor? FillColor, bool FillAuto, DrawingColor? FontColor,
                                       ChartLooks Looks, ChartTextLook Text);

/// <summary>
/// The style a chart's elements lean on where the chart says nothing of their look (<c>cs:chartStyle</c>, the part a chart's relationship of
/// kind <c>chartStyle</c> leads to) — Office's own where the chart has none, or where its style says nothing of an element — and the
/// markers its series take where they name none.
/// </summary>
internal sealed class ChartStyleSheet
{
    /// <summary>The vocabulary a chart's style and colour parts are written in.</summary>
    public const string Space = "http://schemas.microsoft.com/office/drawing/2012/chartStyle";

    private readonly Dictionary<string, ChartStyleEntry> _entries;

    private ChartStyleSheet(Dictionary<string, ChartStyleEntry> entries, string? markerSymbol, double? markerSize)
    {
        _entries = entries;
        MarkerSymbol = markerSymbol;
        MarkerSize = markerSize;
    }

    /// <summary>The symbol a series' markers take where it names none, or null where the style names none — the chart then cycles through them.</summary>
    public string? MarkerSymbol { get; }

    /// <summary>The size in points a series' markers take where it names none, or null.</summary>
    public double? MarkerSize { get; }

    /// <summary>Whether the chart has a style part of its own.</summary>
    public bool Written => !ReferenceEquals(this, Office);

    /// <summary>What the style says element <paramref name="name"/> (<c>title</c>, <c>dataPoint</c>) looks like — Office's own where it says nothing.</summary>
    public ChartStyleEntry this[string name] =>
        _entries.TryGetValue(name, out var entry) ? entry : Office._entries.TryGetValue(name, out var usual) ? usual : Plain;

    private static readonly ChartStyleEntry Plain = new(null, false, null, false, null, ChartLooks.None, ChartTextLook.None);

    /// <summary>A line drawn with nothing.</summary>
    private static readonly DrawingLine NoLine = new(null, DrawingNoFill.Instance, null, null, null, null, null, null, null);

    /// <summary>
    /// The style <paramref name="style"/> (<c>cs:chartStyle</c>) writes, each entry's fill and line taken from <paramref name="theme"/>'s
    /// styles where it names one by number and says none of its own — Office's own where there is no part.
    /// </summary>
    public static ChartStyleSheet Of(DocxElement? style, DocxTheme theme)
    {
        if (style is null || style.Space != Space) return Office;

        var entries = new Dictionary<string, ChartStyleEntry>(StringComparer.Ordinal);
        string? symbol = null;
        double? size = null;

        foreach (var element in style.Elements())
        {
            if (element.Space != Space) continue;

            if (element.Local == "dataPointMarkerLayout")
            {
                symbol = element.Attribute("symbol");
                size = ChartReading.Finite(element.Attribute("size"));
                continue;
            }

            entries[element.Local] = Entry(element, theme);
        }

        return new ChartStyleSheet(entries, symbol, size);
    }

    private static ChartStyleEntry Entry(DocxElement element, DocxTheme theme)
    {
        var line = element.Child(Space, "lnRef");
        var fill = element.Child(Space, "fillRef");
        var font = element.Child(Space, "fontRef");
        var properties = element.Child(Space, "spPr");
        var looks = properties is null ? ChartLooks.None : new ChartLooks(DrawingFill.In(properties), DrawingLine.Of(properties.Child(DocxSpaces.A, "ln")), null);

        // An entry naming one of the theme's fills or lines by number takes it where its own properties say none.
        if (looks.Fill is null && DocxValues.Integer(fill?.Attribute("idx")) is > 0 and var fillIndex && fillIndex - 1 < theme.Fills.Count)
            looks = looks with { Fill = DrawingFill.In(Holder(theme.Fills[fillIndex - 1])) };

        if (DocxValues.Integer(line?.Attribute("idx")) is > 0 and var lineIndex && lineIndex - 1 < theme.Lines.Count)
            looks = looks with { Line = looks.Line?.Over(DrawingLine.Of(theme.Lines[lineIndex - 1])) ?? DrawingLine.Of(theme.Lines[lineIndex - 1]) };

        var run = element.Child(Space, "defRPr");
        var text = new ChartTextLook(
            ChartReading.Finite(run?.Attribute("sz")) is > 0 and var points ? points / 100 : null,
            run?.Attribute("b") is { } bold ? bold is "1" or "true" : null,
            run?.Attribute("i") is { } italic ? italic is "1" or "true" : null,
            DrawingFill.In(run), null, null, null);

        return new ChartStyleEntry(
            DrawingColor.In(line), line?.Child(Space, "styleClr")?.Attribute("val") == "auto",
            DrawingColor.In(fill), fill?.Child(Space, "styleClr")?.Attribute("val") == "auto",
            DrawingColor.In(font), looks, text);
    }

    /// <summary>A theme's style entry is itself the fill; reading one from it asks its holder, which it is to itself.</summary>
    private static DocxElement Holder(DocxElement fill) => new(Ast.ContentNode.Branch(DocxKinds.Element, [fill]), DocxSpaces.A, "fill", [], false);

    /// <summary>
    /// Office's own chart style (style 201, what Word writes beside every chart it makes): grey text in the theme's body face, faint grey
    /// gridlines and category axis, series' points filled in their colour, lines two and a quarter points wide, circular markers.
    /// </summary>
    public static ChartStyleSheet Office { get; } = new(new Dictionary<string, ChartStyleEntry>(StringComparer.Ordinal)
    {
        ["chartArea"] = Text(Tx1(), 10) with { Looks = new ChartLooks(Solid(Scheme("bg1")), Line(0.75, Tx1(15000, 85000)), null) },
        ["title"] = Text(Tx1(65000, 35000), 14, bold: false),
        ["axisTitle"] = Text(Tx1(65000, 35000), 10, bold: false),
        ["legend"] = Text(Tx1(65000, 35000), 9),
        ["dataLabel"] = Text(Tx1(75000, 25000), 9),
        ["trendlineLabel"] = Text(Tx1(65000, 35000), 9),
        ["dataTable"] = Text(Tx1(65000, 35000), 9),
        ["categoryAxis"] = Text(Tx1(65000, 35000), 9) with { Looks = new ChartLooks(DrawingNoFill.Instance, Line(0.75, Tx1(15000, 85000)), null) },
        ["seriesAxis"] = Text(Tx1(65000, 35000), 9),
        ["valueAxis"] = Text(Tx1(65000, 35000), 9) with { Looks = new ChartLooks(DrawingNoFill.Instance, NoLine, null) },
        ["plotArea"] = Plain with { Looks = new ChartLooks(DrawingNoFill.Instance, NoLine, null) },
        ["gridlineMajor"] = Lines(Tx1(15000, 85000)),
        ["gridlineMinor"] = Lines(Tx1(5000, 95000)),
        ["dropLine"] = Lines(Tx1(35000, 65000)),
        ["hiLoLine"] = Lines(Tx1(75000, 25000)),
        ["leaderLine"] = Lines(Tx1(35000, 65000)),
        ["seriesLine"] = Lines(Tx1(35000, 65000)),
        ["errorBar"] = Lines(Tx1(65000, 35000)),
        ["upBar"] = Plain with { Looks = new ChartLooks(Solid(Scheme("lt1")), Line(0.75, Tx1(65000, 35000)), null) },
        ["downBar"] = Plain with { Looks = new ChartLooks(Solid(Scheme("dk1", ("lumMod", 65000), ("lumOff", 35000))), Line(0.75, Tx1(65000, 35000)), null) },
        ["dataPoint"] = Plain with { FillAuto = true, Looks = new ChartLooks(Solid(Scheme("phClr")), null, null) },
        ["dataPoint3D"] = Plain with { FillAuto = true, Looks = new ChartLooks(Solid(Scheme("phClr")), null, null) },
        ["dataPointLine"] = Plain with { LineAuto = true, Looks = new ChartLooks(null, Line(2.25, Scheme("phClr")) with { Cap = "rnd" }, null) },
        ["dataPointMarker"] = Plain with { LineAuto = true, FillAuto = true, Looks = new ChartLooks(Solid(Scheme("phClr")), Line(0.75, Scheme("phClr")), null) },
        ["dataPointWireframe"] = Plain with { LineAuto = true, Looks = new ChartLooks(null, Line(0.75, Scheme("phClr")) with { Cap = "rnd" }, null) },
        ["trendline"] = Plain with { LineAuto = true, Looks = new ChartLooks(null, Line(1.5, Scheme("phClr")) with { Cap = "rnd", Dash = "sysDot" }, null) },
    }, "circle", 5);

    private static DrawingColor Scheme(string name, params (string, double)[] transforms) => new("schemeClr", name, transforms);

    private static DrawingColor Tx1(double lumMod = 100000, double lumOff = 0) =>
        lumMod == 100000 && lumOff == 0 ? Scheme("tx1") : Scheme("tx1", ("lumMod", lumMod), ("lumOff", lumOff));

    private static DrawingSolidFill Solid(DrawingColor color) => new(color);

    private static DrawingLine Line(double points, DrawingColor color) => new(points, Solid(color), null, null, "flat", "round", "sng", null, null);

    private static ChartStyleEntry Text(DrawingColor color, double size, bool? bold = null) =>
        Plain with { FontColor = color, Text = ChartTextLook.None with { Size = size, Bold = bold } };

    private static ChartStyleEntry Lines(DrawingColor color) => Plain with { Looks = new ChartLooks(null, Line(0.75, color), null) };
}

/// <summary>
/// The colours a chart's series take where they name none of their own (<c>cs:colorStyle</c>, the part a chart's relationship of kind
/// <c>chartColorStyle</c> leads to): its colours, and the variations taken of them one round after another once every colour is used —
/// or, for a palette of one colour, how far each series is taken toward dark or light.
/// </summary>
/// <param name="Method"><c>cycle</c> — each colour in turn, varied again each time round; <c>withinLinear</c> or <c>acrossLinear</c> — the series spread from dark to light; <c>withinDarker</c> or <c>acrossDarker</c> — from the colour to dark.</param>
internal sealed record ChartPalette(string Method, IReadOnlyList<DrawingColor> Colors, IReadOnlyList<IReadOnlyList<(string Transform, double Amount)>> Variations)
{
    /// <summary>Office's own: the theme's six accents, then each again darker, lighter, and so on.</summary>
    public static ChartPalette Office { get; } = new("cycle",
        [.. Enumerable.Range(1, 6).Select(accent => new DrawingColor("schemeClr", $"accent{accent}", []))],
        [
            [],
            [("lumMod", 60000)],
            [("lumMod", 80000), ("lumOff", 20000)],
            [("lumMod", 80000)],
            [("lumMod", 60000), ("lumOff", 40000)],
            [("lumMod", 50000)],
            [("lumMod", 70000), ("lumOff", 30000)],
            [("lumMod", 70000)],
            [("lumMod", 50000), ("lumOff", 50000)],
        ]);

    /// <summary>
    /// The palette <paramref name="colors"/> (<c>cs:colorStyle</c>) writes; where there is none, the one the chart's built-in style
    /// <paramref name="style"/> (<c>c:style</c>) gives — its second column of eight Office's own colours, its first shades of grey, the
    /// others shades of one accent each — and Office's own where it names none.
    /// </summary>
    public static ChartPalette Of(DocxElement? colors, int? style)
    {
        if (colors is not null && colors.Space == ChartStyleSheet.Space)
        {
            var listed = colors.Elements().Where(color => color.Space == DocxSpaces.A).Select(color => Holder(color)).Select(DrawingColor.In)
                               .Where(color => color is not null).Select(color => color!).ToList();

            var variations = colors.Elements(ChartStyleSheet.Space, "variation")
                                   .Select(variation => (IReadOnlyList<(string, double)>)[.. variation.Elements().Where(change => change.Space == DocxSpaces.A)
                                       .Select(change => (change.Local, DocxValues.Number(change.Attribute("val")) ?? 0))])
                                   .ToList();

            if (listed.Count > 0) return new ChartPalette(colors.Attribute("meth") ?? "cycle", listed, variations.Count > 0 ? variations : [[]]);
        }

        if (style is not { } numbered || numbered < 1 || numbered > 48) return Office;

        return ((numbered - 1) % 8) switch
        {
            0 => new ChartPalette("withinLinear", [new DrawingColor("schemeClr", "tx1", [("lumMod", 65000), ("lumOff", 35000)])], [[]]),
            1 => Office,
            var column => new ChartPalette("withinLinear", [new DrawingColor("schemeClr", $"accent{column - 1}", [])], [[]]),
        };
    }

    /// <summary>A colour element is itself what holds the colour; reading one from it asks its holder, which it is to itself.</summary>
    private static DocxElement Holder(DocxElement color) => new(Ast.ContentNode.Branch(DocxKinds.Element, [color]), DocxSpaces.A, "color", [], false);

    /// <summary>The colour of the <paramref name="index"/>th of <paramref name="count"/> series or points, with its variation applied.</summary>
    public DrawingColor Color(int index, int count)
    {
        if (Colors.Count == 0) return new DrawingColor("schemeClr", "accent1", []);

        index = Math.Max(0, index);
        count = Math.Max(count, index + 1);

        switch (Method)
        {
            case "withinLinear" or "acrossLinear" when Colors.Count == 1 || Method == "acrossLinear":
            {
                // Spread from a half darker to a half lighter, the middle series the colour itself.
                var spread = count <= 1 ? 0 : ((double)index / (count - 1)) - 0.5;
                return Varied(Colors[index % Colors.Count], Spread(spread));
            }

            case "withinDarker" or "acrossDarker":
            {
                var darker = count <= 1 ? 0 : (double)index / count * 0.5;
                return Varied(Colors[index % Colors.Count], darker == 0 ? [] : [("lumMod", (1 - darker) * 100000)]);
            }

            default:
            {
                var round = index / Colors.Count;
                IReadOnlyList<(string, double)> variation = Variations.Count == 0 ? [] : Variations[round % Variations.Count];
                return Varied(Colors[index % Colors.Count], variation);
            }
        }
    }

    private static IReadOnlyList<(string, double)> Spread(double spread) => spread switch
    {
        0 => [],
        < 0 => [("lumMod", (1 + spread) * 100000)],
        _ => [("lumMod", (1 - spread) * 100000), ("lumOff", spread * 100000)],
    };

    private static DrawingColor Varied(DrawingColor color, IReadOnlyList<(string Transform, double Amount)> variation) =>
        variation.Count == 0 ? color : color with { Transforms = [.. color.Transforms, .. variation] };
}
