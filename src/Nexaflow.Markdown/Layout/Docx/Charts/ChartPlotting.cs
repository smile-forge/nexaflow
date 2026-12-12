using Nexaflow.Markdown.Docx.Charts;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Charts;

/// <summary>
/// Draws the plots that stand against a pair of axes, as Office draws them: bars and columns clustered, overlapping or stacked; lines, straight
/// or smoothed, with their markers; areas; scatters and bubbles; stock charts' high-low lines and up and down bars; a surface as the bands of
/// its values seen from above — and each series' trendlines and error bars. Every point drawn is noted (<see cref="ChartSpot"/>) for its
/// label to stand against.
/// </summary>
internal sealed class ChartPlotting(ChartScene scene, ChartGrid grid, List<ChartSpot> spots)
{
    private ILayoutMedium Medium => scene.Medium;

    private bool Date1904 => scene.Chart.Date1904;

    /// <summary>Draws <paramref name="plot"/> against its axes.</summary>
    public void Draw(LayoutBuilder into, ChartPlot plot)
    {
        if (grid.AxesOf(plot) is not { } axes) return;

        var (along, values) = axes;

        switch (plot.Kind)
        {
            case "bar":
                Bars(into, plot, along, values);
                break;
            case "line":
                Lines(into, plot, along, values);
                break;
            case "area":
                Areas(into, plot, along, values);
                break;
            case "scatter":
                Scatter(into, plot, along, values);
                break;
            case "bubble":
                Bubbles(into, plot, along, values);
                break;
            case "stock":
                Stock(into, plot, along, values);
                break;
            case "surface":
                Surface(into, plot, along, values);
                break;
        }
    }

    /// <summary>Where a point at <paramref name="place"/> along <paramref name="along"/> and <paramref name="value"/> on <paramref name="values"/> stands.</summary>
    private static LayoutPoint Point(ChartAxisPlace along, ChartAxisPlace values, double place, double value)
    {
        var a = along.At(place);
        var v = values.At(value);
        return along.Horizontal ? new LayoutPoint(a, v) : new LayoutPoint(v, a);
    }

    /// <summary>The place point <paramref name="index"/> of a series stands at along a category axis.</summary>
    private double Place(ChartAxisPlace along, int index) =>
        along.Places is { } places ? places.Place(index, along.Categories, Date1904) : index;

    // ── Bars ──────────────────────────────────────────────────────────────

    private void Bars(LayoutBuilder into, ChartPlot plot, ChartAxisPlace along, ChartAxisPlace values)
    {
        if (along.Places is not { } places) return;

        var series = plot.Ordered.ToList();
        if (series.Count == 0) return;

        // A bar is as wide as the slot leaves once the gap and the overlaps are taken; the bars of a category stand side by side, a step apart.
        var count = plot.Stacked ? 1 : series.Count;
        var overlap = Math.Clamp(plot.Overlap, -100, 100) / 100;
        var gap = Math.Clamp(plot.GapWidth, 0, 500) / 100;
        var bar = 1 / (count - ((count - 1) * overlap) + gap);
        var step = bar * (1 - overlap);
        var cluster = bar + ((count - 1) * step);
        var baseline = values.Baseline;

        var categories = series.Max(each => each.Count);
        var above = new double[categories];
        var below = new double[categories];

        for (var at = 0; at < series.Count; at++)
        {
            var each = series[at];
            for (var index = 0; index < each.Count; index++)
            {
                if (each.Values?.Number(index) is not { } value) continue;

                var place = Place(along, index);
                var start = place - (cluster / 2) + (plot.Stacked ? 0 : at * step);
                var shown = value;
                double from, to;

                if (plot.Stacked)
                {
                    if (plot.Percent)
                    {
                        var whole = ChartStacks.Whole(plot, index);
                        shown = whole == 0 ? 0 : value / whole;
                    }

                    if (shown >= 0)
                    {
                        from = above[index];
                        to = above[index] += shown;
                    }
                    else
                    {
                        from = below[index];
                        to = below[index] += shown;
                    }
                }
                else (from, to) = (baseline, value);

                var a = Point(along, values, start, from);
                var b = Point(along, values, start + bar, to);
                var rect = new LayoutRect(a, b);
                if (rect.Width <= 0 && rect.Height <= 0) continue;

                var (looks, colour) = scene.PointLooks(plot, each, index, each.Count, "dataPoint");
                if (value < 0 && (each.Point(index)?.InvertIfNegative ?? each.InvertIfNegative))
                    looks = looks with { Fill = new DrawingSolidFill(new DrawingColor("schemeClr", "bg1", [])) };

                scene.Draw(into, Medium.Rectangle(rect), looks, rect, colour);

                var growth = along.Horizontal ? new LayoutVector(0, b.Y <= a.Y ? -1 : 1) : new LayoutVector(b.X >= a.X ? 1 : -1, 0);
                var end = along.Horizontal ? new LayoutPoint(rect.X + (rect.Width / 2), b.Y) : new LayoutPoint(b.X, rect.Y + (rect.Height / 2));
                spots.Add(new ChartSpot(plot, each, index, end, rect, growth, value, plot.Percent ? shown : null, null, null, 0));
            }

            Extras(into, plot, each, along, values);
        }

        if (plot.SeriesLines is { } joining && plot.Stacked) SeriesLines(into, plot, series, along, values, bar, joining);
    }

