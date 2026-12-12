using Nexaflow.Markdown.Docx.Charts;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Charts;

/// <summary>
/// Draws the plots that stand round a centre, as Office draws them: a pie's slices from its first slice's angle clockwise, each as big as its
/// share and pulled out as far as it says; a doughnut's rings, a series to a ring; a pie of a pie or a bar of a pie, its last slices taken
/// out into a second plot; and a radar's series round its spokes, with its web of gridlines and its labels.
/// </summary>
internal sealed class ChartRounds(ChartScene scene, List<ChartSpot> spots)
{
    private ILayoutMedium Medium => scene.Medium;

    /// <summary>How far outside labels stand from a pie, and how much room they leave.</summary>
    private static readonly double Room = DocxUnits.Dip(4);

    /// <summary>Draws <paramref name="plot"/> — a pie, a doughnut or a pie of a pie — in <paramref name="box"/>.</summary>
    public void Draw(LayoutBuilder into, ChartPlot plot, LayoutRect box)
    {
        switch (plot.Kind)
        {
            case "doughnut":
                Doughnut(into, plot, box);
                break;
            case "ofPie":
                OfPie(into, plot, box);
                break;
            default:
                Pie(into, plot, box);
                break;
        }
    }

    /// <summary>A slice between <paramref name="inner"/> and <paramref name="outer"/> from <paramref name="from"/> sweeping <paramref name="sweep"/> degrees clockwise.</summary>
    public LayoutShape Wedge(LayoutPoint centre, double inner, double outer, double from, double sweep)
    {
        LayoutPoint On(double radius, double degrees)
        {
            var radians = degrees * Math.PI / 180;
            return new LayoutPoint(centre.X + (radius * Math.Cos(radians)), centre.Y + (radius * Math.Sin(radians)));
        }

        if (sweep >= 359.999)
        {
            var whole = Medium.Ellipse(centre, outer, outer);
            return inner <= 0 ? whole : Medium.Combine(whole, Medium.Ellipse(centre, inner, inner), ShapeCombine.Exclude);
        }

        var outline = Medium.Outline(evenOdd: false);
        var large = sweep > 180;
        if (inner <= 0)
        {
            outline.Begin(centre);
            outline.LineTo(On(outer, from));
        }
        else
        {
            outline.Begin(On(inner, from));
            outline.LineTo(On(outer, from));
        }

        outline.ArcTo(On(outer, from + sweep), outer, outer, 0, large, clockwise: true);
        if (inner > 0)
        {
            outline.LineTo(On(inner, from + sweep));
            outline.ArcTo(On(inner, from), inner, inner, 0, large, clockwise: false);
        }

        return outline.Close();
    }

    /// <summary>The looks a pie's point takes: its own over its series' over the style's — with a fine line in the background's colour between slices where none says otherwise.</summary>
    private (ChartLooks Looks, uint Colour) SliceLooks(ChartPlot plot, ChartSeries series, int index, int count)
    {
        var (looks, colour) = scene.PointLooks(plot, series, index, count, "dataPoint");
        if (looks.Line is null && !scene.Chart.Sheet.Written)
            looks = looks with { Line = new DrawingLine(0.75, new DrawingSolidFill(new DrawingColor("schemeClr", "lt1", [])), null, null, null, "round", null, null, null) };

        return (looks, colour);
    }

    /// <summary>The values a pie draws: each point's, nought for a blank, a value below nought drawn as its size.</summary>
    private static double[] Values(ChartSeries series) =>
            [.. Enumerable.Range(0, series.Count).Select(index => Math.Min(Math.Abs(series.Values?.Number(index) ?? 0), Largest))];

        /// <summary>The greatest value a pie takes as it is: enough of them still add up to a number.</summary>
        private const double Largest = 1e300;

    /// <summary>How far a pie's labels standing outside it take from its radius.</summary>
    private double LabelRoom(ChartPlot plot, ChartSeries series)
    {
        var settings = ChartLabelling.SettingsOf(plot, series, -1);
        if (!settings.Says || settings.Position is not (null or "outEnd" or "bestFit")) return 0;

        var font = scene.Font("dataLabel", settings.TextLook);
        return (scene.LineHeight(font) * (settings.Position == "outEnd" ? 2 : 1.4)) + Room;
    }

