using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Docx.Charts;

/// <summary>
/// A chart as its part writes it (21.2.2.27 <c>c:chartSpace</c>): its title, its plot area with every plot and axis in it, its legend, how
/// its blank cells are drawn, the look of its whole area and the text in it — and, from the parts beside it, the style its elements lean on
/// where it says nothing of their look, and the colours its series take where they name none of their own.
/// </summary>
/// <param name="AutoTitleDeleted">Whether the title a chart of one series takes from that series is not drawn.</param>
/// <param name="BlanksAs">How a blank cell is drawn: <c>gap</c>, <c>zero</c>, or <c>span</c> — a line drawn across it.</param>
/// <param name="Style">The built-in style it names (<c>c:style</c>, 1 to 48), or null.</param>
/// <param name="Date1904">Whether its dates count from 1904 rather than 1900.</param>
internal sealed record DocxChart(ChartTitle? Title, bool AutoTitleDeleted, ChartPlotArea PlotArea, ChartLegend? Legend, string BlanksAs, ChartLooks Looks,
                                 ChartTextLook Text, bool RoundedCorners, int? Style, bool Date1904, ChartStyleSheet Sheet, ChartPalette Palette)
{
    /// <summary>Every series of every plot, in the order the plots and their series are written.</summary>
    public IEnumerable<ChartSeries> AllSeries => PlotArea.Plots.SelectMany(plot => plot.Series);
}

/// <summary>What an element's shape properties (<c>c:spPr</c>) say: how its inside is filled, its outline drawn, and its effects.</summary>
internal sealed record ChartLooks(DrawingFill? Fill, DrawingLine? Line, DrawingEffects? Effects)
{
    public static ChartLooks None { get; } = new(null, null, null);

    /// <summary>The looks <paramref name="properties"/> (<c>c:spPr</c>) writes — none where it is not written.</summary>
    public static ChartLooks Of(DocxElement? properties) => properties is null
        ? None
        : new ChartLooks(DrawingFill.In(properties), DrawingLine.Of(properties.Child(DocxSpaces.A, "ln")), DrawingEffects.Of(properties.Child(DocxSpaces.A, "effectLst")));

    /// <summary>These looks over <paramref name="under"/>: what these say, and what they leave unsaid as <paramref name="under"/> says it.</summary>
    public ChartLooks Over(ChartLooks? under) => under is null ? this : new(Fill ?? under.Fill, Line?.Over(under.Line) ?? under.Line, Effects ?? under.Effects);
}

/// <summary>
/// How a chart element's text is set where its own runs say nothing (<c>c:txPr</c>, or a <c>c:rich</c>'s own properties): its size in
/// points, whether bold or italic, its fill, its face, and how it is turned — each null where nothing is said.
/// </summary>
/// <param name="Rotation">How far the text is turned, clockwise in degrees, or null for as the chart turns it.</param>
/// <param name="Vertical">Which way the text runs (<c>horz</c>, <c>vert</c>, <c>vert270</c>, <c>wordArtVert</c>), or null.</param>
internal sealed record ChartTextLook(double? Size, bool? Bold, bool? Italic, DrawingFill? Fill, string? Face, double? Rotation, string? Vertical)
{
    public static ChartTextLook None { get; } = new(null, null, null, null, null, null, null);

    /// <summary>What <paramref name="body"/> — <c>c:txPr</c> or <c>c:rich</c> — says its text is set in, by its body and its first paragraph's run defaults.</summary>
    public static ChartTextLook Of(DocxElement? body)
    {
        if (body is null) return None;

        var properties = body.Child(DocxSpaces.A, "bodyPr");
        var run = body.Child(DocxSpaces.A, "p")?.Child(DocxSpaces.A, "pPr")?.Child(DocxSpaces.A, "defRPr");

        // A turn Office writes beyond a quarter either way (-60000000) says the chart turns the text as it sees fit.
        var turn = ChartReading.Finite(properties?.Attribute("rot")) / 60000;
        if (turn is { } degrees && Math.Abs(degrees) > 90) turn = null;

        return new ChartTextLook(
            ChartReading.Finite(run?.Attribute("sz")) is > 0 and var size ? size / 100 : null,
            Switch(run?.Attribute("b")), Switch(run?.Attribute("i")),
            DrawingFill.In(run),
            run?.Child(DocxSpaces.A, "latin")?.Attribute("typeface") is { Length: > 0 } face ? face : null,
            turn,
            properties?.Attribute("vert"));

        static bool? Switch(string? written) => written switch
        {
            "1" or "true" => true,
            "0" or "false" => false,
            _ => null,
        };
    }