    /// <summary>The lines a stacked bar chart draws from each series' top in one category to its top in the next.</summary>
    private void SeriesLines(LayoutBuilder into, ChartPlot plot, List<ChartSeries> series, ChartAxisPlace along, ChartAxisPlace values, double bar, ChartLooks looks)
    {
        if (scene.Pen(scene.Looks(looks, "seriesLine").Line, scene.LinePlaceholder("seriesLine")) is not { } pen) return;

        var categories = series.Max(each => each.Count);
        var sums = new double[categories];
        foreach (var each in series)
        {
            var tops = new double?[categories];
            for (var index = 0; index < categories; index++)
            {
                if (each.Values?.Number(index) is not { } value) continue;
                var whole = plot.Percent ? ChartStacks.Whole(plot, index) : 1;
                sums[index] += whole == 0 ? 0 : value / whole;
                tops[index] = sums[index];
            }

            for (var index = 0; index + 1 < categories; index++)
                if (tops[index] is { } here && tops[index + 1] is { } next)
                    scene.Rule(into, Point(along, values, Place(along, index) + (bar / 2), here), Point(along, values, Place(along, index + 1) - (bar / 2), next), pen);
        }
    }

    // ── Lines ─────────────────────────────────────────────────────────────

    private void Lines(LayoutBuilder into, ChartPlot plot, ChartAxisPlace along, ChartAxisPlace values)
    {
        var series = plot.Ordered.ToList();
        var sums = new double[series.Count == 0 ? 0 : series.Max(each => each.Count)];
        var stackedValues = new List<double?[]>();

        foreach (var each in series)
        {
            var points = new double?[each.Count];
            for (var index = 0; index < each.Count; index++)
            {
                var value = each.Values?.Number(index);
                if (value is null && scene.Chart.BlanksAs == "zero") value = 0;
                if (value is not { } number) continue;

                if (plot.Stacked)
                {
                    var whole = plot.Percent ? ChartStacks.Whole(plot, index) : 1;
                    sums[index] += whole == 0 ? 0 : number / whole;
                    points[index] = sums[index];
                }
                else points[index] = number;
            }

            stackedValues.Add(points);
        }

        // Drop lines and high-low lines under the series; up and down bars too.
        if (plot.DropLines is { } drops) DropLines(into, stackedValues, along, values, drops);
        if (plot.HighLowLines is { } highLow) HighLowLines(into, series, stackedValues, along, values, highLow);
        if (plot.UpDownBars is { } upDown) UpDownBars(into, series, stackedValues, along, values, upDown);

        for (var at = 0; at < series.Count; at++)
        {
            var each = series[at];
            var placed = stackedValues[at].Select((value, index) => value is { } v ? Point(along, values, Place(along, index), v) : (LayoutPoint?)null).ToList();
            Polyline(into, plot, each, placed, each.Smooth == true, "dataPointLine");
            Markers(into, plot, each, placed);

            for (var index = 0; index < placed.Count; index++)
                if (placed[index] is { } point && each.Values?.Number(index) is { } value)
                    spots.Add(new ChartSpot(plot, each, index, point, null, default, value, plot.Percent ? stackedValues[at][index] : null, null, null, MarkerSize(plot, each, index)));

            Extras(into, plot, each, along, values);
        }
    }