    private void Pie(LayoutBuilder into, ChartPlot plot, LayoutRect box)
    {
        if (plot.Ordered.FirstOrDefault() is not { } series) return;

        var values = Values(series);
        var total = values.Sum();
        if (total <= 0) return;

        var explosion = Math.Max(series.Explosion, series.Points.Select(point => point.Explosion ?? 0).DefaultIfEmpty(0).Max()) / 100;
        var radius = Math.Max(4, ((Math.Min(box.Width, box.Height) / 2) - LabelRoom(plot, series)) / (1 + explosion));
        var centre = new LayoutPoint(box.X + (box.Width / 2), box.Y + (box.Height / 2));

        var from = plot.FirstSliceAngle - 90;
        for (var index = 0; index < values.Length; index++)
        {
            var sweep = values[index] / total * 360;
            if (sweep <= 0) continue;

            var pulled = (series.Point(index)?.Explosion ?? series.Explosion) / 100 * radius;
            var middle = (from + (sweep / 2)) * Math.PI / 180;
            var at = new LayoutPoint(centre.X + (pulled * Math.Cos(middle)), centre.Y + (pulled * Math.Sin(middle)));

            var (looks, colour) = SliceLooks(plot, series, index, values.Length);
            var wedge = Wedge(at, 0, radius, from, sweep);
            scene.Draw(into, wedge, looks, new LayoutRect(at.X - radius, at.Y - radius, radius * 2, radius * 2), colour);

            spots.Add(new ChartSpot(plot, series, index, at, null, default, series.Values?.Number(index) ?? 0, values[index] / total, null,
                new ChartSlice(at, 0, radius, from, sweep), 0));
            from += sweep;
        }
    }

    private void Doughnut(LayoutBuilder into, ChartPlot plot, LayoutRect box)
    {
        var series = plot.Ordered.ToList();
        if (series.Count == 0) return;

        var outer = series[^1];
        var explosion = Math.Max(outer.Explosion, outer.Points.Select(point => point.Explosion ?? 0).DefaultIfEmpty(0).Max()) / 100;
        var radius = Math.Max(4, ((Math.Min(box.Width, box.Height) / 2) - LabelRoom(plot, outer)) / (1 + explosion));
        var hole = radius * Math.Clamp(plot.HoleSize, 10, 90) / 100;
        var ring = (radius - hole) / series.Count;
        var centre = new LayoutPoint(box.X + (box.Width / 2), box.Y + (box.Height / 2));

        // The first series the innermost ring, each after it a ring further out; only the outermost pulls its slices out.
        for (var at = 0; at < series.Count; at++)
        {
            var each = series[at];
            var values = Values(each);
            var total = values.Sum();
            if (total <= 0) continue;

            var inner = hole + (at * ring);
            var from = plot.FirstSliceAngle - 90;
            for (var index = 0; index < values.Length; index++)
            {
                var sweep = values[index] / total * 360;
                if (sweep <= 0) continue;

                var pulled = at == series.Count - 1 ? (each.Point(index)?.Explosion ?? each.Explosion) / 100 * radius : 0;
                var middle = (from + (sweep / 2)) * Math.PI / 180;
                var origin = new LayoutPoint(centre.X + (pulled * Math.Cos(middle)), centre.Y + (pulled * Math.Sin(middle)));

                var (looks, colour) = SliceLooks(plot, each, index, values.Length);
                scene.Draw(into, Wedge(origin, inner, inner + ring, from, sweep), looks, new LayoutRect(origin.X - radius, origin.Y - radius, radius * 2, radius * 2), colour);

                spots.Add(new ChartSpot(plot, each, index, origin, null, default, each.Values?.Number(index) ?? 0, values[index] / total, null,
                    new ChartSlice(origin, inner, inner + ring, from, sweep), 0));
                from += sweep;
            }
        }
    }