    /// <summary>This look over <paramref name="under"/>.</summary>
    public ChartTextLook Over(ChartTextLook? under) => under is null ? this : new(
        Size ?? under.Size, Bold ?? under.Bold, Italic ?? under.Italic, Fill ?? under.Fill, Face ?? under.Face, Rotation ?? under.Rotation,
        Vertical ?? under.Vertical);
}

/// <summary>
/// What a chart element says in words: its text as plain characters — the cached text of the cells it names, or a rich text's runs read
/// together — and, where it is rich text (<c>c:rich</c>), the element holding it, set as DrawingML sets text, with the body it is set in.
/// </summary>
/// <param name="Formula">The cells it is taken from (<c>c:f</c>), or null.</param>
internal sealed record ChartText(string Plain, DocxElement? Rich, DrawingTextBody Body, string? Formula)
{
    /// <summary>The body a chart's text is set in where it says nothing: no insets, centred, unwrapped.</summary>
    public static DrawingTextBody Usual { get; } = DrawingTextBody.Usual with { Left = 0, Top = 0, Right = 0, Bottom = 0, Anchor = "ctr" };
}

/// <summary>
/// Where an element is placed by hand (21.2.2.95 <c>c:manualLayout</c>), as fractions of the chart: each of its left and top either where
/// it stands (<c>edge</c>) or how far it is moved from where the chart would put it (<c>factor</c>), and its width and height either the
/// size it is (<c>factor</c>) or where its right and bottom stand (<c>edge</c>).
/// </summary>
/// <param name="Target">For a plot area, whether the box is its inside, where the data is drawn (<c>inner</c>), or its outside with the axes' labels (<c>outer</c>).</param>
internal sealed record ChartManualLayout(string Target, string XMode, string YMode, string WMode, string HMode, double? X, double? Y, double? W, double? H)
{
    /// <summary>The placing <paramref name="layout"/> (<c>c:layout</c>) writes, or null where it places nothing by hand.</summary>
    public static ChartManualLayout? Of(DocxElement? layout)
    {
        if (layout?.Child(DocxSpaces.C, "manualLayout") is not { } manual) return null;

        string Mode(string name, string usual) => manual.Child(DocxSpaces.C, name)?.Attribute("val") ?? usual;
        double? Fraction(string name) => ChartReading.Finite(manual.Child(DocxSpaces.C, name)?.Attribute("val"));

        return new ChartManualLayout(
            Mode("layoutTarget", "outer"), Mode("xMode", "factor"), Mode("yMode", "factor"), Mode("wMode", "factor"), Mode("hMode", "factor"),
            Fraction("x"), Fraction("y"), Fraction("w"), Fraction("h"));
    }

    /// <summary>
    /// Where a box the chart would put at <paramref name="x"/>, <paramref name="y"/> sized <paramref name="width"/> by <paramref name="height"/>
    /// stands as this says, in a chart <paramref name="chartWidth"/> by <paramref name="chartHeight"/>.
    /// </summary>
    public (double X, double Y, double Width, double Height) Placed(double x, double y, double width, double height, double chartWidth, double chartHeight)
    {
        var left = X is { } across ? (XMode == "edge" ? across * chartWidth : x + (across * chartWidth)) : x;
        var top = Y is { } down ? (YMode == "edge" ? down * chartHeight : y + (down * chartHeight)) : y;
        var wide = W is { } w ? (WMode == "edge" ? (w * chartWidth) - left : w * chartWidth) : width;
        var tall = H is { } h ? (HMode == "edge" ? (h * chartHeight) - top : h * chartHeight) : height;

        return (left, top, Math.Max(0, wide), Math.Max(0, tall));
    }
}