    /// <summary>
    /// A series' line through its points, broken at a blank — or drawn across it where the chart says to span blanks — straight or smoothed;
    /// each stretch in its point's own line where that point has one.
    /// </summary>
    private void Polyline(LayoutBuilder into, ChartPlot plot, ChartSeries series, IReadOnlyList<LayoutPoint?> points, bool smooth, string element)
    {
        var (looks, colour) = scene.PointLooks(plot, series, -1, 0, element);
        var placeholder = scene.LinePlaceholder(element, colour);
        var pen = scene.Pen(looks.Line, placeholder);

        var span = scene.Chart.BlanksAs == "span";
        var runs = new List<List<(LayoutPoint Point, int Index)>>();
        var run = new List<(LayoutPoint, int)>();
        for (var index = 0; index < points.Count; index++)
        {
            if (points[index] is { } point) run.Add((point, index));
            else if (!span && run.Count > 0)
            {
                runs.Add(run);
                run = [];
            }
        }

        if (run.Count > 0) runs.Add(run);

        // A point with its own line draws the stretch reaching it in that line.
        var own = series.Points.Any(point => point.Looks.Line is not null);
        foreach (var stretch in runs)
        {
            if (stretch.Count < 2) continue;

            if (!own)
            {
                if (pen is not null) into.Draw(new GeometryMark(Path(stretch.Select(point => point.Point).ToList(), smooth, closed: false), null, pen.Stroke));
                continue;
            }

            for (var at = 1; at < stretch.Count; at++)
            {
                var index = stretch[at].Index;
                var (pointLooks, pointColour) = scene.PointLooks(plot, series, index, series.Count, element);
                if (scene.Pen(pointLooks.Line, scene.LinePlaceholder(element, pointColour)) is not { } segmentPen) continue;

                var piece = smooth ? Smoothed([.. stretch.Select(point => point.Point)], at) : Path([stretch[at - 1].Point, stretch[at].Point], smooth: false, closed: false);
                into.Draw(new GeometryMark(piece, null, segmentPen.Stroke));
            }
        }
    }

    /// <summary>A path through <paramref name="points"/>, straight or smoothed as Office smooths a line — a Catmull-Rom spline as Bézier curves — open or closed.</summary>
    public LayoutShape Path(IReadOnlyList<LayoutPoint> points, bool smooth, bool closed)
    {
        var outline = Medium.Outline(evenOdd: false);
        outline.Begin(points[0], filled: closed, closed: closed);
        for (var at = 1; at < points.Count; at++)
        {
            if (!smooth)
            {
                outline.LineTo(points[at]);
                continue;
            }

            var (first, second) = Controls(points, at, closed);
            outline.BezierTo(first, second, points[at]);
        }

        if (smooth && closed && points.Count > 2)
        {
            var (first, second) = Controls([.. points, points[0]], points.Count, closed: true);
            outline.BezierTo(first, second, points[0]);
        }

        return outline.Close();
    }

    /// <summary>The one smoothed stretch reaching point <paramref name="at"/> of <paramref name="points"/>.</summary>
    private LayoutShape Smoothed(IReadOnlyList<LayoutPoint> points, int at)
    {
        var outline = Medium.Outline(evenOdd: false);
        outline.Begin(points[at - 1], filled: false, closed: false);
        var (first, second) = Controls(points, at, closed: false);
        outline.BezierTo(first, second, points[at]);
        return outline.Close();
    }

    /// <summary>The Bézier controls of the curve from point <paramref name="at"/> − 1 to <paramref name="at"/>: a sixth of the way along the tangents through their neighbours.</summary>
    private static (LayoutPoint First, LayoutPoint Second) Controls(IReadOnlyList<LayoutPoint> points, int at, bool closed)
    {
        var count = points.Count;
        LayoutPoint Get(int index) => closed ? points[((index % count) + count) % count] : points[Math.Clamp(index, 0, count - 1)];

        var (before, from, to, after) = (Get(at - 2), Get(at - 1), Get(at), Get(at + 1));
        var first = new LayoutPoint(from.X + ((to.X - before.X) / 6), from.Y + ((to.Y - before.Y) / 6));
        var second = new LayoutPoint(to.X - ((after.X - from.X) / 6), to.Y - ((after.Y - from.Y) / 6));
        return (first, second);
    }

    private void Markers(LayoutBuilder into, ChartPlot plot, ChartSeries series, IReadOnlyList<LayoutPoint?> points)
    {
        for (var index = 0; index < points.Count; index++)
        {
            if (points[index] is not { } point) continue;

            var (symbol, size, looks) = ChartMarkers.Of(scene, plot, series, index);
            ChartMarkers.Draw(into, scene, symbol, size, looks, point, scene.SeriesColour(plot, series, index, series.Count));
        }
    }

