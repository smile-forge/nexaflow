using System.Text;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Docx.Charts;

/// <summary>
/// Reads a chart part's <c>c:chartSpace</c> into what it says (<see cref="DocxChart"/>): its title, every plot of every kind with its series
/// and their data as cached, its axes, its legend and labels, the look of each — and the style and colours the parts beside it give.
/// Whatever is missing or does not read is read as Office reads it where it is not written; nothing here throws.
/// </summary>
internal static class ChartReading
{
    /// <summary>The plots a chart's plot area holds, by what each is written as: its kind, and whether it is written in three dimensions.</summary>
    private static readonly Dictionary<string, (string Kind, bool ThreeD)> Plots = new(StringComparer.Ordinal)
    {
        ["barChart"] = ("bar", false), ["bar3DChart"] = ("bar", true),
        ["lineChart"] = ("line", false), ["line3DChart"] = ("line", true),
        ["areaChart"] = ("area", false), ["area3DChart"] = ("area", true),
        ["pieChart"] = ("pie", false), ["pie3DChart"] = ("pie", true),
        ["doughnutChart"] = ("doughnut", false), ["ofPieChart"] = ("ofPie", false),
        ["scatterChart"] = ("scatter", false), ["bubbleChart"] = ("bubble", false),
        ["radarChart"] = ("radar", false), ["stockChart"] = ("stock", false),
        ["surfaceChart"] = ("surface", false), ["surface3DChart"] = ("surface", true),
    };

    /// <summary>
    /// What <paramref name="space"/> (<c>c:chartSpace</c>) says, with the style <paramref name="style"/> (<c>cs:chartStyle</c>) and the colours
    /// <paramref name="colors"/> (<c>cs:colorStyle</c>) of the parts beside it, read against <paramref name="theme"/>.
    /// </summary>
    public static DocxChart Of(DocxElement space, DocxElement? style, DocxElement? colors, DocxTheme theme)
    {
        var chart = space.Child(DocxSpaces.C, "chart");
        var numbered = Integer(space.Child(DocxSpaces.C, "style"));

        // Office 2010's own numbering of the built-in styles (c14:style, 101 to 148) where it is the one read.
        if (numbered is > 100) numbered -= 100;

        var blanks = chart?.Child(DocxSpaces.C, "dispBlanksAs");
        return new DocxChart(
            Title(chart?.Child(DocxSpaces.C, "title")),
            Flag(chart?.Child(DocxSpaces.C, "autoTitleDeleted"), false),
            PlotArea(chart?.Child(DocxSpaces.C, "plotArea")),
            Legend(chart?.Child(DocxSpaces.C, "legend")),
            blanks is null ? "gap" : Val(blanks) ?? "zero",
            ChartLooks.Of(space.Child(DocxSpaces.C, "spPr")),
            ChartTextLook.Of(space.Child(DocxSpaces.C, "txPr")),
            Flag(space.Child(DocxSpaces.C, "roundedCorners"), false),
            numbered,
            Flag(space.Child(DocxSpaces.C, "date1904"), false),
            ChartStyleSheet.Of(style, theme),
            ChartPalette.Of(colors, numbered));
    }

    // ── Values as written ─────────────────────────────────────────────────

    private static string? Val(DocxElement? element) => element?.Attribute("val");

    private static int? Integer(DocxElement? element) => DocxValues.Integer(Val(element));

    private static double? Number(DocxElement? element) => Finite(Val(element));

    /// <summary>A number as written, or null where it is none — or is no finite number, which nothing in a chart can be drawn at.</summary>
    public static double? Finite(string? written) => DocxValues.Number(written) is { } value && double.IsFinite(value) ? value : null;

    /// <summary>What an on/off element says: <paramref name="absent"/> where it is not written, on where it is written with no value.</summary>
    private static bool Flag(DocxElement? element, bool absent) => element is null ? absent : Val(element) is not ("0" or "false");

    /// <summary>What an on/off element says, or null where it is not written.</summary>
    private static bool? Said(DocxElement? element) => element is null ? null : Val(element) is not ("0" or "false");

