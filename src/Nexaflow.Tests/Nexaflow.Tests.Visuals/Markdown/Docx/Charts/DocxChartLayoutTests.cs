using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Nexaflow.Markdown.Docx;
using Nexaflow.Markdown.Editing;
using Nexaflow.Markdown.Engine;
using Nexaflow.Markdown.Layout;
using Nexaflow.Tests.Fixtures;
using Nexaflow.Visuals.Avalonia.Text.Painting;
using Nexaflow.Visuals.Avalonia.Text.Surface;

namespace Nexaflow.Tests.Visuals.Markdown.Docx.Charts;

/// <summary>
/// A Word document's charts laid as Word draws them, through the real engine: bars as tall as their values against the axis' gridlines, a
/// pie's slices as wide as their shares from twelve o'clock round, a legend naming every series, every kind of chart drawn in its colours —
/// and a chart whose part is missing leaving its box, drawing nothing.
/// </summary>
[TestClass]
[CoversNode("docx-charts")]
public class DocxChartLayoutTests
{
    private const string Namespaces = "xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\"";

    private static readonly LayoutColor[] Accents =
    [
        new(255, 0x44, 0x72, 0xC4), new(255, 0xED, 0x7D, 0x31), new(255, 0xA5, 0xA5, 0xA5),
        new(255, 0xFF, 0xC0, 0x00), new(255, 0x5B, 0x9B, 0xD5), new(255, 0x70, 0xAD, 0x47),
    ];

    /// <summary>A package of a document drawing one chart, 5 by 3 inches, its part <paramref name="chart"/> — or no part at all.</summary>
    private static string Package(string? chart)
    {
        var text = new StringBuilder();
        text.Append(DocxPackageText.Header("/word/document.xml", DocxPartBytes.Utf8, first: true))
            .Append("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\" xmlns:wp=\"http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><w:body>")
            .Append("<w:p><w:r><w:drawing><wp:inline><wp:extent cx=\"4572000\" cy=\"2743200\"/><wp:docPr id=\"1\" name=\"Chart 1\"/><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\"><c:chart r:id=\"rId9\"/></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>")
            .Append("<w:sectPr/></w:body></w:document>");
        text.Append(DocxPackageText.Header("/word/_rels/document.xml.rels", DocxPartBytes.Utf8, first: false))
            .Append("<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId9\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart\" Target=\"charts/chart1.xml\"/></Relationships>");
        if (chart is not null) text.Append(DocxPackageText.Header("/word/charts/chart1.xml", DocxPartBytes.Utf8, first: false)).Append(chart);

        return text.ToString();
    }

    private static string Chart(string plotArea, string after = "") =>
        $"<c:chartSpace {Namespaces}><c:chart><c:autoTitleDeleted val=\"1\"/><c:plotArea>{plotArea}</c:plotArea>{after}</c:chart></c:chartSpace>";