    private double MarkerSize(ChartPlot plot, ChartSeries series, int index)
    {
        var (symbol, size, _) = ChartMarkers.Of(scene, plot, series, index);
        return symbol == "none" ? 0 : DocxUnits.Dip(size);
    }

    private void DropLines(LayoutBuilder into, List<double?[]> placed, ChartAxisPlace along, ChartAxisPlace values, ChartLooks looks)
    {
        if (scene.Pen(scene.Looks(looks, "dropLine").Line, scene.LinePlaceholder("dropLine")) is not { } pen) return;

        // From each category's highest point down to the axis along the categories.
        var count = placed.Count == 0 ? 0 : placed.Max(points => points.Length);
        for (var index = 0; index < count; index++)
        {
            var top = placed.Select(points => index < points.Length ? points[index] : null).Where(value => value is not null).Select(value => value!.Value).DefaultIfEmpty(double.NaN).Max();
            if (double.IsNaN(top)) continue;

            var place = Place(along, index);
            scene.Rule(into, Point(along, values, place, values.Baseline), Point(along, values, place, top), pen);
        }
    }

    private void HighLowLines(LayoutBuilder into, List<ChartSeries> series, List<double?[]> placed, ChartAxisPlace along, ChartAxisPlace values, ChartLooks looks)
    {
        if (scene.Pen(scene.Looks(looks, "hiLoLine").Line, scene.LinePlaceholder("hiLoLine")) is not { } pen) return;

        var count = series.Count == 0 ? 0 : series.Max(each => each.Count);
        for (var index = 0; index < count; index++)
        {
            var at = placed.Select(points => index < points.Length ? points[index] : null).Where(value => value is not null).Select(value => value!.Value).ToList();
            if (at.Count < 2) continue;

            var place = Place(along, index);
            scene.Rule(into, Point(along, values, place, at.Min()), Point(along, values, place, at.Max()), pen);
        }
    }

    private void UpDownBars(LayoutBuilder into, List<ChartSeries> series, List<double?[]> placed, ChartAxisPlace along, ChartAxisPlace values, ChartUpDownBars bars)
    {
        if (series.Count < 2) return;

        var width = 1 / (1 + (Math.Clamp(bars.GapWidth, 0, 500) / 100));
        var opens = placed[0];
        var closes = placed[^1];
        for (var index = 0; index < Math.Min(opens.Length, closes.Length); index++)
        {
            if (opens[index] is not { } open || closes[index] is not { } close || open == close) continue;

            var place = Place(along, index);
            var rect = new LayoutRect(Point(along, values, place - (width / 2), open), Point(along, values, place + (width / 2), close));
            var (looks, element) = close > open ? (bars.Up, "upBar") : (bars.Down, "downBar");
            scene.Draw(into, Medium.Rectangle(rect), scene.Looks(looks, element), rect, scene.FillPlaceholder(element));
        }
    }

    // ── Areas ─────────────────────────────────────────────────────────────

    private void Areas(LayoutBuilder into, ChartPlot plot, ChartAxisPlace along, ChartAxisPlace values)
    {
        var series = plot.Ordered.ToList();
        if (series.Count == 0) return;

        var count = series.Max(each => each.Count);
        var below = new double[count];
        var baseline = values.Baseline;
        var tops = new List<double[]>();

        foreach (var each in series)
        {
            var top = new double[count];
            for (var index = 0; index < count; index++)
            {
                var value = each.Values?.Number(index) ?? 0;
                if (plot.Stacked)
                {
                    var whole = plot.Percent ? ChartStacks.Whole(plot, index) : 1;
                    top[index] = below[index] + (whole == 0 ? 0 : value / whole);
                }
                else top[index] = value;
            }

            // Upper edge forward, lower edge back: the stack beneath, or the axis.
            var outline = Medium.Outline(evenOdd: false);
            outline.Begin(Point(along, values, Place(along, 0), plot.Stacked ? below[0] : baseline));
            for (var index = 0; index < count; index++) outline.LineTo(Point(along, values, Place(along, index), top[index]));
            for (var index = count - 1; index >= 0; index--) outline.LineTo(Point(along, values, Place(along, index), plot.Stacked ? below[index] : baseline));
            var shape = outline.Close();

            var (looks, colour) = scene.PointLooks(plot, each, -1, 0, "dataPoint");
            scene.Draw(into, shape, looks, shape.Bounds, colour);

            for (var index = 0; index < count; index++)
                if (each.Values?.Number(index) is { } value)
                {
                    var middle = (top[index] + (plot.Stacked ? below[index] : baseline)) / 2;
                    spots.Add(new ChartSpot(plot, each, index, Point(along, values, Place(along, index), middle), null, default, value, plot.Percent ? top[index] - below[index] : null, null, null, 0));
                }

            if (plot.Stacked) below = top;
            tops.Add(top);
            Extras(into, plot, each, along, values);
        }

        if (plot.DropLines is { } drops) DropLines(into, [.. tops.Select(top => top.Select(value => (double?)value).ToArray())], along, values, drops);
    }