/// <summary>
/// The values a series takes from its cells (21.2.2.98 <c>c:numRef</c>, 21.2.2.200 <c>c:strRef</c>, their literal forms, and
/// <c>c:multiLvlStrRef</c>), as their cache holds them: how many points there are, each point's number and text — null for a blank — the
/// format its numbers are written in, and, for categories in several levels, the outer levels' labels with the point each starts at.
/// </summary>
/// <param name="Numeric">Whether the values are numbers (<c>c:numRef</c>, <c>c:numLit</c>) rather than text.</param>
/// <param name="Levels">The outer levels of categories written in several, innermost first: each label with the point it starts at.</param>
internal sealed record ChartData(int Count, IReadOnlyList<double?> Numbers, IReadOnlyList<string?> Texts, IReadOnlyList<string?> Formats,
                                 IReadOnlyList<IReadOnlyList<(int Index, string Text)>> Levels, string FormatCode, string? Formula, bool Numeric)
{
    /// <summary>The number at point <paramref name="index"/>, or null for a blank or a point past the last.</summary>
    public double? Number(int index) => index >= 0 && index < Numbers.Count ? Numbers[index] : null;

    /// <summary>The text at point <paramref name="index"/>, or null.</summary>
    public string? Text(int index) => index >= 0 && index < Texts.Count ? Texts[index] : null;

    /// <summary>The format point <paramref name="index"/>'s number is written in: its own, else the cache's.</summary>
    public string FormatOf(int index) => index >= 0 && index < Formats.Count && Formats[index] is { Length: > 0 } own ? own : FormatCode;
}

/// <summary>A marker drawn at a point (21.2.2.106 <c>c:marker</c>): its symbol, or null for the chart's own choice, its size in points, and its looks.</summary>
internal sealed record ChartMarker(string? Symbol, double? Size, ChartLooks Looks)
{
    /// <summary>This marker over <paramref name="under"/>.</summary>
    public ChartMarker Over(ChartMarker? under) => under is null ? this : new(Symbol ?? under.Symbol, Size ?? under.Size, Looks.Over(under.Looks));
}

/// <summary>How one point of a series looks other than as its series does (21.2.2.52 <c>c:dPt</c>).</summary>
/// <param name="Explosion">How far a pie's slice is pulled out, as a share of the radius, or null.</param>
internal sealed record ChartPointLook(int Index, ChartLooks Looks, ChartMarker? Marker, double? Explosion, bool? InvertIfNegative);

/// <summary>What a data label says and how it is placed (<c>c:dLbls</c>, <c>c:dLbl</c>) — each part null where nothing is said of it.</summary>
/// <param name="Position">Where it stands against its point: <c>ctr</c>, <c>inEnd</c>, <c>inBase</c>, <c>outEnd</c>, <c>t</c>, <c>b</c>, <c>l</c>, <c>r</c>, <c>bestFit</c>.</param>
/// <param name="SourceLinked">Whether its number is written in the format its cells are, rather than <paramref name="FormatCode"/>.</param>
internal sealed record ChartLabelSettings(bool? Deleted, bool? ShowValue, bool? ShowCategory, bool? ShowSeries, bool? ShowPercent, bool? ShowLegendKey,
                                          bool? ShowBubbleSize, string? Position, string? FormatCode, bool? SourceLinked, string? Separator,
                                          ChartLooks Looks, ChartTextLook TextLook)
{
    public static ChartLabelSettings None { get; } = new(null, null, null, null, null, null, null, null, null, null, null, ChartLooks.None, ChartTextLook.None);

    /// <summary>These settings over <paramref name="under"/>.</summary>
    public ChartLabelSettings Over(ChartLabelSettings? under) => under is null ? this : new(
        Deleted ?? under.Deleted, ShowValue ?? under.ShowValue, ShowCategory ?? under.ShowCategory, ShowSeries ?? under.ShowSeries,
        ShowPercent ?? under.ShowPercent, ShowLegendKey ?? under.ShowLegendKey, ShowBubbleSize ?? under.ShowBubbleSize, Position ?? under.Position,
        FormatCode ?? under.FormatCode, SourceLinked ?? under.SourceLinked, Separator ?? under.Separator, Looks.Over(under.Looks),
        TextLook.Over(under.TextLook));

    /// <summary>Whether it says anything at all.</summary>
    public bool Says => Deleted != true && (ShowValue == true || ShowCategory == true || ShowSeries == true || ShowPercent == true || ShowBubbleSize == true);
}

/// <summary>One point's own data label (<c>c:dLbl</c>): its settings, the words written for it in place of what it would say, and where it is placed by hand.</summary>
internal sealed record ChartDataLabel(int Index, ChartLabelSettings Settings, ChartText? Text, ChartManualLayout? Layout);