    // ── Text ──────────────────────────────────────────────────────────────

    /// <summary>The words <paramref name="text"/> (<c>c:tx</c>) holds: rich text, the cached text of the cells it names, or a value written in it.</summary>
    private static ChartText? Text(DocxElement? text)
    {
        if (text is null) return null;

        if (text.Child(DocxSpaces.C, "rich") is { } rich) return Rich(rich);

        if (text.Child(DocxSpaces.C, "strRef") is { } reference)
        {
            var cached = Data(reference);
            var words = string.Join(" ", Enumerable.Range(0, cached.Count).Select(cached.Text).Where(word => word is not null));
            return new ChartText(words, null, ChartText.Usual, reference.Child(DocxSpaces.C, "f")?.Content());
        }

        return text.Child(DocxSpaces.C, "v") is { } value ? new ChartText(value.Content(), null, ChartText.Usual, null) : null;
    }

    /// <summary>Rich text (<c>c:rich</c>): its runs read together, a line to a paragraph, and the body it is set in — no insets where it writes none.</summary>
    private static ChartText Rich(DocxElement rich)
    {
        var plain = new StringBuilder();
        foreach (var paragraph in rich.Elements(DocxSpaces.A, "p"))
        {
            if (plain.Length > 0) plain.Append('\n');
            foreach (var run in paragraph.Elements())
            {
                if (run.Space != DocxSpaces.A) continue;

                if (run.Local is "r" or "fld" && run.Child(DocxSpaces.A, "t") is { } t) plain.Append(t.Content());
                else if (run.Local == "br") plain.Append('\n');
            }
        }

        return new ChartText(plain.ToString(), rich, Body(rich.Child(DocxSpaces.A, "bodyPr")), null);
    }

    /// <summary>The body a chart's text is set in: as <paramref name="body"/> says, with no insets and centred where it says nothing of them.</summary>
    private static DrawingTextBody Body(DocxElement? body)
    {
        if (body is null) return ChartText.Usual;

        var read = DrawingTextBody.Of(body);
        return read with
        {
            Left = body.Attribute("lIns") is null ? 0 : read.Left,
            Top = body.Attribute("tIns") is null ? 0 : read.Top,
            Right = body.Attribute("rIns") is null ? 0 : read.Right,
            Bottom = body.Attribute("bIns") is null ? 0 : read.Bottom,
            Anchor = body.Attribute("anchor") ?? "ctr",
            Rotation = 0,
        };
    }

    private static ChartTitle? Title(DocxElement? title)
    {
        if (title is null) return null;

        var text = Text(title.Child(DocxSpaces.C, "tx"));
        var look = ChartTextLook.Of(title.Child(DocxSpaces.C, "txPr"));
        if (text?.Rich is { } rich) look = ChartTextLook.Of(rich).Over(look);

        return new ChartTitle(text, ChartManualLayout.Of(title.Child(DocxSpaces.C, "layout")), Flag(title.Child(DocxSpaces.C, "overlay"), false),
            ChartLooks.Of(title.Child(DocxSpaces.C, "spPr")), look);
    }

    // ── Plot area ─────────────────────────────────────────────────────────

    private static ChartPlotArea PlotArea(DocxElement? area)
    {
        if (area is null) return new ChartPlotArea(null, [], [], ChartLooks.None);

        var plots = new List<ChartPlot>();
        var axes = new List<ChartAxis>();
        foreach (var element in area.Elements())
        {
            if (element.Space != DocxSpaces.C) continue;

            if (Plots.TryGetValue(element.Local, out var kind)) plots.Add(Plot(element, kind.Kind, kind.ThreeD));
            else if (element.Local is "catAx" or "valAx" or "dateAx" or "serAx") axes.Add(Axis(element));
        }

        return new ChartPlotArea(ChartManualLayout.Of(area.Child(DocxSpaces.C, "layout")), plots, axes, ChartLooks.Of(area.Child(DocxSpaces.C, "spPr")));
    }