    // ── Scatter and bubbles ───────────────────────────────────────────────

    private void Scatter(LayoutBuilder into, ChartPlot plot, ChartAxisPlace along, ChartAxisPlace values)
    {
        foreach (var each in plot.Ordered)
        {
            var placed = new List<LayoutPoint?>();
            for (var index = 0; index < each.Count; index++)
            {
                var y = each.Values?.Number(index) ?? (scene.Chart.BlanksAs == "zero" ? 0 : null);
                placed.Add(ChartStacks.X(each, index) is { } x && y is { } value ? Point(along, values, x, value) : null);
            }

            var smooth = each.Smooth ?? plot.ScatterStyle is "smooth" or "smoothMarker";
            if (plot.ScatterStyle != "none" || each.Looks.Line is not null) Polyline(into, plot, each, placed, smooth, "dataPointLine");
            Markers(into, plot, each, placed);

            for (var index = 0; index < placed.Count; index++)
                if (placed[index] is { } point)
                    spots.Add(new ChartSpot(plot, each, index, point, null, default, each.Values?.Number(index) ?? 0, null, null, null, MarkerSize(plot, each, index)));

            Extras(into, plot, each, along, values);
        }
    }

    private void Bubbles(LayoutBuilder into, ChartPlot plot, ChartAxisPlace along, ChartAxisPlace values)
    {
        var biggest = 0.0;
        foreach (var each in plot.Series)
            for (var index = 0; index < each.Count; index++)
                if (each.Sizes?.Number(index) is { } size && (size > 0 || plot.ShowNegativeBubbles)) biggest = Math.Max(biggest, Math.Abs(size));

        if (biggest <= 0) return;

        // The biggest bubble a quarter of the plot's lesser side across, scaled as the plot says; each other by its area or its width.
        var widest = 0.25 * Math.Min(grid.Plot.Width, grid.Plot.Height) * Math.Clamp(plot.BubbleScale, 0, 300) / 100;

        foreach (var each in plot.Ordered)
            for (var index = 0; index < each.Count; index++)
            {
                if (each.Sizes?.Number(index) is not { } size || (size <= 0 && !plot.ShowNegativeBubbles) || size == 0) continue;
                if (ChartStacks.X(each, index) is not { } x || each.Values?.Number(index) is not { } y) continue;

                var share = Math.Abs(size) / biggest;
                var across = plot.SizeRepresents == "w" ? widest * share : widest * Math.Sqrt(share);
                var centre = Point(along, values, x, y);
                var box = new LayoutRect(centre.X - (across / 2), centre.Y - (across / 2), across, across);

                var (looks, colour) = scene.PointLooks(plot, each, index, each.Count, "dataPoint");
                if (size < 0) looks = looks with { Fill = new DrawingSolidFill(new DrawingColor("schemeClr", "bg1", [])) };

                scene.Draw(into, Medium.Ellipse(centre, across / 2, across / 2), looks, box, colour);
                spots.Add(new ChartSpot(plot, each, index, centre, null, default, y, null, size, null, across));
            }

        foreach (var each in plot.Ordered) Extras(into, plot, each, along, values);
    }

    // ── Stock ─────────────────────────────────────────────────────────────

    private void Stock(LayoutBuilder into, ChartPlot plot, ChartAxisPlace along, ChartAxisPlace values)
    {
        var series = plot.Ordered.ToList();
        var placed = series.Select(each => Enumerable.Range(0, each.Count).Select(index => each.Values?.Number(index)).ToArray()).ToList();

        if (plot.HighLowLines is { } highLow) HighLowLines(into, series, placed, along, values, highLow);
        if (plot.UpDownBars is { } upDown) UpDownBars(into, series, placed, along, values, upDown);

        for (var at = 0; at < series.Count; at++)
        {
            var each = series[at];
            var points = placed[at].Select((value, index) => value is { } v ? Point(along, values, Place(along, index), v) : (LayoutPoint?)null).ToList();

            // A stock chart's series draw no line of their own unless they say so.
            if (each.Looks.Line is not null) Polyline(into, plot, each, points, each.Smooth == true, "dataPointLine");
            Markers(into, plot, each, points);

            for (var index = 0; index < points.Count; index++)
                if (points[index] is { } point && placed[at][index] is { } value)
                    spots.Add(new ChartSpot(plot, each, index, point, null, default, value, null, null, null, MarkerSize(plot, each, index)));
        }
    }