/// <summary>The data labels of a series or a plot (<c>c:dLbls</c>): how they are set, and each point's that is set otherwise.</summary>
internal sealed record ChartDataLabels(ChartLabelSettings Settings, IReadOnlyList<ChartDataLabel> Points);

/// <summary>A line fitted to a series' points (21.2.2.209 <c>c:trendline</c>).</summary>
/// <param name="Kind"><c>linear</c>, <c>exp</c>, <c>log</c>, <c>poly</c>, <c>power</c> or <c>movingAvg</c>.</param>
/// <param name="Order">A polynomial's order, 2 to 6.</param>
/// <param name="Period">How many points a moving average takes.</param>
/// <param name="Forward">How far past the last point it is drawn, in the units of the axis along the categories.</param>
/// <param name="Intercept">Where it is set to cross the value axis, or null for where it falls.</param>
internal sealed record ChartTrendline(string? Name, string Kind, int Order, int Period, double Forward, double Backward, double? Intercept,
                                      bool ShowEquation, bool ShowRSquared, ChartLooks Looks, ChartTextLook LabelLook, string? LabelFormat);

/// <summary>Error bars drawn at a series' points (21.2.2.55 <c>c:errBars</c>).</summary>
/// <param name="Direction"><c>x</c> or <c>y</c>.</param>
/// <param name="Type"><c>both</c>, <c>plus</c> or <c>minus</c>.</param>
/// <param name="ValueType"><c>fixedVal</c>, <c>percentage</c>, <c>stdDev</c>, <c>stdErr</c> or <c>cust</c>.</param>
internal sealed record ChartErrorBars(string Direction, string Type, string ValueType, double Value, bool NoEndCap, ChartData? Plus, ChartData? Minus, ChartLooks Looks);

/// <summary>
/// One series (21.2.2.167 <c>c:ser</c>): which it is and in what order it is drawn, what it is called, how it and each of its points look,
/// its labels, the lines fitted to it and its error bars, and its data — categories and values, or for a scatter its x and y values, and
/// for bubbles their sizes.
/// </summary>
/// <param name="Index">Which series it is (<c>c:idx</c>) — what picks its colour where it names none.</param>
/// <param name="Explosion">How far each of a pie's slices is pulled out, as a share of the radius.</param>
/// <param name="Shape">The shape of a 3-D bar (<c>box</c>, <c>cylinder</c>, <c>cone</c>, <c>pyramid</c>), or null.</param>
internal sealed record ChartSeries(int Index, int Order, ChartText? Name, ChartLooks Looks, ChartMarker? Marker, IReadOnlyList<ChartPointLook> Points,
                                   ChartDataLabels? Labels, IReadOnlyList<ChartTrendline> Trendlines, IReadOnlyList<ChartErrorBars> ErrorBars,
                                   ChartData? Categories, ChartData? Values, ChartData? Sizes, bool? Smooth, bool InvertIfNegative, double Explosion,
                                   string? Shape)
{
    /// <summary>How many points it has: as many as its values, or its categories where they are more.</summary>
    public int Count => Math.Max(Values?.Count ?? 0, Categories?.Count ?? 0);

    /// <summary>How point <paramref name="index"/> looks other than as the series does, or null.</summary>
    public ChartPointLook? Point(int index)
    {
        foreach (var point in Points)
            if (point.Index == index) return point;

        return null;
    }
}

/// <summary>How a pie of a pie, or a bar of one, parts its slices (21.2.2.126 <c>c:ofPieChart</c>).</summary>
/// <param name="Type"><c>pie</c> or <c>bar</c> — what the second plot is.</param>
/// <param name="SplitType"><c>auto</c>, <c>pos</c>, <c>val</c>, <c>percent</c> or <c>cust</c>.</param>
/// <param name="SplitPosition">How many of the last points, or the value or share below which a point, goes to the second plot.</param>
/// <param name="Custom">The points that go to the second plot, for a split of its own.</param>
/// <param name="SecondSize">How big the second plot is against the first, as a share.</param>
internal sealed record ChartOfPie(string Type, string SplitType, double? SplitPosition, IReadOnlyList<int> Custom, double SecondSize, double GapWidth);