    private static ChartPlot Plot(DocxElement plot, string kind, bool threeD)
    {
        var grouping = Val(plot.Child(DocxSpaces.C, "grouping")) ?? (kind == "bar" ? "clustered" : "standard");
        var stacked = grouping is "stacked" or "percentStacked";

        // A plot's own colour-by-point switch: a pie's on, every other kind's off, where it is not written.
        var vary = Flag(plot.Child(DocxSpaces.C, "varyColors"), kind is "pie" or "doughnut" or "ofPie");

        var ofPie = kind == "ofPie"
            ? new ChartOfPie(
                Val(plot.Child(DocxSpaces.C, "ofPieType")) ?? "pie",
                Val(plot.Child(DocxSpaces.C, "splitType")) ?? "auto",
                Number(plot.Child(DocxSpaces.C, "splitPos")),
                [.. (plot.Child(DocxSpaces.C, "custSplit")?.Elements(DocxSpaces.C, "secondPiePt") ?? []).Select(point => Integer(point) ?? -1).Where(point => point >= 0)],
                Number(plot.Child(DocxSpaces.C, "secondPieSize")) ?? 75,
                Number(plot.Child(DocxSpaces.C, "gapWidth")) ?? 100)
            : null;

        var upDown = plot.Child(DocxSpaces.C, "upDownBars") is { } bars
            ? new ChartUpDownBars(Number(bars.Child(DocxSpaces.C, "gapWidth")) ?? 150,
                ChartLooks.Of(bars.Child(DocxSpaces.C, "upBars")?.Child(DocxSpaces.C, "spPr")),
                ChartLooks.Of(bars.Child(DocxSpaces.C, "downBars")?.Child(DocxSpaces.C, "spPr")))
            : null;

        return new ChartPlot(
            kind, threeD,
            Val(plot.Child(DocxSpaces.C, "barDir")) ?? "col",
            grouping,
            vary,
            Number(plot.Child(DocxSpaces.C, "gapWidth")) ?? 150,
            Number(plot.Child(DocxSpaces.C, "overlap")) ?? (stacked ? 100 : 0),
            [.. plot.Elements(DocxSpaces.C, "ser").Select((series, at) => Series(series, at))],
            [.. plot.Elements(DocxSpaces.C, "axId").Select(Integer).Where(id => id is not null).Select(id => id!.Value)],
            plot.Child(DocxSpaces.C, "dLbls") is { } labels ? Labels(labels) : null,
            Said(plot.Child(DocxSpaces.C, "marker")),
            Number(plot.Child(DocxSpaces.C, "holeSize")) ?? 50,
            Number(plot.Child(DocxSpaces.C, "firstSliceAng")) ?? 0,
            Val(plot.Child(DocxSpaces.C, "scatterStyle")) ?? "marker",
            Val(plot.Child(DocxSpaces.C, "radarStyle")) ?? "standard",
            Number(plot.Child(DocxSpaces.C, "bubbleScale")) ?? 100,
            Flag(plot.Child(DocxSpaces.C, "showNegBubbles"), false),
            Val(plot.Child(DocxSpaces.C, "sizeRepresents")) ?? "area",
            ofPie,
            Lines(plot.Child(DocxSpaces.C, "hiLowLines")),
            Lines(plot.Child(DocxSpaces.C, "dropLines")),
            Lines(plot.Child(DocxSpaces.C, "serLines")),
            upDown,
            Flag(plot.Child(DocxSpaces.C, "wireframe"), false),
            [.. (plot.Child(DocxSpaces.C, "bandFmts")?.Elements(DocxSpaces.C, "bandFmt") ?? [])
                .Select(band => new ChartPointLook(Integer(band.Child(DocxSpaces.C, "idx")) ?? 0, ChartLooks.Of(band.Child(DocxSpaces.C, "spPr")), null, null, null))]);
    }

