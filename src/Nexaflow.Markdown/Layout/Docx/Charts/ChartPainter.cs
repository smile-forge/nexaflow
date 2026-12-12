using Nexaflow.Markdown.Ast;
using Nexaflow.Markdown.Docx.Charts;
using Nexaflow.Markdown.Layout.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Charts;

/// <summary>
/// Draws a chart (21.2) from what its part says, as Word draws it: its area filled and outlined; its title at the top; its legend where it
/// says; its plot area in what is left — placed by hand where the chart says — with the plots against axes on their grid, the plots round a
/// centre in its middle and a radar round its spokes; its data labels over everything drawn; all inside the chart's box.
/// 3-D plots are drawn as their flat counterparts.
/// </summary>
internal static class ChartPainter
{
    /// <summary>How far inside the chart's edge its title, legend and plot area stand.</summary>
    private static readonly double Inset = DocxUnits.Dip(7);

    /// <summary>How far apart the title, the legend and the plot area stand.</summary>
    private static readonly double Apart = DocxUnits.Dip(4);

    /// <summary>
    /// Lays <paramref name="chart"/> — read from the part whose root <paramref name="space"/> stands for — into <paramref name="into"/>,
    /// filling <paramref name="box"/>.
    /// </summary>
    public static void Paint(LayoutBuilder into, DocxChart chart, ContentPart space, LayoutRect box, DrawingCanvas canvas, DocxTypesetting types)
    {
        if (box.Width <= 1 || box.Height <= 1) return;

        var scene = new ChartScene(chart, space, canvas, types, box.Width, box.Height);
        var medium = canvas.Medium;
        var whole = new LayoutRect(0, 0, box.Width, box.Height);

        into.Open(DocxPieceKinds.Drawing, null, box.TopLeft, LayoutStops.None, paints: new LayoutPaint(Clip: medium.Rectangle(whole)));

        // The chart's area: its fill and outline, its corners rounded where it says.
        var corner = chart.RoundedCorners ? Math.Min(DocxUnits.Dip(10), Math.Min(box.Width, box.Height) / 8) : 0;
        scene.Draw(into, medium.Rectangle(whole, corner, corner), scene.Looks(chart.Looks, "chartArea"), whole, null);

        var area = LayoutRect.Inflate(whole, -Inset, -Inset);
        if (area.IsEmpty) area = whole;

        // The title, across the top.
        var (title, titleCentre) = Title(scene, area);
        if (title is not null && chart.Title is not { Overlay: true } && chart.Title?.Layout is null)
        {
            var taken = title.Turned.Height + Apart;
            area = new LayoutRect(area.X, area.Y + taken, area.Width, Math.Max(0, area.Height - taken));
        }

        // The legend, where it says, and what it leaves for the plot.
        var legend = ChartLegendDrawing.Of(scene);
        if (legend is not null) area = legend.Lay(area);

        var spots = new List<ChartSpot>();
        var plotArea = chart.PlotArea;
        var plots = plotArea.Plots;

        var flat = plots.Where(plot => !plot.Round && plot.Kind != "radar").ToList();
        var round = plots.Where(plot => plot.Round).ToList();
        var radar = plots.Where(plot => plot.Kind == "radar").ToList();

        // Where the plot area stands: as placed by hand, else what is left.
        var plotBox = area;
        if (plotArea.Layout is { } manual && (round.Count > 0 || radar.Count > 0) && flat.Count == 0)
        {
            var (x, y, w, h) = manual.Placed(area.X, area.Y, area.Width, area.Height, box.Width, box.Height);
            plotBox = new LayoutRect(x, y, Math.Max(w, 4), Math.Max(h, 4));
        }

        if (flat.Count > 0 && ChartGrid.Of(scene, flat) is { } grid)
        {
            grid.Lay(area, plotArea.Layout);
            grid.DrawBack(into);

            var plotting = new ChartPlotting(scene, grid, spots);

            // Areas behind bars, bars behind lines, lines behind points — as Office stacks the plots of a combination.
            foreach (var plot in flat.OrderBy(Depth)) plotting.Draw(into, plot);

            grid.DrawAxes(into);
        }

        if (round.Count > 0 || radar.Count > 0)
        {
            if (flat.Count == 0) scene.Draw(into, medium.Rectangle(plotBox), scene.Looks(plotArea.Looks, "plotArea"), plotBox, null);

            var rounds = new ChartRounds(scene, spots);
            foreach (var plot in round) rounds.Draw(into, plot, plotBox);
            foreach (var plot in radar) rounds.Radar(into, plot, plotBox);
        }

        new ChartLabelling(scene).Draw(into, spots);

        if (title is not null)
        {
            // The title's own looks behind its words, a little round them.
            var (width, height) = title.Turned;
            var frame = new LayoutRect(titleCentre.X - (width / 2) - Apart, titleCentre.Y - (height / 2) - (Apart / 2), width + (2 * Apart), height + Apart);
            scene.Draw(into, medium.Rectangle(frame), scene.Looks(chart.Title?.Looks, "title"), frame, null);
            scene.Place(into, title, titleCentre);
        }
        legend?.Draw(into);

        into.Covers(whole);
        into.Close();
    }

    /// <summary>How far back a plot of a combination is drawn: areas and surfaces furthest, then bars, then lines and stock, then scatters and bubbles.</summary>
    private static int Depth(ChartPlot plot) => plot.Kind switch
    {
        "area" or "surface" => 0,
        "bar" => 1,
        "line" or "stock" => 2,
        _ => 3,
    };

    /// <summary>
    /// The chart's title set, and where its centre stands: its own words; or, where it writes none — or writes no title and does not take
    /// the one a chart of one series takes from it out — the name of its one series, else Office's own words for a title.
    /// </summary>
    private static (ChartWords? Words, LayoutPoint Centre) Title(ChartScene scene, LayoutRect area)
    {
        var chart = scene.Chart;
        var series = chart.AllSeries.ToList();
        var title = chart.Title;

        ChartText? text;
        string fallback;
        if (title is not null)
        {
            text = title.Text;
            fallback = series.Count == 1 && series[0].Name?.Plain is { Length: > 0 } only ? only : "Chart Title";
        }
        else if (!chart.AutoTitleDeleted && series.Count == 1 && series[0].Name is { Plain.Length: > 0 } name)
        {
            text = null;
            fallback = name.Plain;
        }
        else return (null, default);

        var font = scene.Font("title", title?.TextLook);
        var words = scene.Words(text, fallback, font, area.Width * 0.8, font.Rotation ?? 0);
        if (words.Empty) return (null, default);

        var (width, height) = words.Turned;
        var centre = new LayoutPoint(area.X + (area.Width / 2), area.Y + (height / 2));
        if (title?.Layout is { } manual)
        {
            var (x, y, _, _) = manual.Placed(centre.X - (width / 2), centre.Y - (height / 2), width, height, scene.Width, scene.Height);
            centre = new LayoutPoint(x + (width / 2), y + (height / 2));
        }

        return (words, centre);
    }
}