/// <summary>The bars drawn between a line chart's first and last series at each category (21.2.2.218 <c>c:upDownBars</c>).</summary>
internal sealed record ChartUpDownBars(double GapWidth, ChartLooks Up, ChartLooks Down);

/// <summary>
/// One plot of a chart (a chart group: <c>c:barChart</c>, <c>c:lineChart</c>, <c>c:pieChart</c>…) — its kind, whether it is written in
/// three dimensions, how its series are grouped and spaced, its series, the axes it is drawn against, its labels, and what its kind
/// alone says.
/// </summary>
/// <param name="Kind"><c>bar</c>, <c>line</c>, <c>area</c>, <c>pie</c>, <c>doughnut</c>, <c>ofPie</c>, <c>scatter</c>, <c>bubble</c>, <c>radar</c>, <c>stock</c> or <c>surface</c>.</param>
/// <param name="Direction">For bars, <c>col</c> for columns standing up or <c>bar</c> for bars lying along.</param>
/// <param name="Grouping"><c>clustered</c>, <c>stacked</c>, <c>percentStacked</c> or <c>standard</c>.</param>
/// <param name="GapWidth">How wide the gap between categories' bars is, as a share of a bar's width.</param>
/// <param name="Overlap">How far a category's bars overlap, as a share of a bar's width — less than none for space between them.</param>
/// <param name="ShowMarkers">For lines, whether points take markers where their series names none (<c>c:marker</c>), or null.</param>
/// <param name="HoleSize">For a doughnut, how wide its hole is, as a share of it.</param>
/// <param name="FirstSliceAngle">Where a pie's first slice starts, clockwise from the top, in degrees.</param>
/// <param name="ScatterStyle"><c>lineMarker</c>, <c>line</c>, <c>marker</c>, <c>smooth</c>, <c>smoothMarker</c> or <c>none</c>.</param>
/// <param name="RadarStyle"><c>standard</c>, <c>marker</c> or <c>filled</c>.</param>
/// <param name="BubbleScale">How big the biggest bubble is against the chart's own size for it, as a share.</param>
/// <param name="SizeRepresents"><c>area</c> or <c>w</c> — whether a bubble's size is its area or its width.</param>
/// <param name="Bands">For a surface, how each band of values looks other than as its colour says.</param>
internal sealed record ChartPlot(string Kind, bool ThreeD, string Direction, string Grouping, bool VaryColors, double GapWidth, double Overlap,
                                 IReadOnlyList<ChartSeries> Series, IReadOnlyList<int> AxisIds, ChartDataLabels? Labels, bool? ShowMarkers,
                                 double HoleSize, double FirstSliceAngle, string ScatterStyle, string RadarStyle, double BubbleScale,
                                 bool ShowNegativeBubbles, string SizeRepresents, ChartOfPie? OfPie, ChartLooks? HighLowLines, ChartLooks? DropLines,
                                 ChartLooks? SeriesLines, ChartUpDownBars? UpDownBars, bool Wireframe, IReadOnlyList<ChartPointLook> Bands)
{
    /// <summary>Whether its series are stacked one on another, as sums or as shares.</summary>
    public bool Stacked => Grouping is "stacked" or "percentStacked";

    /// <summary>Whether its series are stacked as shares of their category's whole.</summary>
    public bool Percent => Grouping == "percentStacked";

    /// <summary>Whether it is drawn round a centre rather than against a pair of axes.</summary>
    public bool Round => Kind is "pie" or "doughnut" or "ofPie";

    /// <summary>Whether both its axes are of values — a scatter's or bubbles'.</summary>
    public bool Paired => Kind is "scatter" or "bubble";

    /// <summary>Its series in the order they are drawn (<c>c:order</c>).</summary>
    public IEnumerable<ChartSeries> Ordered => Series.OrderBy(series => series.Order);
}