    private static string Numbers(params double[] values) =>
        $"<c:numRef><c:f>B</c:f><c:numCache><c:formatCode>General</c:formatCode><c:ptCount val=\"{values.Length}\"/>{string.Concat(values.Select((value, at) => $"<c:pt idx=\"{at}\"><c:v>{value.ToString(CultureInfo.InvariantCulture)}</c:v></c:pt>"))}</c:numCache></c:numRef>";

    private static string Strings(params string[] values) =>
        $"<c:strRef><c:f>A</c:f><c:strCache><c:ptCount val=\"{values.Length}\"/>{string.Concat(values.Select((value, at) => $"<c:pt idx=\"{at}\"><c:v>{value}</c:v></c:pt>"))}</c:strCache></c:strRef>";

    private static string Series(int index, string name, params double[] values) =>
        $"<c:ser><c:idx val=\"{index}\"/><c:order val=\"{index}\"/><c:tx>{Strings(name)}</c:tx><c:cat>{Strings([.. values.Select((_, at) => $"Q{at + 1}")])}</c:cat><c:val>{Numbers(values)}</c:val></c:ser>";

    private const string Axes =
        "<c:catAx><c:axId val=\"1\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"b\"/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"nextTo\"/><c:crossAx val=\"2\"/><c:crosses val=\"autoZero\"/></c:catAx>" +
        "<c:valAx><c:axId val=\"2\"/><c:scaling><c:orientation val=\"minMax\"/><c:max val=\"5\"/><c:min val=\"0\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"l\"/><c:majorGridlines/><c:majorTickMark val=\"none\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"nextTo\"/><c:crossAx val=\"1\"/><c:crosses val=\"autoZero\"/><c:crossBetween val=\"between\"/><c:majorUnit val=\"1\"/></c:valAx>";

    private static Laid Lay(string? chart) =>
        new ContentEngine(AvaloniaMedium.OnThisThread, AvaloniaStyles.Light).Lay("docx", ContentDocument.Of(Package(chart)), AvaloniaStyles.Light, 1000, true);

    /// <summary>Every mark the layout draws, with where on the page its piece's frame begins.</summary>
    private static List<(LayoutMark Mark, LayoutVector At)> Marks(Laid laid) =>
        [.. laid.Root.Placed().SelectMany(placed => placed.Piece.Marks.ToArray().Select(mark => (mark, new LayoutVector(placed.Where.X - placed.Piece.Box.X, placed.Where.Y - placed.Piece.Box.Y))))];

    /// <summary>The shapes filled in <paramref name="color"/>, each with where on the page it stands.</summary>
    private static List<(LayoutShape Shape, LayoutRect Bounds)> Filled(Laid laid, LayoutColor color) =>
        [.. Marks(laid).Where(mark => mark.Mark is GeometryMark { Fill: { } fill } && fill.Color == color)
                       .Select(mark => (((GeometryMark)mark.Mark).Shape, LayoutRect.Offset(((GeometryMark)mark.Mark).Shape.Bounds, mark.At)))];

    [TestMethod]
    public void BarsAreAsTallAsTheirValuesSayAgainstTheAxis() => UiThread.Run(() =>
    {
        var laid = Lay(Chart($"<c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/>{Series(0, "Only", 1, 2, 4)}<c:gapWidth val=\"100\"/><c:axId val=\"1\"/><c:axId val=\"2\"/></c:barChart>{Axes}"));

        var bars = Filled(laid, Accents[0]).Select(bar => bar.Bounds).OrderBy(bar => bar.X).ToList();
        Assert.AreEqual(3, bars.Count, "a bar for each value");

        // The value axis' gridlines, nought to five: lines across the plot, one a unit apart.
        var gridlines = Marks(laid).Where(mark => mark.Mark is GeometryMark { Fill: null, Stroke: not null } line && line.Shape.Bounds.Height < 0.5 && line.Shape.Bounds.Width > 100)
                                   .Select(mark => Math.Round(((GeometryMark)mark.Mark).Shape.Bounds.Y + mark.At.Y, 1)).Distinct().Order().ToList();
        Assert.AreEqual(6, gridlines.Count, $"a gridline at each unit: {string.Join(", ", gridlines)}");

        var unit = (gridlines[^1] - gridlines[0]) / 5;
        double[] values = [1, 2, 4];
        for (var at = 0; at < 3; at++)
        {
            Assert.AreEqual(values[at] * unit, bars[at].Height, 1, $"bar {at + 1} stands {values[at]} units tall");
            Assert.AreEqual(gridlines[^1], bars[at].Bottom, 1, "standing on the axis at nought");
        }

        // With the gap as wide as a bar, a bar is half its category's slot.
        var slot = bars[1].X - bars[0].X;
        Assert.AreEqual(slot / 2, bars[0].Width, 1);
    });

    [TestMethod]
    public void APiesSlicesAreAsWideAsTheirShares_FromTwelveOclockRound() => UiThread.Run(() =>
    {
        var laid = Lay(Chart($"<c:pieChart><c:varyColors val=\"1\"/>{Series(0, "Shares", 1, 2, 3)}<c:firstSliceAng val=\"0\"/></c:pieChart>"));
        var medium = AvaloniaMedium.OnThisThread;

        var slices = Enumerable.Range(0, 3).Select(at => Filled(laid, Accents[at]).Single()).ToList();
        var areas = slices.Select(slice => Area(medium.Flattened(slice.Shape, 0.05))).ToList();
        var whole = areas.Sum();

        double[] shares = [1 / 6.0, 2 / 6.0, 3 / 6.0];
        for (var at = 0; at < 3; at++)
            Assert.AreEqual(shares[at] * 360, areas[at] / whole * 360, 1.5, $"slice {at + 1} sweeps its share of the circle");

        // The first slice runs clockwise from twelve o'clock: it stands right of the centre, above it.
        var centre = LayoutRect.Union(LayoutRect.Union(slices[0].Bounds, slices[1].Bounds), slices[2].Bounds);
        var (cx, cy) = (centre.X + (centre.Width / 2), centre.Y + (centre.Height / 2));
        Assert.IsTrue(slices[0].Bounds.Left >= cx - 1 && slices[0].Bounds.Bottom <= cy + 1, "the first slice in the circle's upper right");
    });

    /// <summary>The area of the figures a shape flattens into.</summary>
    private static double Area(IReadOnlyList<LayoutFigure> figures)
    {
        var area = 0.0;
        foreach (var figure in figures)
        {
            var points = figure.Points;
            for (var at = 0; at < points.Length; at++)
            {
                var (a, b) = (points[at], points[(at + 1) % points.Length]);
                area += (a.X * b.Y) - (b.X * a.Y);
            }
        }

        return Math.Abs(area / 2);
    }

    [TestMethod]
    public void TheLegendNamesEverySeriesBesideItsKey() => UiThread.Run(() =>
    {
        var laid = Lay(Chart(
            $"<c:barChart><c:barDir val=\"col\"/><c:grouping val=\"clustered\"/>{Series(0, "Alpha", 1, 2)}{Series(1, "Beta", 2, 1)}{Series(2, "Gamma", 3, 3)}<c:axId val=\"1\"/><c:axId val=\"2\"/></c:barChart>{Axes}",
            "<c:legend><c:legendPos val=\"r\"/><c:overlay val=\"0\"/></c:legend>"));

        var words = Marks(laid).Where(mark => mark.Mark is TextMark).Select(mark => (Text: ((TextMark)mark.Mark).Glyphs.Text, Y: ((TextMark)mark.Mark).At.Y + mark.At.Y, X: ((TextMark)mark.Mark).At.X + mark.At.X)).ToList();
        var named = new[] { "Alpha", "Beta", "Gamma" }.Select(name => words.Single(word => word.Text == name)).ToList();
        Assert.IsTrue(named[0].Y < named[1].Y && named[1].Y < named[2].Y, "a column of entries, in the series' order");

        // Each series' key: a swatch of its colour just before its name.
        for (var at = 0; at < 3; at++)
        {
            var swatch = Filled(laid, Accents[at]).Select(fill => fill.Bounds).Where(bounds => bounds.Right <= named[at].X && bounds.Right > named[at].X - 20).ToList();
            Assert.AreEqual(1, swatch.Count, $"{named[at].Text}'s key stands before it");
        }
    });

    [TestMethod]
    public void EveryKindOfChartIsDrawnInItsColours() => UiThread.Run(() =>
    {
        var both = "<c:axId val=\"1\"/><c:axId val=\"2\"/>";
        var xy = $"<c:valAx><c:axId val=\"1\"/><c:scaling/><c:axPos val=\"b\"/><c:crossAx val=\"2\"/></c:valAx><c:valAx><c:axId val=\"2\"/><c:scaling/><c:axPos val=\"l\"/><c:crossAx val=\"1\"/></c:valAx>";
        var scatterSeries = $"<c:ser><c:idx val=\"0\"/><c:order val=\"0\"/><c:xVal>{Numbers(1, 2, 3)}</c:xVal><c:yVal>{Numbers(3, 1, 2)}</c:yVal><c:bubbleSize>{Numbers(1, 2, 3)}</c:bubbleSize></c:ser>";
        var three = Series(0, "S1", 1, 2, 3) + Series(1, "S2", 2, 3, 1) + Series(2, "S3", 3, 1, 2);

        (string Kind, string PlotArea)[] charts =
        [
            ("bar", $"<c:barChart><c:barDir val=\"bar\"/><c:grouping val=\"stacked\"/>{three}<c:overlap val=\"100\"/>{both}</c:barChart>{Axes}"),
            ("line", $"<c:lineChart><c:grouping val=\"standard\"/>{three}<c:marker val=\"1\"/>{both}</c:lineChart>{Axes}"),
            ("area", $"<c:areaChart><c:grouping val=\"percentStacked\"/>{three}{both}</c:areaChart>{Axes}"),
            ("pie", $"<c:pie3DChart><c:varyColors val=\"1\"/>{Series(0, "P", 1, 2, 3)}</c:pie3DChart>"),
            ("doughnut", $"<c:doughnutChart><c:varyColors val=\"1\"/>{Series(0, "D", 1, 2, 3)}<c:holeSize val=\"50\"/></c:doughnutChart>"),
            ("ofPie", $"<c:ofPieChart><c:ofPieType val=\"pie\"/><c:varyColors val=\"1\"/>{Series(0, "O", 5, 4, 1, 1)}<c:splitType val=\"pos\"/><c:splitPos val=\"2\"/></c:ofPieChart>"),
            ("scatter", $"<c:scatterChart><c:scatterStyle val=\"lineMarker\"/>{scatterSeries}{both}</c:scatterChart>{xy}"),
            ("bubble", $"<c:bubbleChart>{scatterSeries}{both}</c:bubbleChart>{xy}"),
            ("radar", $"<c:radarChart><c:radarStyle val=\"filled\"/>{three}{both}</c:radarChart>{Axes}"),
            ("stock", $"<c:stockChart>{three}<c:hiLowLines/><c:upDownBars><c:upBars/><c:downBars/></c:upDownBars>{both}</c:stockChart>{Axes}"),
            ("surface", $"<c:surfaceChart>{three}<c:axId val=\"1\"/><c:axId val=\"2\"/><c:axId val=\"3\"/></c:surfaceChart>{Axes}<c:serAx><c:axId val=\"3\"/><c:scaling/><c:axPos val=\"b\"/><c:crossAx val=\"2\"/></c:serAx>"),
        ];

        foreach (var (kind, plotArea) in charts)
        {
            var laid = Lay(Chart(plotArea));
            var inked = Marks(laid).Count(mark => mark.Mark is GeometryMark geometry
                && ((geometry.Fill is { } fill && Accents.Contains(fill.Color)) || (geometry.Stroke?.Ink is { } ink && Accents.Contains(ink.Color))));
            var expected = kind == "stock" ? 0 : 1;
            Assert.IsTrue(inked >= expected, $"a {kind} chart draws its series in the theme's accents ({inked} marks)");
            Assert.AreEqual(0, laid.Trouble.Count, kind);
        }
    });

    [TestMethod]
    public void AChartWhosePartIsMissingLeavesItsBoxAndDrawsNothing() => UiThread.Run(() =>
    {
        var missing = Lay(null);
        var empty = Lay($"<c:chartSpace {Namespaces}/>");
        foreach (var laid in new[] { missing, empty })
        {
            var drawings = laid.Root.Placed().Where(placed => placed.Piece.Kind == "docx-drawing").ToList();
            Assert.IsTrue(drawings.Count >= 1, "the drawing keeps its place on its line");

            var box = drawings[0].Where;
            Assert.AreEqual(480, box.Width, 1, "five inches wide");
            Assert.AreEqual(288, box.Height, 1, "three inches tall");
            Assert.IsFalse(Marks(laid).Any(mark => mark.Mark is GeometryMark { Fill: { } fill } && Accents.Contains(fill.Color)), "and nothing in it is drawn");
        }
    });

    [TestMethod]
    public void AChartThatDoesNotReadStillLays() => UiThread.Run(() =>
    {
        var both = "<c:axId val=\"1\"/><c:axId val=\"2\"/>";
        string[] charts =
        [
            "<c:chartSpace",
            $"<c:chartSpace {Namespaces}><c:chart><c:plotArea>",
            Chart($"<c:barChart><c:ser><c:val><c:numRef><c:numCache><c:ptCount val=\"2000000000\"/><c:pt idx=\"-4\"><c:v>x</c:v></c:pt><c:pt idx=\"3\"><c:v>1e400</c:v></c:pt><c:pt idx=\"4\"><c:v>NaN</c:v></c:pt><c:pt idx=\"5\"><c:v>1e307</c:v></c:pt><c:pt idx=\"6\"><c:v>-1e307</c:v></c:pt></c:numCache></c:numRef></c:val></c:ser>{both}</c:barChart>{Axes}"),
            Chart($"<c:lineChart>{Series(0, "L", 1, 2)}<c:axId val=\"7\"/><c:axId val=\"8\"/></c:lineChart>{Axes}"),
            Chart($"<c:lineChart>{Series(0, "L", 1, 2)}{both}</c:lineChart><c:catAx><c:axId val=\"1\"/><c:scaling/><c:axPos val=\"l\"/><c:crossAx val=\"2\"/></c:catAx><c:valAx><c:axId val=\"2\"/><c:scaling><c:logBase val=\"10\"/><c:min val=\"50\"/><c:max val=\"5\"/></c:scaling><c:axPos val=\"l\"/><c:crossAx val=\"1\"/><c:crossesAt val=\"1e300\"/><c:majorUnit val=\"1e-300\"/></c:valAx>"),
            Chart($"<c:lineChart>{Series(0, "Dates", 1, 2, 3)}{both}</c:lineChart><c:dateAx><c:axId val=\"1\"/><c:scaling/><c:axPos val=\"b\"/><c:crossAx val=\"2\"/><c:baseTimeUnit val=\"months\"/></c:dateAx><c:valAx><c:axId val=\"2\"/><c:scaling/><c:axPos val=\"l\"/><c:crossAx val=\"1\"/></c:valAx>".Replace("<c:v>Q1</c:v>", "<c:v>1</c:v>").Replace("<c:strRef><c:f>A</c:f><c:strCache>", "<c:numRef><c:f>A</c:f><c:numCache>").Replace("</c:strCache></c:strRef></c:cat>", "</c:numCache></c:numRef></c:cat>").Replace("<c:v>Q3</c:v>", "<c:v>2958000</c:v>")),
            Chart($"<c:pieChart>{Series(0, "P", -1, 0, double.MaxValue)}<c:firstSliceAng val=\"NaN\"/></c:pieChart>", "<c:legend><c:legendPos val=\"nowhere\"/></c:legend>"),
            Chart($"<c:doughnutChart>{Series(0, "D", 0, 0)}<c:holeSize val=\"500\"/></c:doughnutChart>"),
            Chart($"<c:ofPieChart>{Series(0, "O", 0, 0, 0)}<c:splitType val=\"val\"/><c:splitPos val=\"5\"/></c:ofPieChart>"),
            Chart($"<c:bubbleChart>{Series(0, "B", 1, 2)}<c:bubbleScale val=\"9999\"/>{both}</c:bubbleChart>{Axes}"),
            Chart($"<c:radarChart><c:ser><c:idx val=\"0\"/></c:ser>{both}</c:radarChart>{Axes}"),
            Chart($"<c:surfaceChart>{Series(0, "Lone", 1, 2)}{both}</c:surfaceChart>{Axes}"),
            Chart($"<c:scatterChart>{Series(0, "Words for x", 1, 2, 3)}{both}</c:scatterChart>{Axes}",
                  "<c:legend><c:legendPos val=\"b\"/><c:layout><c:manualLayout><c:x val=\"NaN\"/><c:y val=\"5\"/><c:w val=\"-2\"/></c:manualLayout></c:layout></c:legend>"),
            Chart($"<c:barChart>{Series(0, "Labelled", 1)}<c:dLbls><c:showVal/><c:showCatName/><c:showSerName/><c:showPercent/><c:showBubbleSize/><c:showLegendKey/></c:dLbls>{both}</c:barChart>{Axes}"),
        ];

        foreach (var chart in charts)
        {
            var laid = Lay(chart);
            Assert.IsTrue(laid.Root.Placed().Any(placed => placed.Piece.Kind == "docx-drawing"), chart);
        }
    });
}