    /// <summary>Lines a plot draws between its series' points (<c>c:hiLowLines</c>, <c>c:dropLines</c>, <c>c:serLines</c>): their looks, or null where it draws none.</summary>
    private static ChartLooks? Lines(DocxElement? lines) => lines is null ? null : ChartLooks.Of(lines.Child(DocxSpaces.C, "spPr"));

    private static ChartSeries Series(DocxElement series, int at)
    {
        var index = Integer(series.Child(DocxSpaces.C, "idx")) ?? at;
        var points = series.Elements(DocxSpaces.C, "dPt").Select(point => new ChartPointLook(
            Integer(point.Child(DocxSpaces.C, "idx")) ?? -1,
            ChartLooks.Of(point.Child(DocxSpaces.C, "spPr")),
            point.Child(DocxSpaces.C, "marker") is { } marker ? Marker(marker) : null,
            Number(point.Child(DocxSpaces.C, "explosion")),
            Said(point.Child(DocxSpaces.C, "invertIfNegative")))).ToList();

        return new ChartSeries(
            index,
            Integer(series.Child(DocxSpaces.C, "order")) ?? index,
            Text(series.Child(DocxSpaces.C, "tx")),
            ChartLooks.Of(series.Child(DocxSpaces.C, "spPr")),
            series.Child(DocxSpaces.C, "marker") is { } own ? Marker(own) : null,
            points,
            series.Child(DocxSpaces.C, "dLbls") is { } labels ? Labels(labels) : null,
            [.. series.Elements(DocxSpaces.C, "trendline").Select(Trendline)],
            [.. series.Elements(DocxSpaces.C, "errBars").Select(ErrorBars)],
            Data(series.Child(DocxSpaces.C, "cat") ?? series.Child(DocxSpaces.C, "xVal")) is { Count: > 0 } categories ? categories : null,
            Data(series.Child(DocxSpaces.C, "val") ?? series.Child(DocxSpaces.C, "yVal")) is { Count: > 0 } values ? values : null,
            Data(series.Child(DocxSpaces.C, "bubbleSize")) is { Count: > 0 } sizes ? sizes : null,
            Said(series.Child(DocxSpaces.C, "smooth")),
            Flag(series.Child(DocxSpaces.C, "invertIfNegative"), false),
            Number(series.Child(DocxSpaces.C, "explosion")) ?? 0,
            Val(series.Child(DocxSpaces.C, "shape")));
    }

    private static ChartMarker Marker(DocxElement marker) => new(
        Val(marker.Child(DocxSpaces.C, "symbol")),
        Number(marker.Child(DocxSpaces.C, "size")),
        ChartLooks.Of(marker.Child(DocxSpaces.C, "spPr")));

    // ── Data ──────────────────────────────────────────────────────────────

    private static readonly ChartData NoData = new(0, [], [], [], [], ChartNumberFormat.General, null, false);

    /// <summary>
    /// The data <paramref name="holder"/> (<c>c:cat</c>, <c>c:val</c>, <c>c:xVal</c>, <c>c:yVal</c>, <c>c:bubbleSize</c>, <c>c:plus</c>,
    /// <c>c:minus</c>, or a reference itself) holds, as its cache has it — none where it holds nothing readable.
    /// </summary>
    private static ChartData Data(DocxElement? holder)
    {
        if (holder is null) return NoData;

        foreach (var source in holder.Elements())
        {
            if (source.Space != DocxSpaces.C) continue;

            switch (source.Local)
            {
                case "numRef":
                    return Cached(source.Child(DocxSpaces.C, "numCache"), Formula(source), numeric: true);
                case "numLit":
                    return Cached(source, null, numeric: true);
                case "strRef":
                    return Cached(source.Child(DocxSpaces.C, "strCache"), Formula(source), numeric: false);
                case "strLit":
                    return Cached(source, null, numeric: false);
                case "multiLvlStrRef":
                    return Levelled(source.Child(DocxSpaces.C, "multiLvlStrCache"), Formula(source));
                case "numCache":
                    return Cached(source, null, numeric: true);
                case "strCache":
                    return Cached(source, null, numeric: false);
            }
        }

        return NoData;
    }

