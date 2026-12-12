using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Docx.Charts;
using Nexaflow.Markdown.Docx.Drawing;
using Nexaflow.Markdown.Pipeline;
using Nexaflow.Tests.Fixtures;

namespace Nexaflow.Tests.Markdown.Docx.Charts;

/// <summary>
/// A chart part read into what it says (<see cref="DocxCharts"/>): every plot of every kind with its series, their categories and values as
/// cached, its axes, its legend, its labels, trendlines and error bars, the style and colours of the parts beside it — the document still
/// printing as exactly what was written, and a chart that does not read never stopping the reading.
/// </summary>
[TestClass]
[CoversNode("docx-charts")]
public class DocxChartsTests
{
    private const string ChartSpace = "xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"";

    /// <summary>A package holding a document with one chart drawn in it, its chart part <paramref name="chart"/>, and any parts beside it.</summary>
    internal static string Package(string chart, string? chartRelationships = null, params (string Name, string Text)[] beside)
    {
        var text = new System.Text.StringBuilder();
        text.Append(DocxPackageText.Header("/_rels/.rels", DocxPartBytes.Utf8, first: true))
            .Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
        text.Append(DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: false))
            .Append("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><w:body>")
            .Append("<w:p><w:r><w:drawing><wp:inline><wp:extent cx=\"5486400\" cy=\"3200400\"/><wp:docPr id=\"1\" name=\"Chart 1\"/><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart r:id=\"rId9\"/></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>")
            .Append("<w:sectPr/></w:body></w:document>");
        text.Append(DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: false))
            .Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId9\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart\" Target=\"charts/chart1.xml\"/></Relationships>");
        text.Append(DocxPackageText.Header("/word/charts/chart1.xml", DocxPartBytes.Utf8, first: false)).Append(chart);

        if (chartRelationships is not null)
            text.Append(DocxPackageText.Header("/word/charts/_rels/chart1.xml.rels", DocxPartBytes.Utf8, first: false)).Append(chartRelationships);

        foreach (var (name, part) in beside) text.Append(DocxPackageText.Header(name, DocxPartBytes.Utf8, first: false)).Append(part);

        return text.ToString();
    }

    /// <summary>A chart part: <paramref name="chart"/> inside <c>c:chartSpace</c>'s <c>c:chart</c>.</summary>
    internal static string Chart(string chart, string around = "") => $"<c:chartSpace {ChartSpace}>{around}<c:chart>{chart}</c:chart></c:chartSpace>";

    /// <summary><paramref name="text"/> read through the document's stages up to and with the charts'.</summary>
    private static ContentNode Read(string text)
    {
        ContentNode tree = DocxParser.Parse(text);
        IAstStage[] stages = [DocxNaming.Instance, DocxReadPackage.Instance, DocxFormatting.Instance, new DocxDrawings(null), DocxCharts.Instance];
        foreach (var stage in stages) tree = stage.Run(tree);
        return tree;
    }

    private static DocxChart ChartOf(string text) => Read(text).SelfAndDescendants().OfType<DocxChartSpace>().Single().Chart;

    private static string Strings(params string[] items) =>
        $"<c:strRef><c:f>Sheet1!$A$2</c:f><c:strCache><c:ptCount val=\"{items.Length}\"/>{string.Concat(items.Select((item, at) => $"<c:pt idx=\"{at}\"><c:v>{item}</c:v></c:pt>"))}</c:strCache></c:strRef>";

    private static string Numbers(string format, params double[] items) =>
        $"<c:numRef><c:f>Sheet1!$B$2</c:f><c:numCache><c:formatCode>{format}</c:formatCode><c:ptCount val=\"{items.Length}\"/>{string.Concat(items.Select((item, at) => $"<c:pt idx=\"{at}\"><c:v>{item.ToString(System.Globalization.CultureInfo.InvariantCulture)}</c:v></c:pt>"))}</c:numCache></c:numRef>";

    private static string Series(int index, string name, double[] values, string extra = "") =>
        $"<c:ser><c:idx val=\"{index}\"/><c:order val=\"{index}\"/><c:tx>{Strings(name)}</c:tx>{extra}<c:cat>{Strings("North", "South", "East")}</c:cat><c:val>{Numbers("#,##0.0", values)}</c:val></c:ser>";

    private static readonly string Columns = Chart(
        "<c:title><c:tx><c:rich><a:bodyPr rot=\"0\"/><a:p><a:r><a:t>Sales</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=\"0\"/></c:title><c:autoTitleDeleted val=\"0\"/>" +
        "<c:plotArea><c:layout/><c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/><c:varyColors val=\"0\"/>" +
        Series(0, "2024", [1, 2.5, 4]) + Series(1, "2025", [3, 1, 2]) +
        "<c:gapWidth val=\"219\"/><c:overlap val=\"-27\"/><c:axId val=\"10\"/><c:axId val=\"20\"/></c:barChart>" +
        "<c:catAx><c:axId val=\"10\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"b\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"nextTo\"/><c:crossAx val=\"20\"/><c:crosses val=\"autoZero\"/></c:catAx>" +
        "<c:valAx><c:axId val=\"20\"/><c:scaling><c:logBase val=\"10\"/><c:orientation val=\"maxMin\"/><c:max val=\"100\"/><c:min val=\"1\"/></c:scaling><c:delete val=\"1\"/><c:axPos val=\"l\"/><c:majorGridlines/><c:numFmt formatCode=\"0.0%\" sourceLinked=\"0\"/><c:majorTickMark val=\"out\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"low\"/><c:crossAx val=\"10\"/><c:crossesAt val=\"2\"/><c:crossBetween val=\"between\"/><c:majorUnit val=\"5\"/></c:valAx>" +
        "</c:plotArea><c:legend><c:legendPos val=\"t\"/><c:legendEntry><c:idx val=\"1\"/><c:delete val=\"1\"/></c:legendEntry><c:overlay val=\"1\"/></c:legend><c:plotVisOnly val=\"1\"/><c:dispBlanksAs val=\"span\"/>");

    [TestMethod]
    public void ASeriesIsReadWithItsNameCategoriesAndValues()
    {
        var chart = ChartOf(Package(Columns));

        var plot = chart.PlotArea.Plots.Single();
        Assert.AreEqual("bar", plot.Kind);
        Assert.AreEqual("col", plot.Direction);
        Assert.AreEqual("clustered", plot.Grouping);
        Assert.AreEqual(219, plot.GapWidth);
        Assert.AreEqual(-27, plot.Overlap);
        CollectionAssert.AreEqual(new[] { 10, 20 }, plot.AxisIds.ToArray());

        Assert.AreEqual(2, plot.Series.Count);
        var first = plot.Series[0];
        Assert.AreEqual("2024", first.Name?.Plain);
        Assert.AreEqual("Sheet1!$A$2", first.Name?.Formula);
        CollectionAssert.AreEqual(new[] { "North", "South", "East" }, Enumerable.Range(0, 3).Select(first.Categories!.Text).ToArray());
        CollectionAssert.AreEqual(new double?[] { 1, 2.5, 4 }, Enumerable.Range(0, 3).Select(first.Values!.Number).ToArray());
        Assert.AreEqual("#,##0.0", first.Values!.FormatCode);
        Assert.IsTrue(first.Values.Numeric);
        Assert.AreEqual(1, plot.Series[1].Index);

        Assert.AreEqual("Sales", chart.Title?.Text?.Plain, "a title's rich text read as its words");
        Assert.IsNotNull(chart.Title?.Text?.Rich, "and kept for the builder to set");
        Assert.AreEqual("span", chart.BlanksAs);
    }

    [TestMethod]
    public void AxesAndTheLegendAreReadAsTheySay()
    {
        var chart = ChartOf(Package(Columns));
        var axes = chart.PlotArea.Axes;
        Assert.AreEqual(2, axes.Count);

        var categories = chart.PlotArea.Axis(10)!;
        Assert.AreEqual("catAx", categories.Kind);
        Assert.AreEqual(20, categories.CrossId);
        Assert.AreEqual("b", categories.Position);
        Assert.AreEqual("none", categories.MajorTick);
        Assert.AreEqual("autoZero", categories.Crosses);
        Assert.IsFalse(categories.Deleted);

        var values = chart.PlotArea.Axis(20)!;
        Assert.IsTrue(values.OfValues);
        Assert.IsTrue(values.Deleted);
        Assert.IsTrue(values.Reversed);
        Assert.AreEqual(10, values.LogBase);
        Assert.AreEqual(1, values.Min);
        Assert.AreEqual(100, values.Max);
        Assert.AreEqual(5, values.MajorUnit);
        Assert.AreEqual("0.0%", values.FormatCode);
        Assert.IsFalse(values.SourceLinked);
        Assert.AreEqual("low", values.LabelPosition);
        Assert.AreEqual("at", values.Crosses);
        Assert.AreEqual(2, values.CrossesAt);
        Assert.AreEqual("between", values.CrossBetween);
        Assert.IsNotNull(values.MajorGridlines);
        Assert.IsNull(values.MinorGridlines);

        var legend = chart.Legend!;
        Assert.AreEqual("t", legend.Position);
        Assert.IsTrue(legend.Overlay);
        Assert.IsTrue(legend.Entry(1)?.Deleted);
        Assert.IsNull(legend.Entry(0));
    }

    [TestMethod]
    public void EveryKindOfPlotIsRead()
    {
        (string Element, string Kind, bool ThreeD)[] kinds =
        [
            ("barChart", "bar", false), ("bar3DChart", "bar", true), ("lineChart", "line", false), ("line3DChart", "line", true),
            ("areaChart", "area", false), ("area3DChart", "area", true), ("pieChart", "pie", false), ("pie3DChart", "pie", true),
            ("doughnutChart", "doughnut", false), ("ofPieChart", "ofPie", false), ("scatterChart", "scatter", false),
            ("bubbleChart", "bubble", false), ("radarChart", "radar", false), ("stockChart", "stock", false),
            ("surfaceChart", "surface", false), ("surface3DChart", "surface", true),
        ];

        foreach (var (element, kind, threeD) in kinds)
        {
            var chart = ChartOf(Package(Chart($"<c:plotArea><c:{element}>{Series(0, "Only", [1, 2, 3])}<c:axId val=\"1\"/><c:axId val=\"2\"/></c:{element}></c:plotArea>")));
            var plot = chart.PlotArea.Plots.Single();
            Assert.AreEqual(kind, plot.Kind, element);
            Assert.AreEqual(threeD, plot.ThreeD, element);
            Assert.AreEqual(1, plot.Series.Count, element);
            Assert.AreEqual(kind is "pie" or "doughnut" or "ofPie", plot.VaryColors, $"{element} colours its points by itself only where it is round");
        }
    }

    [TestMethod]
    public void WhatEachKindSaysOfItselfIsRead()
    {
        var chart = ChartOf(Package(Chart(
            "<c:plotArea>" +
            "<c:doughnutChart><c:varyColors val=\"1\"/>" + Series(0, "Ring", [1, 2, 3], "<c:explosion val=\"12\"/>") + "<c:firstSliceAng val=\"90\"/><c:holeSize val=\"60\"/></c:doughnutChart>" +
            "<c:scatterChart><c:scatterStyle val=\"smoothMarker\"/>" +
            $"<c:ser><c:idx val=\"1\"/><c:order val=\"0\"/><c:xVal>{Numbers("General", 1, 2, 3)}</c:xVal><c:yVal>{Numbers("General", 4, 5, 6)}</c:yVal><c:smooth val=\"1\"/></c:ser>" +
            "<c:axId val=\"1\"/><c:axId val=\"2\"/></c:scatterChart>" +
            "<c:bubbleChart>" +
            $"<c:ser><c:idx val=\"2\"/><c:order val=\"0\"/><c:xVal>{Numbers("General", 1)}</c:xVal><c:yVal>{Numbers("General", 2)}</c:yVal><c:bubbleSize>{Numbers("General", 9)}</c:bubbleSize></c:ser>" +
            "<c:bubbleScale val=\"50\"/><c:showNegBubbles val=\"1\"/><c:sizeRepresents val=\"w\"/><c:axId val=\"3\"/><c:axId val=\"4\"/></c:bubbleChart>" +
            "<c:radarChart><c:radarStyle val=\"filled\"/>" + Series(3, "Web", [1, 2, 3]) + "<c:axId val=\"5\"/><c:axId val=\"6\"/></c:radarChart>" +
            "<c:ofPieChart><c:ofPieType val=\"bar\"/>" + Series(4, "Split", [1, 2, 3]) + "<c:gapWidth val=\"80\"/><c:splitType val=\"cust\"/><c:custSplit><c:secondPiePt val=\"1\"/><c:secondPiePt val=\"2\"/></c:custSplit><c:secondPieSize val=\"50\"/></c:ofPieChart>" +
            "<c:lineChart><c:grouping val=\"percentStacked\"/>" + Series(5, "Line", [1, 2, 3]) +
            "<c:dropLines/><c:hiLowLines/><c:upDownBars><c:gapWidth val=\"60\"/><c:upBars/><c:downBars/></c:upDownBars><c:marker val=\"0\"/><c:axId val=\"7\"/><c:axId val=\"8\"/></c:lineChart>" +
            "</c:plotArea>")));

        var plots = chart.PlotArea.Plots;
        var doughnut = plots[0];
        Assert.AreEqual(90, doughnut.FirstSliceAngle);
        Assert.AreEqual(60, doughnut.HoleSize);
        Assert.AreEqual(12, doughnut.Series[0].Explosion);

        var scatter = plots[1];
        Assert.AreEqual("smoothMarker", scatter.ScatterStyle);
        Assert.IsTrue(scatter.Paired);
        Assert.AreEqual(true, scatter.Series[0].Smooth);
        CollectionAssert.AreEqual(new double?[] { 1, 2, 3 }, Enumerable.Range(0, 3).Select(scatter.Series[0].Categories!.Number).ToArray(), "a scatter's x values read where categories stand");

        var bubble = plots[2];
        Assert.AreEqual(50, bubble.BubbleScale);
        Assert.IsTrue(bubble.ShowNegativeBubbles);
        Assert.AreEqual("w", bubble.SizeRepresents);
        Assert.AreEqual(9, bubble.Series[0].Sizes!.Number(0));

        Assert.AreEqual("filled", plots[3].RadarStyle);

        var ofPie = plots[4].OfPie!;
        Assert.AreEqual("bar", ofPie.Type);
        Assert.AreEqual("cust", ofPie.SplitType);
        CollectionAssert.AreEqual(new[] { 1, 2 }, ofPie.Custom.ToArray());
        Assert.AreEqual(50, ofPie.SecondSize);
        Assert.AreEqual(80, ofPie.GapWidth);

        var line = plots[5];
        Assert.IsTrue(line.Percent);
        Assert.AreEqual(false, line.ShowMarkers);
        Assert.IsNotNull(line.DropLines);
        Assert.IsNotNull(line.HighLowLines);
        Assert.AreEqual(60, line.UpDownBars?.GapWidth);
    }

    [TestMethod]
    public void LabelsMarkersPointsTrendlinesAndErrorBarsAreRead()
    {
        var extra =
            "<c:spPr><a:solidFill><a:srgbClr val=\"FF0000\"/></a:solidFill></c:spPr>" +
            "<c:marker><c:symbol val=\"diamond\"/><c:size val=\"9\"/></c:marker>" +
            "<c:dPt><c:idx val=\"2\"/><c:invertIfNegative val=\"1\"/><c:spPr><a:solidFill><a:schemeClr val=\"accent6\"/></a:solidFill></c:spPr></c:dPt>" +
            "<c:dLbls><c:dLbl><c:idx val=\"1\"/><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Peak</a:t></a:r></a:p></c:rich></c:tx><c:dLblPos val=\"t\"/><c:showVal val=\"1\"/></c:dLbl>" +
            "<c:numFmt formatCode=\"0.00\" sourceLinked=\"0\"/><c:dLblPos val=\"outEnd\"/><c:showLegendKey val=\"0\"/><c:showVal val=\"1\"/><c:showCatName val=\"1\"/><c:separator>; </c:separator></c:dLbls>" +
            "<c:trendline><c:name>Fit</c:name><c:trendlineType val=\"poly\"/><c:order val=\"3\"/><c:forward val=\"1.5\"/><c:intercept val=\"0\"/><c:dispRSqr val=\"1\"/><c:dispEq val=\"0\"/></c:trendline>" +
            "<c:errBars><c:errDir val=\"y\"/><c:errBarType val=\"plus\"/><c:errValType val=\"cust\"/><c:noEndCap val=\"1\"/>" +
            $"<c:plus>{Numbers("General", 0.5, 0.25, 1)}</c:plus></c:errBars>";

        var chart = ChartOf(Package(Chart("<c:plotArea><c:lineChart>" + Series(0, "Measured", [1, 2, 3], extra) + "<c:axId val=\"1\"/><c:axId val=\"2\"/></c:lineChart></c:plotArea>")));
        var series = chart.PlotArea.Plots.Single().Series.Single();

        Assert.IsInstanceOfType<DrawingSolidFill>(series.Looks.Fill);
        Assert.AreEqual("diamond", series.Marker?.Symbol);
        Assert.AreEqual(9, series.Marker?.Size);

        var point = series.Point(2)!;
        Assert.AreEqual(true, point.InvertIfNegative);
        Assert.AreEqual("accent6", ((DrawingSolidFill)point.Looks.Fill!).Color!.Value);

        var labels = series.Labels!;
        Assert.AreEqual(true, labels.Settings.ShowValue);
        Assert.AreEqual(true, labels.Settings.ShowCategory);
        Assert.AreEqual("outEnd", labels.Settings.Position);
        Assert.AreEqual("0.00", labels.Settings.FormatCode);
        Assert.AreEqual(false, labels.Settings.SourceLinked);
        Assert.AreEqual("; ", labels.Settings.Separator);
        var own = labels.Points.Single();
        Assert.AreEqual(1, own.Index);
        Assert.AreEqual("Peak", own.Text?.Plain);
        Assert.AreEqual("t", own.Settings.Position);

        var trendline = series.Trendlines.Single();
        Assert.AreEqual("Fit", trendline.Name);
        Assert.AreEqual("poly", trendline.Kind);
        Assert.AreEqual(3, trendline.Order);
        Assert.AreEqual(1.5, trendline.Forward);
        Assert.AreEqual(0, trendline.Intercept);
        Assert.IsTrue(trendline.ShowRSquared);
        Assert.IsFalse(trendline.ShowEquation);

        var bars = series.ErrorBars.Single();
        Assert.AreEqual("plus", bars.Type);
        Assert.AreEqual("cust", bars.ValueType);
        Assert.IsTrue(bars.NoEndCap);
        Assert.AreEqual(0.25, bars.Plus!.Number(1));
        Assert.IsNull(bars.Minus);
    }

    [TestMethod]
    public void CachesAreReadPointByPoint_BlanksLeftBlank()
    {
        var chart = ChartOf(Package(Chart(
            "<c:plotArea><c:barChart><c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:tx><c:v>Literal</c:v></c:tx>" +
            "<c:cat><c:multiLvlStrRef><c:f>A</c:f><c:multiLvlStrCache><c:ptCount val=\"4\"/>" +
            "<c:lvl><c:pt idx=\"0\"><c:v>Jan</c:v></c:pt><c:pt idx=\"1\"><c:v>Feb</c:v></c:pt><c:pt idx=\"2\"><c:v>Jan</c:v></c:pt><c:pt idx=\"3\"><c:v>Feb</c:v></c:pt></c:lvl>" +
            "<c:lvl><c:pt idx=\"0\"><c:v>2024</c:v></c:pt><c:pt idx=\"2\"><c:v>2025</c:v></c:pt></c:lvl></c:multiLvlStrCache></c:multiLvlStrRef></c:cat>" +
            "<c:val><c:numLit><c:formatCode>0%</c:formatCode><c:ptCount val=\"4\"/><c:pt idx=\"0\"><c:v>0.5</c:v></c:pt><c:pt idx=\"3\" formatCode=\"0.0\"><c:v>2</c:v></c:pt></c:numLit></c:val>" +
            "</c:ser><c:axId val=\"1\"/><c:axId val=\"2\"/></c:barChart></c:plotArea>")));

        var series = chart.PlotArea.Plots.Single().Series.Single();
        Assert.AreEqual("Literal", series.Name?.Plain, "a name written as a value");

        var values = series.Values!;
        Assert.AreEqual(4, values.Count, "as many points as the cache counts");
        CollectionAssert.AreEqual(new double?[] { 0.5, null, null, 2 }, Enumerable.Range(0, 4).Select(values.Number).ToArray(), "a point not written is blank");
        Assert.AreEqual("0%", values.FormatOf(0));
        Assert.AreEqual("0.0", values.FormatOf(3), "a point's own format over the cache's");

        var categories = series.Categories!;
        CollectionAssert.AreEqual(new[] { "Jan", "Feb", "Jan", "Feb" }, Enumerable.Range(0, 4).Select(categories.Text).ToArray(), "the innermost level is the categories");
        Assert.AreEqual(1, categories.Levels.Count);
        CollectionAssert.AreEqual(new[] { (0, "2024"), (2, "2025") }, categories.Levels[0].ToArray(), "and the outer levels' labels each where it starts");
    }

    [TestMethod]
    public void TheStyleAndColoursBesideAChartAreRead()
    {
        const string Relationships = "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.microsoft.com/office/2011/relationships/chartStyle\" Target=\"style1.xml\"/>" +
            "<Relationship Id=\"rId2\" Type=\"http://schemas.microsoft.com/office/2011/relationships/chartColorStyle\" Target=\"colors1.xml\"/></Relationships>";

        const string Colors = "<cs:colorStyle xmlns:cs=\"http://schemas.microsoft.com/office/drawing/2012/chartStyle\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" meth=\"cycle\" id=\"10\">" +
            "<a:schemeClr val=\"accent2\"/><a:schemeClr val=\"accent4\"/><cs:variation/><cs:variation><a:lumMod val=\"60000\"/></cs:variation></cs:colorStyle>";

        const string Style = "<cs:chartStyle xmlns:cs=\"http://schemas.microsoft.com/office/drawing/2012/chartStyle\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" id=\"201\">" +
            "<cs:gridlineMajor><cs:lnRef idx=\"0\"/><cs:fillRef idx=\"0\"/><cs:effectRef idx=\"0\"/><cs:fontRef idx=\"minor\"><a:schemeClr val=\"tx1\"/></cs:fontRef>" +
            "<cs:spPr><a:ln w=\"25400\"><a:solidFill><a:srgbClr val=\"00FF00\"/></a:solidFill></a:ln></cs:spPr></cs:gridlineMajor>" +
            "<cs:dataPointMarkerLayout symbol=\"triangle\" size=\"8\"/></cs:chartStyle>";

        var chart = ChartOf(Package(Columns, Relationships, ("/word/charts/style1.xml", Style), ("/word/charts/colors1.xml", Colors)));

        Assert.AreEqual(2, chart.Palette.Colors.Count);
        Assert.AreEqual("accent2", chart.Palette.Color(0, 4).Value);
        Assert.AreEqual("accent4", chart.Palette.Color(1, 4).Value);
        var third = chart.Palette.Color(2, 4);
        Assert.AreEqual("accent2", third.Value, "once every colour is used, they are taken again");
        CollectionAssert.AreEqual(new[] { ("lumMod", 60000.0) }, third.Transforms.ToArray(), "with the next variation");

        Assert.IsTrue(chart.Sheet.Written);
        Assert.AreEqual(2, chart.Sheet["gridlineMajor"].Looks.Line?.Width);
        Assert.AreEqual("triangle", chart.Sheet.MarkerSymbol);
        Assert.AreEqual(8, chart.Sheet.MarkerSize);
        Assert.AreEqual(14, chart.Sheet["title"].Text.Size, "an element the style says nothing of looks as Office's own");
    }

    [TestMethod]
    public void WithoutAColourPartSeriesTakeOfficesColours_ThenTheirVariations()
    {
        var palette = ChartPalette.Of(null, null);
        Assert.AreEqual("accent1", palette.Color(0, 12).Value);
        Assert.AreEqual("accent6", palette.Color(5, 12).Value);

        var seventh = palette.Color(6, 12);
        Assert.AreEqual("accent1", seventh.Value);
        CollectionAssert.AreEqual(new[] { ("lumMod", 60000.0) }, seventh.Transforms.ToArray(), "the seventh series is the first accent darker");

        var greys = ChartPalette.Of(null, 1);
        Assert.AreEqual("tx1", greys.Color(0, 3).Value, "a chart in the first built-in style is drawn in greys");
        Assert.AreEqual("accent3", ChartPalette.Of(null, 5).Color(0, 2).Value, "and the fifth in shades of the third accent");
    }

    [TestMethod]
    public void ADocumentWithChartsPrintsAsWritten()
    {
        string[] packages = [Package(Columns), Package(Chart("<c:plotArea><c:pieChart>" + Series(0, "P", [1, 2]) + "</c:pieChart></c:plotArea>"))];
        foreach (var text in packages)
            Assert.AreEqual(text, Read(text).Print());
    }

    [TestMethod]
    public void ADrawingOfAChartCarriesWhatTheChartIsDrawnFrom()
    {
        var text = Package(Columns);
        var tree = Read(text);
        var drawing = tree.SelfAndDescendants().OfType<DocxDrawing>().Single();
        var drawn = drawing.Children.OfType<DocxChartDrawn>().Single();

        Assert.AreEqual("/word/charts/chart1.xml", drawn.Chart.Part);
        Assert.AreEqual(tree.SelfAndDescendants().OfType<DocxChartSpace>().Single().Written, drawn.Chart);

        // The same chart read again is the same; a chart whose numbers changed is not — what lays its block again.
        Assert.AreEqual(drawn.WorkedOut, Read(text).SelfAndDescendants().OfType<DocxChartDrawn>().Single().WorkedOut);
        var changed = Read(Package(Columns.Replace("<c:v>2.5</c:v>", "<c:v>3.5</c:v>", StringComparison.Ordinal)));
        Assert.AreNotEqual(drawn.WorkedOut, changed.SelfAndDescendants().OfType<DocxChartDrawn>().Single().WorkedOut);
    }

    [TestMethod]
    public void AChartThatDoesNotReadNeverStopsTheReading()
    {
        string[] charts =
        [
            string.Empty,
            "<c:chartSpace",
            $"<c:chartSpace {ChartSpace}>",
            $"<c:chartSpace {ChartSpace}><c:chart>",
            Chart(string.Empty),
            Chart("<c:plotArea/>"),
            Chart("<c:plotArea><c:barChart><c:ser></c:ser></c:barChart></c:plotArea>"),
            Chart("<c:plotArea><c:barChart><c:ser><c:val><c:numRef><c:numCache><c:ptCount val=\"2000000000\"/><c:pt idx=\"-4\"><c:v>x</c:v></c:pt><c:pt idx=\"99999999\"><c:v>1e400</c:v></c:pt></c:numCache></c:numRef></c:val></c:ser><c:axId val=\"oops\"/></c:barChart></c:plotArea>"),
            Chart("<c:plotArea><c:lineChart><c:ser><c:cat><c:multiLvlStrRef><c:multiLvlStrCache/></c:multiLvlStrRef></c:cat><c:trendline><c:order val=\"99\"/><c:period val=\"-3\"/></c:trendline></c:ser></c:lineChart><c:valAx><c:scaling><c:logBase val=\"1\"/><c:min val=\"5\"/><c:max val=\"1\"/></c:scaling></c:valAx></c:plotArea>"),
            Chart("<c:plotArea><c:pieChart><c:ser><c:val>" + Numbers("General", -1, 0, double.MaxValue) + "</c:val></c:ser><c:firstSliceAng val=\"NaN\"/></c:pieChart></c:plotArea><c:legend><c:legendPos val=\"nowhere\"/></c:legend>"),
            "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart><c:title><c:tx><c:rich><a:p><a:r><a:t>unbound prefix</a:t></a:r></a:p></c:rich></c:tx></c:title></c:chart></c:chartSpace>",
            "not markup at all < & >",
        ];

        foreach (var chart in charts)
        {
            var text = Package(chart);
            var tree = Read(text);
            Assert.AreEqual(text, tree.Print(), chart);
        }
    }
}