    // ── Surface ───────────────────────────────────────────────────────────

    /// <summary>
    /// A surface seen from above, as a contour: its categories across, its series down, each small piece of the grid between them filled in
    /// the colour of the band its value — worked between the four corners round it — falls in; a wireframe drawn as the grid's lines, each
    /// stretch in its band's colour.
    /// </summary>
    private void Surface(LayoutBuilder into, ChartPlot plot, ChartAxisPlace along, ChartAxisPlace across)
    {
        var bands = ChartSurfaces.Bands(scene, plot);
        var series = plot.Ordered.ToList();
        var columns = series.Count == 0 ? 0 : series.Max(each => each.Count);
        if (bands is null || series.Count < 2 || columns < 2) return;

        double Value(int column, int row) => series[row].Values?.Number(column) ?? 0;
        LayoutPoint Corner(double column, double row) => along.Horizontal
            ? new LayoutPoint(along.At(column), across.At(row))
            : new LayoutPoint(across.At(row), along.At(column));

        if (plot.Wireframe)
        {
            // The grid's lines, each stretch between two corners in the colour of the band its middle falls in.
            void Stretch(LayoutPoint from, LayoutPoint to, double value)
            {
                var band = bands.Of(value);
                if (scene.Pen(bands.Looks(band).Line ?? scene.Style("dataPointWireframe").Looks.Line, bands.Colour(band)) is { } pen) scene.Rule(into, from, to, pen);
            }

            for (var row = 0; row < series.Count; row++)
                for (var column = 0; column + 1 < columns; column++)
                    Stretch(Corner(column, row), Corner(column + 1, row), (Value(column, row) + Value(column + 1, row)) / 2);

            for (var column = 0; column < columns; column++)
                for (var row = 0; row + 1 < series.Count; row++)
                    Stretch(Corner(column, row), Corner(column, row + 1), (Value(column, row) + Value(column, row + 1)) / 2);

            return;
        }

        // Each cell of the grid in pieces about two pixels across, so the bands' edges run smooth.
        var steps = Math.Clamp((int)Math.Ceiling(Math.Max(grid.Plot.Width / (columns - 1), grid.Plot.Height / (series.Count - 1)) / 2), 4, 48);
        for (var row = 0; row + 1 < series.Count; row++)
            for (var column = 0; column + 1 < columns; column++)
            {
                var (v00, v10, v01, v11) = (Value(column, row), Value(column + 1, row), Value(column, row + 1), Value(column + 1, row + 1));

                for (var down = 0; down < steps; down++)
                {
                    // Pieces of one band side by side are drawn as one.
                    var runStart = 0;
                    var runBand = -1;
                    for (var step = 0; step <= steps; step++)
                    {
                        var band = -2;
                        if (step < steps)
                        {
                            var (u, v) = ((step + 0.5) / steps, (down + 0.5) / steps);
                            var value = (v00 * (1 - u) * (1 - v)) + (v10 * u * (1 - v)) + (v01 * (1 - u) * v) + (v11 * u * v);
                            band = bands.Of(value);
                        }

                        if (band == runBand) continue;

                        if (runBand >= 0)
                        {
                            var a = Corner(column + ((double)runStart / steps), row + ((double)down / steps));
                            var b = Corner(column + ((double)step / steps), row + ((double)(down + 1) / steps));
                            var rect = new LayoutRect(a, b);
                            if (scene.Fill(bands.Looks(runBand).Fill, rect, bands.Colour(runBand)) is { } ink)
                                into.Draw(new GeometryMark(Medium.Rectangle(Inflated(rect)), ink, null));
                        }

                        runBand = band;
                        runStart = step;
                    }
                }
            }
    }
    /// <summary>A piece of a surface grown by a hair, so pieces side by side leave no seam between them.</summary>
    private static LayoutRect Inflated(LayoutRect rect) => LayoutRect.Inflate(rect, 0.25, 0.25);