    /// <summary>
    /// A pie whose last slices — as many as its split says, or those below the value or share it names, or those it lists — are taken out
    /// into a second pie, or a bar, beside it: the first pie's slice for them all standing at three o'clock, lines from its edges to the second.
    /// </summary>
    private void OfPie(LayoutBuilder into, ChartPlot plot, LayoutRect box)
    {
        if (plot.Ordered.FirstOrDefault() is not { } series || plot.OfPie is not { } split) return;

        var values = Values(series);
        var total = values.Sum();
        if (total <= 0 || values.Length == 0) return;

        var second = Second(split, values, total);
        var firstIndices = Enumerable.Range(0, values.Length).Where(index => !second.Contains(index)).ToList();
        var secondIndices = Enumerable.Range(0, values.Length).Where(second.Contains).ToList();
        var other = secondIndices.Sum(index => values[index]);

        // The two plots side by side across the box, the second its share of the first's size, the gap between them its share of the second's.
        var ratio = Math.Clamp(split.SecondSize, 5, 200) / 100;
        var gap = Math.Clamp(split.GapWidth, 0, 500) / 100;
        var room = LabelRoom(plot, series);
        var across = (box.Width - (4 * room)) / (2 + (2 * ratio) + (gap * ratio * 2));
        var radius = Math.Max(4, Math.Min(across, (box.Height / 2) - room));
        var secondRadius = radius * ratio;
        var spread = (radius * 2) + (gap * secondRadius * 2) + (secondRadius * 2);
        var left = box.X + ((box.Width - spread) / 2);
        var centre = new LayoutPoint(left + radius, box.Y + (box.Height / 2));
        var secondCentre = new LayoutPoint(left + spread - secondRadius, centre.Y);

        // The first pie: its own slices, then the slice standing for the second plot, centred on three o'clock.
        var otherSweep = other / total * 360;
        var from = otherSweep / 2;
        foreach (var index in firstIndices)
        {
            var sweep = values[index] / total * 360;
            if (sweep <= 0) continue;

            var (looks, colour) = SliceLooks(plot, series, index, values.Length + 1);
            scene.Draw(into, Wedge(centre, 0, radius, from, sweep), looks, new LayoutRect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2), colour);
            spots.Add(new ChartSpot(plot, series, index, centre, null, default, series.Values?.Number(index) ?? 0, values[index] / total, null,
                new ChartSlice(centre, 0, radius, from, sweep), 0));
            from += sweep;
        }

        if (otherSweep <= 0) return;