    private static string? Formula(DocxElement reference) => reference.Child(DocxSpaces.C, "f")?.Content();

    /// <summary>A cache's points (<c>c:pt</c>), each at the index it names, blanks where none is written, as many as it counts.</summary>
    private static ChartData Cached(DocxElement? cache, string? formula, bool numeric)
    {
        if (cache is null) return NoData with { Formula = formula, Numeric = numeric };

        var written = cache.Elements(DocxSpaces.C, "pt").ToList();
        var count = Integer(cache.Child(DocxSpaces.C, "ptCount")) ?? 0;
        foreach (var point in written)
            if (DocxValues.Integer(point.Attribute("idx")) is { } at && at >= count) count = at + 1;

        // A count past what anything could hold is read as what is written.
        count = Math.Clamp(count, 0, written.Count + 65536);

        var numbers = new double?[count];
        var texts = new string?[count];
        var formats = new string?[count];
        var next = 0;
        foreach (var point in written)
        {
            var at = DocxValues.Integer(point.Attribute("idx")) ?? next;
            next = at + 1;
            if (at < 0 || at >= count) continue;

            var value = point.Child(DocxSpaces.C, "v")?.Content();
            texts[at] = value;
            numbers[at] = Finite(value);
            formats[at] = point.Attribute("formatCode");
        }

        var code = cache.Child(DocxSpaces.C, "formatCode")?.Content() is { Length: > 0 } format ? format : ChartNumberFormat.General;
        return new ChartData(count, numbers, texts, formats, [], code, formula, numeric);
    }

    /// <summary>Categories in several levels (<c>c:multiLvlStrCache</c>): the innermost as the points, the outer ones' labels each with the point it starts at.</summary>
    private static ChartData Levelled(DocxElement? cache, string? formula)
    {
        if (cache is null) return NoData with { Formula = formula };

        var count = Integer(cache.Child(DocxSpaces.C, "ptCount")) ?? 0;
        var levels = cache.Elements(DocxSpaces.C, "lvl").ToList();
        if (levels.Count == 0) return NoData with { Formula = formula };

        var inner = Cached(levels[0], formula, numeric: false);
        if (inner.Count < count)
            inner = inner with
            {
                Count = count,
                Numbers = [.. inner.Numbers, .. new double?[count - inner.Count]],
                Texts = [.. inner.Texts, .. new string?[count - inner.Count]],
                Formats = [.. inner.Formats, .. new string?[count - inner.Count]],
            };

        var outer = levels.Skip(1).Select(level => (IReadOnlyList<(int, string)>)[.. level.Elements(DocxSpaces.C, "pt")
            .Select(point => (DocxValues.Integer(point.Attribute("idx")) ?? 0, point.Child(DocxSpaces.C, "v")?.Content() ?? string.Empty))
            .OrderBy(point => point.Item1)]).ToList();

        return inner with { Levels = outer };
    }

    // ── Labels, trendlines, error bars ────────────────────────────────────

    private static ChartDataLabels Labels(DocxElement labels)
    {
        var points = labels.Elements(DocxSpaces.C, "dLbl").Select(label => new ChartDataLabel(
            Integer(label.Child(DocxSpaces.C, "idx")) ?? -1,
            Settings(label),
            Text(label.Child(DocxSpaces.C, "tx")),
            ChartManualLayout.Of(label.Child(DocxSpaces.C, "layout")))).ToList();

        return new ChartDataLabels(Settings(labels), points);
    }