    // ── Trendlines and error bars ─────────────────────────────────────────

    /// <summary>A series' trendlines and error bars, over its points.</summary>
    private void Extras(LayoutBuilder into, ChartPlot plot, ChartSeries series, ChartAxisPlace along, ChartAxisPlace values)
    {
        if (series.ErrorBars.Count > 0) ErrorBars(into, plot, series, along, values);
        foreach (var trendline in series.Trendlines) Trendline(into, plot, series, trendline, along, values);
    }

    private void Trendline(LayoutBuilder into, ChartPlot plot, ChartSeries series, ChartTrendline trendline, ChartAxisPlace along, ChartAxisPlace values)
    {
        // A trendline is fitted to x counted from one along the categories, or to a scatter's x values.
        var points = new List<(double X, double Y)>();
        for (var index = 0; index < series.Count; index++)
        {
            var x = plot.Paired ? ChartStacks.X(series, index) : index + 1;
            if (x is { } across && series.Values?.Number(index) is { } y) points.Add((across, y));
        }

        if (points.Count < 2) return;

        var colour = scene.SeriesColour(plot, series);
        var looks = scene.Looks(trendline.Looks, "trendline");
        if (scene.Pen(looks.Line, scene.LinePlaceholder("trendline", colour)) is not { } pen) return;

        LayoutPoint At(double x, double y) => Point(along, values, plot.Paired ? x : x - 1, y);

        if (trendline.Kind == "movingAvg")
        {
            // The mean of each run of the period's points, from the period's last point on.
            var averaged = new List<LayoutPoint>();
            for (var end = trendline.Period - 1; end < points.Count; end++)
            {
                var mean = 0.0;
                for (var at = end - trendline.Period + 1; at <= end; at++) mean += points[at].Y;
                averaged.Add(At(points[end].X, mean / trendline.Period));
            }

            if (averaged.Count >= 2) into.Draw(new GeometryMark(Path(averaged, smooth: false, closed: false), null, pen.Stroke));
            return;
        }

        if (ChartFit.Of(trendline, points) is not { } fit) return;

        var from = points.Min(point => point.X) - trendline.Backward;
        var to = points.Max(point => point.X) + trendline.Forward;
        var drawn = new List<LayoutPoint>();
        const int Samples = 64;
        for (var at = 0; at <= Samples; at++)
        {
            var x = from + ((to - from) * at / Samples);
            var y = fit.At(x);
            if (double.IsNaN(y) || double.IsInfinity(y)) continue;

            if (values.Values is { } scale) y = Math.Clamp(y, scale.Min - ((scale.Max - scale.Min) * 10), scale.Max + ((scale.Max - scale.Min) * 10));
            drawn.Add(At(x, y));
        }

        if (drawn.Count < 2) return;

        into.Open(DocxPieceKinds.Drawing, null, default, LayoutStops.None, paints: new LayoutPaint(Clip: Medium.Rectangle(grid.Plot)));
        into.Draw(new GeometryMark(Path(drawn, smooth: false, closed: false), null, pen.Stroke));
        into.Covers(grid.Plot);
        into.Close();

        if (!trendline.ShowEquation && !trendline.ShowRSquared) return;

        var lines = new List<string>();
        if (trendline.ShowEquation) lines.Add(fit.Equation);
        if (trendline.ShowRSquared)
            lines.Add("R\u00B2 = " + (trendline.LabelFormat is { Length: > 0 } code && !code.Equals(ChartNumberFormat.General, StringComparison.OrdinalIgnoreCase)
                ? ChartNumberFormat.Format(fit.RSquared, code)
                : ChartFit.Number(fit.RSquared)));

        var font = scene.Font("trendlineLabel", trendline.LabelLook);
        var words = scene.Plain(string.Join("\n", lines), font, double.MaxValue);
        var last = drawn[^1];
        var centre = new LayoutPoint(
            Math.Clamp(last.X - (words.Width / 2), grid.Plot.Left + (words.Width / 2), grid.Plot.Right - (words.Width / 2)),
            Math.Clamp(last.Y - words.Height, grid.Plot.Top + (words.Height / 2), grid.Plot.Bottom - (words.Height / 2)));
        scene.Place(into, words, centre, "l");
    }