/// <summary>
/// An axis (21.2.2.25 <c>c:catAx</c>, 21.2.2.226 <c>c:valAx</c>, 21.2.2.39 <c>c:dateAx</c>, 21.2.2.175 <c>c:serAx</c>): which it is and
/// which it crosses, how it is scaled, whether it is drawn, where it stands, its gridlines and title, how its numbers are written, its
/// tick marks and labels, where it crosses the other, its units, and its looks.
/// </summary>
/// <param name="Kind"><c>catAx</c>, <c>valAx</c>, <c>dateAx</c> or <c>serAx</c>.</param>
/// <param name="Position">Where it stands against the plot: <c>l</c>, <c>r</c>, <c>t</c> or <c>b</c>.</param>
/// <param name="Reversed">Whether it runs from its greatest to its least (<c>maxMin</c>).</param>
/// <param name="MajorTick">How its major tick marks are drawn: <c>out</c>, <c>in</c>, <c>cross</c> or <c>none</c>.</param>
/// <param name="LabelPosition">Where its labels stand: <c>nextTo</c>, <c>low</c>, <c>high</c> or <c>none</c>.</param>
/// <param name="Crosses">Where it crosses the other: <c>autoZero</c>, <c>min</c> or <c>max</c> — or at <paramref name="CrossesAt"/>.</param>
/// <param name="CrossBetween">For a value axis, whether the other axis' categories stand between its ticks (<c>between</c>) or on them (<c>midCat</c>), or null.</param>
/// <param name="LabelOffset">How far its labels stand from it, as a share of the usual (100).</param>
/// <param name="DisplayUnit">What its numbers are shown in: the number they are divided by, or null for as they are.</param>
/// <param name="BaseTimeUnit">For dates, the time a category stands for: <c>days</c>, <c>months</c> or <c>years</c>.</param>
internal sealed record ChartAxis(string Kind, int Id, int CrossId, bool Deleted, string Position, bool Reversed, double? Min, double? Max, double? LogBase,
                                 ChartLooks? MajorGridlines, ChartLooks? MinorGridlines, ChartTitle? Title, string? FormatCode, bool SourceLinked,
                                 string MajorTick, string MinorTick, string LabelPosition, string Crosses, double? CrossesAt, string? CrossBetween,
                                 double? MajorUnit, double? MinorUnit, string? BaseTimeUnit, string? MajorTimeUnit, string? MinorTimeUnit, int LabelOffset,
                                 int? LabelSkip, int? MarkSkip, bool NoMultiLevelLabels, double? DisplayUnit, ChartTitle? DisplayUnitLabel,
                                 ChartLooks Looks, ChartTextLook TextLook)
{
    /// <summary>Whether it is of values, not categories.</summary>
    public bool OfValues => Kind == "valAx";

    /// <summary>Whether it stands up and down, at the plot's left or right.</summary>
    public bool Upright => Position is "l" or "r";
}

/// <summary>An entry of a legend set otherwise than the legend is (21.2.2.94 <c>c:legendEntry</c>): taken out, or its text set its own way.</summary>
internal sealed record ChartLegendEntry(int Index, bool Deleted, ChartTextLook TextLook);

/// <summary>A chart's legend (21.2.2.93 <c>c:legend</c>): where it stands, whether the plot is drawn under it, how it is placed by hand, its entries set otherwise, and its looks.</summary>
/// <param name="Position"><c>r</c>, <c>l</c>, <c>t</c>, <c>b</c> or <c>tr</c>.</param>
internal sealed record ChartLegend(string Position, bool Overlay, ChartManualLayout? Layout, IReadOnlyList<ChartLegendEntry> Entries, ChartLooks Looks, ChartTextLook TextLook)
{
    /// <summary>What entry <paramref name="index"/> is set as otherwise, or null.</summary>
    public ChartLegendEntry? Entry(int index)
    {
        foreach (var entry in Entries)
            if (entry.Index == index) return entry;

        return null;
    }
}

/// <summary>A title (21.2.2.210 <c>c:title</c>): its words, or null for the chart's own; how it is placed; whether it stands over the plot; and its looks.</summary>
internal sealed record ChartTitle(ChartText? Text, ChartManualLayout? Layout, bool Overlay, ChartLooks Looks, ChartTextLook TextLook);

/// <summary>
/// The area a chart's plots are drawn in (21.2.2.145 <c>c:plotArea</c>): how it is placed by hand, its plots in the order written, its
/// axes, and its looks.
/// </summary>
internal sealed record ChartPlotArea(ChartManualLayout? Layout, IReadOnlyList<ChartPlot> Plots, IReadOnlyList<ChartAxis> Axes, ChartLooks Looks)
{
    /// <summary>The axis whose id is <paramref name="id"/>, or null.</summary>
    public ChartAxis? Axis(int id)
    {
        foreach (var axis in Axes)
            if (axis.Id == id) return axis;

        return null;
    }
}