        var otherColour = scene.SeriesColour(plot, series, values.Length, values.Length + 1);
        var otherLooks = SliceLooks(plot, series, values.Length, values.Length + 1).Looks;
        scene.Draw(into, Wedge(centre, 0, radius, -otherSweep / 2, otherSweep), otherLooks, new LayoutRect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2), otherColour);

        var top = new LayoutPoint(centre.X + (radius * Math.Cos(-otherSweep / 2 * Math.PI / 180)), centre.Y + (radius * Math.Sin(-otherSweep / 2 * Math.PI / 180)));
        var bottom = new LayoutPoint(top.X, (2 * centre.Y) - top.Y);
        LayoutPoint secondTop, secondBottom;

        if (split.Type == "bar")
        {
            // A bar of the taken slices, stacked from the bottom, as tall as the second plot is across and a third as wide.
            var height = secondRadius * 2;
            var width = height / 3;
            var x = secondCentre.X - (width / 2);
            var y = secondCentre.Y + (height / 2);
            foreach (var index in secondIndices)
            {
                var tall = values[index] / other * height;
                var rect = new LayoutRect(x, y - tall, width, tall);
                var (looks, colour) = SliceLooks(plot, series, index, values.Length + 1);
                scene.Draw(into, Medium.Rectangle(rect), looks, rect, colour);
                spots.Add(new ChartSpot(plot, series, index, new LayoutPoint(rect.X + (width / 2), rect.Y + (tall / 2)), rect, new LayoutVector(0, -1),
                    series.Values?.Number(index) ?? 0, values[index] / total, null, null, 0));
                y -= tall;
            }

            secondTop = new LayoutPoint(x, secondCentre.Y - (height / 2));
            secondBottom = new LayoutPoint(x, secondCentre.Y + (height / 2));
        }
        else
        {
            var secondFrom = 180 - (360 * (secondIndices.Count > 0 ? values[secondIndices[0]] / other : 0) / 2);
            foreach (var index in secondIndices)
            {
                var sweep = values[index] / other * 360;
                if (sweep <= 0) continue;

                var (looks, colour) = SliceLooks(plot, series, index, values.Length + 1);
                scene.Draw(into, Wedge(secondCentre, 0, secondRadius, secondFrom, sweep), looks,
                    new LayoutRect(secondCentre.X - secondRadius, secondCentre.Y - secondRadius, secondRadius * 2, secondRadius * 2), colour);
                spots.Add(new ChartSpot(plot, series, index, secondCentre, null, default, series.Values?.Number(index) ?? 0, values[index] / total, null,
                    new ChartSlice(secondCentre, 0, secondRadius, secondFrom, sweep), 0));
                secondFrom += sweep;
            }

            secondTop = new LayoutPoint(secondCentre.X, secondCentre.Y - secondRadius);
            secondBottom = new LayoutPoint(secondCentre.X, secondCentre.Y + secondRadius);
        }

        var lines = scene.Looks(plot.SeriesLines, "seriesLine");
        if (scene.Pen(lines.Line, scene.LinePlaceholder("seriesLine")) is { } pen)
        {
            scene.Rule(into, top, secondTop, pen);
            scene.Rule(into, bottom, secondBottom, pen);
        }
    }

    /// <summary>Which points a pie of a pie takes into its second plot.</summary>
    private static HashSet<int> Second(ChartOfPie split, double[] values, double total)
    {
        var count = values.Length;
        switch (split.SplitType)
        {
            case "cust":
                return [.. split.Custom.Where(index => index < count)];

            case "val":
                var below = split.SplitPosition ?? 0;
                return [.. Enumerable.Range(0, count).Where(index => values[index] < below)];

            case "percent":
                var share = split.SplitPosition ?? 0;
                return [.. Enumerable.Range(0, count).Where(index => values[index] / total * 100 < share)];

            default:
                // By position — the last points, as many as it says; where it says nothing, a third of them, at least one.
                var last = (int)Math.Round(split.SplitPosition ?? Math.Max(1, Math.Round(count / 3.0)));
                last = Math.Clamp(last, 0, Math.Max(0, count - 1));
                return [.. Enumerable.Range(count - last, last)];
        }
    }

    // ── Radar ─────────────────────────────────────────────────────────────

    /// <summary>
    /// A radar (<c>c:radarChart</c>): its categories round its spokes clockwise from the top, its values out from the centre as its value axis
    /// scales them, a web of gridlines at each major unit, its series as lines round it — filled, or with markers, as its style says.
    /// </summary>
    public void Radar(LayoutBuilder into, ChartPlot plot, LayoutRect box)
    {
        var area = scene.Chart.PlotArea;
        var categoryAxis = plot.AxisIds.Count > 0 ? area.Axis(plot.AxisIds[0]) : null;
        var valueAxis = plot.AxisIds.Count > 1 ? area.Axis(plot.AxisIds[1]) : null;
        var series = plot.Ordered.ToList();
        var count = series.Count == 0 ? 0 : series.Max(each => each.Count);
        if (count < 1 || valueAxis is null) return;

        var categories = series.Select(each => each.Categories).FirstOrDefault(data => data is not null);
        var labelFont = scene.Font("categoryAxis", categoryAxis?.TextLook);
        var labels = Enumerable.Range(0, count).Select(index =>
        {
            var text = categories?.Numeric == true && categories.Number(index) is { } number
                ? ChartNumberFormat.Format(number, categories.FormatOf(index), scene.Chart.Date1904)
                : categories?.Text(index) ?? (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return scene.Plain(text, labelFont, Math.Max(box.Width / 4, 24));
        }).ToList();

        var showLabels = categoryAxis is { Deleted: false, LabelPosition: not "none" };
        var reach = showLabels ? labels.Max(label => Math.Max(label.Width, label.Height)) + Room : 0;
        var radius = Math.Max(4, (Math.Min(box.Width, box.Height) / 2) - reach);
        var centre = new LayoutPoint(box.X + (box.Width / 2), box.Y + (box.Height / 2));

        var low = double.MaxValue;
        var high = double.MinValue;
        foreach (var each in series)
            for (var index = 0; index < each.Count; index++)
                if (each.Values?.Number(index) is { } value)
                {
                    low = Math.Min(low, value);
                    high = Math.Max(high, value);
                }

        if (low > high) (low, high) = (0, 0);

        var valueFont = scene.Font("valueAxis", valueAxis.TextLook);
        var scale = ChartValueScale.Of(valueAxis, low, high, radius, scene.LineHeight(valueFont), percent: false);

        double Angle(int index) => (-90 + (index * 360.0 / count)) * Math.PI / 180;
        LayoutPoint At(int index, double value)
        {
            var distance = Math.Clamp(scale.Share(value), 0, 1) * radius;
            return new LayoutPoint(centre.X + (distance * Math.Cos(Angle(index))), centre.Y + (distance * Math.Sin(Angle(index))));
        }

        LayoutShape Web(double value)
        {
            var outline = Medium.Outline(evenOdd: false);
            outline.Begin(At(0, value), filled: false, closed: true);
            for (var index = 1; index < count; index++) outline.LineTo(At(index, value));
            return outline.Close();
        }

        // The web: a ring at each major unit, a spoke to each category.
        scene.Draw(into, Web(scale.Max), scene.Looks(area.Looks, "plotArea") with { Line = null }, box, null);
        if (valueAxis.MajorGridlines is { } rings && scene.Pen(scene.Looks(rings, "gridlineMajor").Line, scene.LinePlaceholder("gridlineMajor")) is { } ringPen)
            foreach (var value in scale.MajorTicks()) into.Draw(new GeometryMark(Web(value), null, ringPen.Stroke));

        if (categoryAxis?.MajorGridlines is { } spokes && scene.Pen(scene.Looks(spokes, "gridlineMajor").Line, scene.LinePlaceholder("gridlineMajor")) is { } spokePen)
            for (var index = 0; index < count; index++) scene.Rule(into, centre, At(index, scale.Max), spokePen);

        // The category axis' line round the web's rim.
        if (categoryAxis is { Deleted: false } && scene.Pen(scene.Looks(categoryAxis.Looks, "categoryAxis").Line, scene.LinePlaceholder("categoryAxis")) is { } rimPen)
            into.Draw(new GeometryMark(Web(scale.Max), null, rimPen.Stroke));

        // The series: closed lines, or filled.
        foreach (var each in series)
        {
            var points = new List<LayoutPoint>();
            var marks = new List<(int Index, LayoutPoint Point)>();
            for (var index = 0; index < count; index++)
            {
                var value = each.Values?.Number(index) ?? (scene.Chart.BlanksAs == "zero" || plot.RadarStyle == "filled" ? 0 : null);
                if (value is not { } number) continue;

                var point = At(index, number);
                points.Add(point);
                marks.Add((index, point));
                spots.Add(new ChartSpot(plot, each, index, point, null, default, number, null, null, null, 0));
            }

            if (points.Count < 2) continue;

            var outline = Medium.Outline(evenOdd: false);
            outline.Begin(points[0], filled: plot.RadarStyle == "filled", closed: true);
            for (var at = 1; at < points.Count; at++) outline.LineTo(points[at]);
            var shape = outline.Close();

            var (looks, colour) = scene.PointLooks(plot, each, -1, 0, plot.RadarStyle == "filled" ? "dataPoint" : "dataPointLine");
            if (plot.RadarStyle == "filled") scene.Draw(into, shape, looks, shape.Bounds, colour);
            else if (scene.Pen(looks.Line, scene.LinePlaceholder("dataPointLine", colour)) is { } pen) into.Draw(new GeometryMark(shape, null, pen.Stroke));

            foreach (var (index, point) in marks)
            {
                var (symbol, size, markerLooks) = ChartMarkers.Of(scene, plot, each, index);
                ChartMarkers.Draw(into, scene, symbol, size, markerLooks, point, scene.SeriesColour(plot, each, index, each.Count));
            }
        }

        // The value axis up the first spoke, its labels to its left.
        if (!valueAxis.Deleted)
        {
            if (scene.Pen(scene.Looks(valueAxis.Looks, "valueAxis").Line, scene.LinePlaceholder("valueAxis")) is { } axisPen)
                scene.Rule(into, centre, At(0, scale.Max), axisPen);

            if (valueAxis.LabelPosition != "none")
            {
                var code = !valueAxis.SourceLinked && valueAxis.FormatCode is { Length: > 0 } own ? own
                         : series.FirstOrDefault()?.Values?.FormatCode ?? ChartNumberFormat.General;
                foreach (var value in scale.MajorTicks())
                {
                    var words = scene.Plain(ChartNumberFormat.Format(value / (valueAxis.DisplayUnit ?? 1), code, scene.Chart.Date1904), valueFont, double.MaxValue);
                    var point = At(0, value);
                    scene.Place(into, words, new LayoutPoint(point.X - Room - (words.Width / 2), point.Y), "r");
                }
            }
        }

        // Each category's label beyond the rim, standing out from it the way its spoke runs.
        if (!showLabels) return;

        for (var index = 0; index < count; index++)
        {
            var words = labels[index];
            var (cos, sin) = (Math.Cos(Angle(index)), Math.Sin(Angle(index)));
            var rim = new LayoutPoint(centre.X + ((radius + Room) * cos), centre.Y + ((radius + Room) * sin));
            scene.Place(into, words, new LayoutPoint(rim.X + (cos * words.Width / 2), rim.Y + (sin * words.Height / 2)));
        }
    }
}