    private void ErrorBars(LayoutBuilder into, ChartPlot plot, ChartSeries series, ChartAxisPlace along, ChartAxisPlace values)
    {
        foreach (var bars in series.ErrorBars)
        {
            var looks = scene.Looks(bars.Looks, "errorBar");
            if (scene.Pen(looks.Line, scene.LinePlaceholder("errorBar")) is not { } pen) continue;

            // Bars of standard deviations stand about the series' mean, not each point.
            var aboutMean = bars.ValueType == "stdDev";
            var mean = ChartStacks.Mean(series);
            var cap = DocxUnits.Dip(3.5);

            for (var index = 0; index < series.Count; index++)
            {
                if (series.Values?.Number(index) is not { } y) continue;

                var x = plot.Paired ? ChartStacks.X(series, index) : Place(along, index);
                if (x is not { } across) continue;

                var alongValues = bars.Direction == "x" && plot.Paired;
                var centre = alongValues ? across : y;
                var (minus, plus) = ChartStacks.Error(bars, series, index, centre);
                if (aboutMean && !alongValues) centre = mean;

                LayoutPoint At(double offset) => alongValues ? Point(along, values, centre + offset, y) : Point(along, values, across, centre + offset);

                var low = At(-minus);
                var high = At(plus);
                var start = minus > 0 ? low : At(0);
                var end = plus > 0 ? high : At(0);
                scene.Rule(into, start, end, pen);

                if (bars.NoEndCap) continue;

                // A cap across each end that reaches past the point.
                var upright = Math.Abs(end.X - start.X) < Math.Abs(end.Y - start.Y);
                foreach (var (tip, reaches) in new[] { (low, minus > 0), (high, plus > 0) })
                {
                    if (!reaches) continue;
                    if (upright) scene.Rule(into, new LayoutPoint(tip.X - cap, tip.Y), new LayoutPoint(tip.X + cap, tip.Y), pen);
                    else scene.Rule(into, new LayoutPoint(tip.X, tip.Y - cap), new LayoutPoint(tip.X, tip.Y + cap), pen);
                }
            }
        }
    }
}

/// <summary>
/// The bands a surface chart's values are coloured in: one for each major unit of its value axis, from the least the axis shows to the
/// greatest, each in a colour of the chart's own or as the plot's band formats say.
/// </summary>
internal sealed class ChartSurfaces(ChartScene scene, ChartPlot plot, ChartValueScale scale)
{
    /// <summary>How many bands there are.</summary>
    public int Count { get; } = Math.Clamp((int)Math.Ceiling(((scale.Max - scale.Min) / scale.Major) - 1e-9), 1, 64);

    public ChartValueScale Scale => scale;

    /// <summary>The bands <paramref name="plot"/>'s values fall in, scaled as its value axis says — or null where it has none.</summary>
    public static ChartSurfaces? Bands(ChartScene scene, ChartPlot plot)
    {
        if (plot.AxisIds.Count < 2 || scene.Chart.PlotArea.Axis(plot.AxisIds[1]) is not { } axis) return null;

        var low = double.MaxValue;
        var high = double.MinValue;
        foreach (var series in plot.Series)
            for (var at = 0; at < series.Count; at++)
                if (series.Values?.Number(at) is { } value)
                {
                    low = Math.Min(low, value);
                    high = Math.Max(high, value);
                }

        if (low > high) return null;

        var font = scene.Font("valueAxis", axis.TextLook);
        var scale = ChartValueScale.Of(axis, low, high, scene.Height * 0.6, scene.LineHeight(font), percent: false);
        return new ChartSurfaces(scene, plot, scale);
    }

    /// <summary>The band <paramref name="value"/> falls in.</summary>
    public int Of(double value) => Math.Clamp((int)Math.Floor((value - scale.Min) / scale.Major), 0, Count - 1);

    /// <summary>The colour band <paramref name="band"/> is drawn in where it names none.</summary>
    public uint Colour(int band) => scene.Colour(scene.Chart.Palette.Color(band, Count)) ?? 0xFF4472C4;

    /// <summary>How band <paramref name="band"/> looks: as the plot's band formats say, over a fill of its colour.</summary>
    public ChartLooks Looks(int band)
    {
        var own = plot.Bands.FirstOrDefault(format => format.Index == band)?.Looks ?? ChartLooks.None;
        return own.Over(scene.Style("dataPoint").Looks);
    }

    /// <summary>The range band <paramref name="band"/> stands for, as a legend writes it.</summary>
    public string Range(int band, string code, bool date1904)
    {
        var from = scale.Min + (band * scale.Major);
        return ChartNumberFormat.Format(from, code, date1904) + "-" + ChartNumberFormat.Format(from + scale.Major, code, date1904);
    }
}
