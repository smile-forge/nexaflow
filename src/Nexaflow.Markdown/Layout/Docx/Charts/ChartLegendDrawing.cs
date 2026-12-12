using Nexaflow.Markdown.Docx.Charts;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Charts;

/// <summary>
/// One entry of a legend: its words, and the key drawn before them — a swatch of a fill, or a stretch of a line with its marker — in the
/// looks of what it stands for.
/// </summary>
/// <param name="Line">Whether its key is a stretch of line, rather than a swatch.</param>
internal sealed record ChartLegendEntryDrawn(ChartWords Words, bool Line, ChartLooks Looks, uint Colour, string Symbol, double MarkerSize, ChartLooks MarkerLooks);

/// <summary>
/// A chart's legend (21.2.2.93) laid out and drawn as Office draws it: an entry for each series — or, for a plot coloured point by point, each
/// point; for a surface, each band — and each trendline, less those it takes out; in a column at its left or right, in rows at its top or
/// bottom; its key and words for each; inside its own looks.
/// </summary>
internal sealed class ChartLegendDrawing
{
    private static readonly double Padding = DocxUnits.Dip(4);
    private static readonly double KeyGap = DocxUnits.Dip(4);
    private static readonly double EntryGap = DocxUnits.Dip(9);

    private readonly ChartScene _scene;
    private readonly ChartLegend _legend;
    private readonly List<ChartLegendEntryDrawn> _entries;
    private readonly List<(ChartLegendEntryDrawn Entry, double X, double Y)> _placed = [];

    private ChartLegendDrawing(ChartScene scene, ChartLegend legend, List<ChartLegendEntryDrawn> entries)
    {
        _scene = scene;
        _legend = legend;
        _entries = entries;
    }

    /// <summary>Where the legend stands, once laid out.</summary>
    public LayoutRect Box { get; private set; }

    /// <summary>Whether it stands in a column — at the chart's left or right — rather than in rows.</summary>
    public bool Upright => _legend.Position is "r" or "l" or "tr";

    /// <summary>The entries it draws, in order.</summary>
    public IReadOnlyList<ChartLegendEntryDrawn> Entries => _entries;