    private static ChartLabelSettings Settings(DocxElement labels)
    {
        var format = labels.Child(DocxSpaces.C, "numFmt");
        var look = ChartTextLook.Of(labels.Child(DocxSpaces.C, "txPr"));
        if (labels.Child(DocxSpaces.C, "tx")?.Child(DocxSpaces.C, "rich") is { } rich) look = ChartTextLook.Of(rich).Over(look);

        return new ChartLabelSettings(
            Said(labels.Child(DocxSpaces.C, "delete")),
            Said(labels.Child(DocxSpaces.C, "showVal")),
            Said(labels.Child(DocxSpaces.C, "showCatName")),
            Said(labels.Child(DocxSpaces.C, "showSerName")),
            Said(labels.Child(DocxSpaces.C, "showPercent")),
            Said(labels.Child(DocxSpaces.C, "showLegendKey")),
            Said(labels.Child(DocxSpaces.C, "showBubbleSize")),
            Val(labels.Child(DocxSpaces.C, "dLblPos")),
            format?.Attribute("formatCode"),
            format is null ? null : format.Attribute("sourceLinked") is "1" or "true",
            labels.Child(DocxSpaces.C, "separator")?.Content(),
            ChartLooks.Of(labels.Child(DocxSpaces.C, "spPr")),
            look);
    }

    private static ChartTrendline Trendline(DocxElement line)
    {
        var label = line.Child(DocxSpaces.C, "trendlineLbl");
        return new ChartTrendline(
            line.Child(DocxSpaces.C, "name")?.Content(),
            Val(line.Child(DocxSpaces.C, "trendlineType")) ?? "linear",
            Math.Clamp(Integer(line.Child(DocxSpaces.C, "order")) ?? 2, 2, 6),
            Math.Max(2, Integer(line.Child(DocxSpaces.C, "period")) ?? 2),
            Number(line.Child(DocxSpaces.C, "forward")) ?? 0,
            Number(line.Child(DocxSpaces.C, "backward")) ?? 0,
            Number(line.Child(DocxSpaces.C, "intercept")),
            Flag(line.Child(DocxSpaces.C, "dispEq"), false),
            Flag(line.Child(DocxSpaces.C, "dispRSqr"), false),
            ChartLooks.Of(line.Child(DocxSpaces.C, "spPr")),
            ChartTextLook.Of(label?.Child(DocxSpaces.C, "txPr")),
            label?.Child(DocxSpaces.C, "numFmt")?.Attribute("formatCode"));
    }

    private static ChartErrorBars ErrorBars(DocxElement bars)
    {
        var plus = Data(bars.Child(DocxSpaces.C, "plus"));
        var minus = Data(bars.Child(DocxSpaces.C, "minus"));
        return new ChartErrorBars(
            Val(bars.Child(DocxSpaces.C, "errDir")) ?? "y",
            Val(bars.Child(DocxSpaces.C, "errBarType")) ?? "both",
            Val(bars.Child(DocxSpaces.C, "errValType")) ?? "fixedVal",
            Number(bars.Child(DocxSpaces.C, "val")) ?? 1,
            Flag(bars.Child(DocxSpaces.C, "noEndCap"), false),
            plus.Count > 0 ? plus : null,
            minus.Count > 0 ? minus : null,
            ChartLooks.Of(bars.Child(DocxSpaces.C, "spPr")));
    }

    // ── Axes and legend ───────────────────────────────────────────────────