    /// <summary>The legend <paramref name="scene"/>'s chart has, its entries set in their words — or null where it has none, or none to show.</summary>
    public static ChartLegendDrawing? Of(ChartScene scene)
    {
        if (scene.Chart.Legend is not { } legend) return null;

        var font = scene.Font("legend", legend.TextLook);
        var room = Math.Max(scene.Width * (legend.Position is "r" or "l" or "tr" ? 0.35 : 0.9), DocxUnits.Dip(30));
        var said = new List<(string Text, bool Line, ChartLooks Looks, uint Colour, ChartPlot? Plot, ChartSeries? Series, int Point)>();

        var upright = legend.Position is "r" or "l" or "tr";
        foreach (var plot in scene.Chart.PlotArea.Plots)
        {
            var line = plot.Kind is "line" or "scatter" or "stock" || (plot.Kind == "radar" && plot.RadarStyle != "filled");

            if (plot.Kind == "surface")
            {
                if (ChartSurfaces.Bands(scene, plot) is { } bands)
                {
                    var code = scene.Chart.PlotArea.Axis(plot.AxisIds.Count > 1 ? plot.AxisIds[1] : -1) is { SourceLinked: false, FormatCode: { Length: > 0 } own } ? own
                             : plot.Ordered.FirstOrDefault()?.Values?.FormatCode ?? ChartNumberFormat.General;
                    for (var band = 0; band < bands.Count; band++)
                        said.Add((bands.Range(band, code, scene.Chart.Date1904), false, bands.Looks(band), bands.Colour(band), null, null, -1));
                }

                continue;
            }

            // A plot coloured point by point lists its points; any other its series.
            var byPoint = plot.VaryColors && (plot.Round || plot.Series.Count == 1) && plot.Series.Count > 0;
            if (byPoint)
            {
                var series = plot.Ordered.First();
                for (var index = 0; index < series.Count; index++)
                {
                    var categories = series.Categories;
                    var text = categories?.Numeric == true && categories.Number(index) is { } number
                        ? ChartNumberFormat.Format(number, categories.FormatOf(index), scene.Chart.Date1904)
                        : categories?.Text(index) ?? (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    var (looks, colour) = scene.PointLooks(plot, series, index, series.Count, line ? "dataPointLine" : "dataPoint");
                    said.Add((text, line, looks, colour, plot, series, index));
                }

                if (plot.Kind == "ofPie")
                {
                    var (looks, colour) = scene.PointLooks(plot, series, series.Count, series.Count + 1, "dataPoint");
                    said.Add(("Other", false, looks, colour, plot, series, series.Count));
                }

                continue;
            }

            // A column of a bar chart lying along, or of stacked series, lists them top down as they stand.
            var ordered = plot.Ordered.ToList();
            if (upright && ((plot.Kind == "bar" && plot.Direction == "bar") || (plot.Stacked && plot.Kind is "bar" or "area"))) ordered.Reverse();

            foreach (var series in ordered)
            {
                var (looks, colour) = scene.PointLooks(plot, series, -1, 0, line ? "dataPointLine" : "dataPoint");
                said.Add((Name(series), line, looks, colour, plot, series, -1));
            }
        }

        // Trendlines come after every series, each named for its own name or its kind and its series'.
        foreach (var plot in scene.Chart.PlotArea.Plots)
            foreach (var series in plot.Ordered)
                foreach (var trendline in series.Trendlines)
                {
                    var looks = scene.Looks(trendline.Looks, "trendline");
                    said.Add((trendline.Name ?? $"{Kind(trendline)} ({Name(series)})", true, looks, scene.SeriesColour(plot, series), null, null, -1));
                }

        var entries = new List<ChartLegendEntryDrawn>();
        for (var at = 0; at < said.Count; at++)
        {
            var entryLook = legend.Entry(at);
            if (entryLook?.Deleted == true) continue;

            var (text, line, looks, colour, plot, series, point) = said[at];
            var entryFont = entryLook is null ? font : scene.Font("legend", entryLook.TextLook.Over(legend.TextLook));
            var (symbol, size, markerLooks) = plot is not null && series is not null && line ? ChartMarkers.Of(scene, plot, series, point) : ("none", 0.0, ChartLooks.None);
            entries.Add(new ChartLegendEntryDrawn(scene.Plain(text, entryFont, room), line, looks, colour, symbol, size, markerLooks));
        }

        return entries.Count == 0 ? null : new ChartLegendDrawing(scene, legend, entries);
    }

    private static string Name(ChartSeries series) => series.Name?.Plain is { Length: > 0 } name ? name : $"Series{series.Index + 1}";

    private static string Kind(ChartTrendline trendline) => trendline.Kind switch
    {
        "exp" => "Expon.",
        "log" => "Log.",
        "poly" => "Poly.",
        "power" => "Power",
        "movingAvg" => $"{trendline.Period} per. Mov. Avg.",
        _ => "Linear",
    };

    /// <summary>How wide a key is: a line's long enough to show its dash and marker, a swatch square.</summary>
    private double KeyWidth(ChartLegendEntryDrawn entry)
    {
        var line = _scene.LineHeight(entry.Words.Font);
        return entry.Line ? Math.Max(line * 1.6, DocxUnits.Dip(entry.MarkerSize) + DocxUnits.Dip(8)) : line * 0.6;
    }

    private double EntryWidth(ChartLegendEntryDrawn entry) => KeyWidth(entry) + KeyGap + entry.Words.Width;

    private double EntryHeight(ChartLegendEntryDrawn entry) => Math.Max(entry.Words.Height, _scene.LineHeight(entry.Words.Font));

    /// <summary>
    /// Lays the legend out in <paramref name="area"/>, as its position says or where it is placed by hand: a column at the side, vertically
    /// centred; rows at the top or bottom, centred; and gives back what is left of the area for the plot, unless the plot is drawn under it.
    /// </summary>
    public LayoutRect Lay(LayoutRect area)
    {
        _placed.Clear();
        double width, height;

        if (Upright)
        {
            // A column: as many entries as the area has room for.
            var room = area.Height - (2 * Padding);
            var y = 0.0;
            width = 0;
            foreach (var entry in _entries)
            {
                var tall = EntryHeight(entry);
                if (y + tall > room && _placed.Count > 0) break;

                _placed.Add((entry, 0, y));
                y += tall;
                width = Math.Max(width, EntryWidth(entry));
            }

            width += 2 * Padding;
            height = y + (2 * Padding);
        }
        else
        {
            // Rows: entries side by side, a row broken where the next would not fit; every row centred.
            var room = area.Width - (2 * Padding);
            var rows = new List<List<ChartLegendEntryDrawn>> { new() };
            var x = 0.0;
            foreach (var entry in _entries)
            {
                var wide = EntryWidth(entry);
                if (x > 0 && x + wide > room)
                {
                    rows.Add([]);
                    x = 0;
                }

                rows[^1].Add(entry);
                x += wide + EntryGap;
            }

            var widest = rows.Max(row => row.Sum(EntryWidth) + (EntryGap * Math.Max(0, row.Count - 1)));
            width = Math.Min(room, widest) + (2 * Padding);

            var y = 0.0;
            foreach (var row in rows)
            {
                var rowWidth = row.Sum(EntryWidth) + (EntryGap * Math.Max(0, row.Count - 1));
                var at = Math.Max(0, (width - (2 * Padding) - rowWidth) / 2);
                var tall = row.Max(EntryHeight);
                foreach (var entry in row)
                {
                    _placed.Add((entry, at, y + ((tall - EntryHeight(entry)) / 2)));
                    at += EntryWidth(entry) + EntryGap;
                }

                y += tall;
            }

            height = y + (2 * Padding);
        }

        width = Math.Min(width, area.Width);
        height = Math.Min(height, area.Height);

        var (left, top) = _legend.Position switch
        {
            "l" => (area.Left, area.Top + ((area.Height - height) / 2)),
            "t" => (area.Left + ((area.Width - width) / 2), area.Top),
            "b" => (area.Left + ((area.Width - width) / 2), area.Bottom - height),
            "tr" => (area.Right - width, area.Top),
            _ => (area.Right - width, area.Top + ((area.Height - height) / 2)),
        };

        if (_legend.Layout is { } manual)
        {
            var (x, y, w, h) = manual.Placed(left, top, width, height, _scene.Width, _scene.Height);
            (left, top, width, height) = (x, y, Math.Max(w, 1), Math.Max(h, 1));
        }

        Box = new LayoutRect(left, top, width, height);
        if (_legend.Overlay || _legend.Layout is not null) return area;

        // What is left for the plot, a little apart from the legend.
        var apart = DocxUnits.Dip(4);
        return _legend.Position switch
        {
            "l" => new LayoutRect(Box.Right + apart, area.Top, Math.Max(0, area.Right - Box.Right - apart), area.Height),
            "t" => new LayoutRect(area.Left, Box.Bottom + apart, area.Width, Math.Max(0, area.Bottom - Box.Bottom - apart)),
            "b" => new LayoutRect(area.Left, area.Top, area.Width, Math.Max(0, Box.Top - apart - area.Top)),
            _ => new LayoutRect(area.Left, area.Top, Math.Max(0, Box.Left - apart - area.Left), area.Height),
        };
    }

    /// <summary>Draws the legend where it was laid out: its looks, then each entry's key and words.</summary>
    public void Draw(LayoutBuilder into)
    {
        _scene.Draw(into, _scene.Medium.Rectangle(Box), _scene.Looks(_legend.Looks, "legend"), Box, null);

        foreach (var (entry, x, y) in _placed)
        {
            var left = Box.X + Padding + x;
            var top = Box.Y + Padding + y;
            var tall = EntryHeight(entry);
            var middle = top + (tall / 2);
            var keyWidth = KeyWidth(entry);

            if (entry.Line)
            {
                if (_scene.Pen(entry.Looks.Line, _scene.LinePlaceholder("dataPointLine", entry.Colour)) is { } pen)
                    _scene.Rule(into, new LayoutPoint(left, middle), new LayoutPoint(left + keyWidth, middle), pen);

                ChartMarkers.Draw(into, _scene, entry.Symbol, entry.MarkerSize, entry.MarkerLooks, new LayoutPoint(left + (keyWidth / 2), middle), entry.Colour);
            }
            else
            {
                var side = keyWidth;
                var swatch = new LayoutRect(left, middle - (side / 2), side, side);
                var looks = entry.Looks;
                if (looks.Fill is null or DrawingNoFill && looks.Line is null) looks = looks with { Fill = new DrawingSolidFill(new DrawingColor("schemeClr", "phClr", [])) };
                _scene.Draw(into, _scene.Medium.Rectangle(swatch), looks, swatch, entry.Colour);
            }

            _scene.Place(into, entry.Words, new LayoutPoint(left + keyWidth + KeyGap + (entry.Words.Width / 2), middle), "l");
        }
    }
}