    private static ChartAxis Axis(DocxElement axis)
    {
        var scaling = axis.Child(DocxSpaces.C, "scaling");
        var format = axis.Child(DocxSpaces.C, "numFmt");
        var units = axis.Child(DocxSpaces.C, "dispUnits");
        var unit = units?.Child(DocxSpaces.C, "custUnit") is { } custom ? Number(custom) : BuiltInUnit(Val(units?.Child(DocxSpaces.C, "builtInUnit")));

        var look = ChartTextLook.Of(axis.Child(DocxSpaces.C, "txPr"));
        var crossesAt = Number(axis.Child(DocxSpaces.C, "crossesAt"));

        return new ChartAxis(
            axis.Local,
            Integer(axis.Child(DocxSpaces.C, "axId")) ?? 0,
            Integer(axis.Child(DocxSpaces.C, "crossAx")) ?? 0,
            Flag(axis.Child(DocxSpaces.C, "delete"), false),
            Val(axis.Child(DocxSpaces.C, "axPos")) ?? (axis.Local == "valAx" ? "l" : "b"),
            Val(scaling?.Child(DocxSpaces.C, "orientation")) == "maxMin",
            Number(scaling?.Child(DocxSpaces.C, "min")),
            Number(scaling?.Child(DocxSpaces.C, "max")),
            Number(scaling?.Child(DocxSpaces.C, "logBase")) is { } logBase && logBase >= 2 ? logBase : null,
            Lines(axis.Child(DocxSpaces.C, "majorGridlines")),
            Lines(axis.Child(DocxSpaces.C, "minorGridlines")),
            Title(axis.Child(DocxSpaces.C, "title")),
            format?.Attribute("formatCode"),
            format is null || format.Attribute("sourceLinked") is "1" or "true",
            Val(axis.Child(DocxSpaces.C, "majorTickMark")) ?? "out",
            Val(axis.Child(DocxSpaces.C, "minorTickMark")) ?? "none",
            Val(axis.Child(DocxSpaces.C, "tickLblPos")) ?? "nextTo",
            crossesAt is not null ? "at" : Val(axis.Child(DocxSpaces.C, "crosses")) ?? "autoZero",
            crossesAt,
            Val(axis.Child(DocxSpaces.C, "crossBetween")),
            Number(axis.Child(DocxSpaces.C, "majorUnit")) is > 0 and var major ? major : null,
            Number(axis.Child(DocxSpaces.C, "minorUnit")) is > 0 and var minor ? minor : null,
            Val(axis.Child(DocxSpaces.C, "baseTimeUnit")),
            Val(axis.Child(DocxSpaces.C, "majorTimeUnit")),
            Val(axis.Child(DocxSpaces.C, "minorTimeUnit")),
            Integer(axis.Child(DocxSpaces.C, "lblOffset")) ?? 100,
            Integer(axis.Child(DocxSpaces.C, "tickLblSkip")) is > 0 and var skip ? skip : null,
            Integer(axis.Child(DocxSpaces.C, "tickMarkSkip")) is > 0 and var marks ? marks : null,
            Flag(axis.Child(DocxSpaces.C, "noMultiLvlLbl"), false),
            unit,
            units?.Child(DocxSpaces.C, "dispUnitsLbl") is { } unitLabel
                ? new ChartTitle(Text(unitLabel.Child(DocxSpaces.C, "tx")), ChartManualLayout.Of(unitLabel.Child(DocxSpaces.C, "layout")), false,
                    ChartLooks.Of(unitLabel.Child(DocxSpaces.C, "spPr")), ChartTextLook.Of(unitLabel.Child(DocxSpaces.C, "txPr")))
                : null,
            ChartLooks.Of(axis.Child(DocxSpaces.C, "spPr")),
            look);
    }

    /// <summary>What a built-in display unit divides an axis' numbers by.</summary>
    private static double? BuiltInUnit(string? unit) => unit switch
    {
        "hundreds" => 1e2,
        "thousands" => 1e3,
        "tenThousands" => 1e4,
        "hundredThousands" => 1e5,
        "millions" => 1e6,
        "tenMillions" => 1e7,
        "hundredMillions" => 1e8,
        "billions" => 1e9,
        "trillions" => 1e12,
        _ => null,
    };

    private static ChartLegend? Legend(DocxElement? legend)
    {
        if (legend is null) return null;

        var entries = legend.Elements(DocxSpaces.C, "legendEntry").Select(entry => new ChartLegendEntry(
            Integer(entry.Child(DocxSpaces.C, "idx")) ?? -1,
            Flag(entry.Child(DocxSpaces.C, "delete"), false),
            ChartTextLook.Of(entry.Child(DocxSpaces.C, "txPr")))).ToList();

        return new ChartLegend(
            Val(legend.Child(DocxSpaces.C, "legendPos")) ?? "r",
            Flag(legend.Child(DocxSpaces.C, "overlay"), false),
            ChartManualLayout.Of(legend.Child(DocxSpaces.C, "layout")),
            entries,
            ChartLooks.Of(legend.Child(DocxSpaces.C, "spPr")),
            ChartTextLook.Of(legend.Child(DocxSpaces.C, "txPr")));
    }
}
