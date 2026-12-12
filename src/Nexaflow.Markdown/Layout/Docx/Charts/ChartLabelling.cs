using Nexaflow.Markdown.Docx.Charts;

namespace Nexaflow.Markdown.Layout.Docx.Charts;

/// <summary>
/// Draws a chart's data labels (21.2.2.47 <c>c:dLbls</c>) where its points were drawn: what each says — its series' name, its category, its
/// value, its share, its bubble's size, apart by the separator — or the words written for it, in the number format it is linked to or names,
/// placed against its point, its bar or its slice as its position says, or as Office places it for the plot's kind where it says none.
/// </summary>
internal sealed class ChartLabelling(ChartScene scene)
{
    /// <summary>How far a label stands from what it labels.</summary>
    private static readonly double Gap = DocxUnits.Dip(3);

    /// <summary>The settings a point's label takes: its own over its series' over its plot's.</summary>
    public static ChartLabelSettings SettingsOf(ChartPlot plot, ChartSeries series, int index)
    {
        var own = index >= 0 ? series.Labels?.Points.FirstOrDefault(label => label.Index == index)?.Settings : null;
        var settings = (own ?? ChartLabelSettings.None).Over(series.Labels?.Settings).Over(plot.Labels?.Settings);
        return settings;
    }

    /// <summary>Draws the label of every point noted that has one.</summary>
    public void Draw(LayoutBuilder into, IReadOnlyList<ChartSpot> spots)
    {
        foreach (var spot in spots)
        {
            var settings = SettingsOf(spot.Plot, spot.Series, spot.Index);
            var written = spot.Series.Labels?.Points.FirstOrDefault(label => label.Index == spot.Index);
            if (settings.Deleted == true || (!settings.Says && written?.Text is null)) continue;

            var font = scene.Font("dataLabel", settings.TextLook);
            var room = Math.Max(scene.Width / 5, DocxUnits.Dip(48));
            var words = written?.Text is { } text ? scene.Words(text, string.Empty, font, room, font.Rotation ?? 0) : scene.Plain(Said(spot, settings), font, room, font.Rotation ?? 0);
            if (words.Empty) continue;

            // A legend key before the words, where the label shows one.
            var key = settings.ShowLegendKey == true ? scene.LineHeight(font) * 0.6 : 0;
            var keyGap = key > 0 ? DocxUnits.Dip(3) : 0;
            var (width, height) = words.Turned;
            var whole = (Width: width + key + keyGap, Height: height);

            var centre = Centre(spot, settings.Position ?? Usual(spot.Plot), whole);
            if (written?.Layout is { } manual)
            {
                var (x, y, _, _) = manual.Placed(centre.X - (whole.Width / 2), centre.Y - (whole.Height / 2), whole.Width, whole.Height, scene.Width, scene.Height);
                centre = new LayoutPoint(x + (whole.Width / 2), y + (whole.Height / 2));
            }

            var box = new LayoutRect(centre.X - (whole.Width / 2), centre.Y - (whole.Height / 2), whole.Width, whole.Height);
            var looks = scene.Looks(settings.Looks, "dataLabel");
            if (looks.Fill is not null || looks.Line is not null)
                scene.Draw(into, scene.Medium.Rectangle(LayoutRect.Inflate(box, DocxUnits.Dip(2), DocxUnits.Dip(1))), looks, box, null);

            if (key > 0)
            {
                var (keyLooks, colour) = scene.PointLooks(spot.Plot, spot.Series, spot.Index, spot.Series.Count, spot.Plot.Kind is "line" or "scatter" or "radar" ? "dataPointLine" : "dataPoint");
                var square = new LayoutRect(box.X, centre.Y - (key / 2), key, key);
                if (spot.Plot.Kind is "line" or "scatter" or "radar")
                {
                    if (scene.Pen(keyLooks.Line, scene.LinePlaceholder("dataPointLine", colour)) is { } pen)
                        scene.Rule(into, new LayoutPoint(square.Left, centre.Y), new LayoutPoint(square.Right, centre.Y), pen);
                }
                else scene.Draw(into, scene.Medium.Rectangle(square), keyLooks, square, colour);
            }

            scene.Place(into, words, new LayoutPoint(box.X + key + keyGap + (width / 2), centre.Y));
        }
    }

    /// <summary>Where Office places a plot's labels where they say nothing.</summary>
    private static string Usual(ChartPlot plot) => plot.Kind switch
    {
        "bar" => plot.Stacked ? "ctr" : "outEnd",
        "line" or "scatter" or "radar" or "stock" => "r",
        "pie" or "ofPie" => "bestFit",
        _ => "ctr",
    };

    /// <summary>What a label says: the parts it shows, in Office's order, apart by its separator.</summary>
    private string Said(ChartSpot spot, ChartLabelSettings settings)
    {
        var parts = new List<string>();
        var series = spot.Series;
        var date1904 = scene.Chart.Date1904;

        if (settings.ShowSeries == true) parts.Add(series.Name?.Plain is { Length: > 0 } name ? name : $"Series{series.Index + 1}");

        if (settings.ShowCategory == true)
        {
            var categories = series.Categories;
            parts.Add(spot.Plot.Paired
                ? ChartNumberFormat.Format(ChartStacks.X(series, spot.Index) ?? spot.Index + 1, categories?.FormatOf(spot.Index), date1904)
                : categories?.Numeric == true && categories.Number(spot.Index) is { } number
                    ? ChartNumberFormat.Format(number, categories.FormatOf(spot.Index), date1904)
                    : categories?.Text(spot.Index) ?? (spot.Index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        if (settings.ShowValue == true)
        {
            var code = settings.SourceLinked != false || settings.FormatCode is not { Length: > 0 } ? series.Values?.FormatOf(spot.Index) : settings.FormatCode;
            parts.Add(ChartNumberFormat.Format(spot.Value, code ?? ChartNumberFormat.General, date1904));
        }

        if (settings.ShowPercent == true && spot.Share is { } share)
        {
            var code = settings.FormatCode is { Length: > 0 } own && own.Contains('%') && settings.SourceLinked == false ? own : "0%";
            parts.Add(ChartNumberFormat.Format(share, code, date1904));
        }

        if (settings.ShowBubbleSize == true && spot.Size is { } size)
            parts.Add(ChartNumberFormat.Format(size, series.Sizes?.FormatOf(spot.Index) ?? ChartNumberFormat.General, date1904));

        return string.Join(settings.Separator ?? ", ", parts);
    }

    /// <summary>The centre of a label <paramref name="size"/> big standing at <paramref name="position"/> against what <paramref name="spot"/> drew.</summary>
    private static LayoutPoint Centre(ChartSpot spot, string position, (double Width, double Height) size)
    {
        var (width, height) = size;

        if (spot.Slice is { } slice)
        {
            var (cos, sin) = (Math.Cos(slice.Middle), Math.Sin(slice.Middle));
            var inside = slice.Inner + ((slice.Outer - slice.Inner) / 2);
            var radial = (Math.Abs(cos) * width / 2) + (Math.Abs(sin) * height / 2);

            var distance = position switch
            {
                "ctr" => inside,
                "inEnd" => slice.Outer - radial - Gap,
                "inBase" => slice.Inner + radial + Gap,
                "outEnd" => slice.Outer + radial + Gap,
                _ => Fits(slice, width, height) ? slice.Inner + ((slice.Outer - slice.Inner) * (slice.Inner > 0 ? 0.5 : 0.62)) : slice.Outer + radial + Gap,
            };

            return new LayoutPoint(slice.Centre.X + (distance * cos), slice.Centre.Y + (distance * sin));
        }

        if (spot.Bar is { } bar)
        {
            var growth = spot.Growth;
            var reach = (Math.Abs(growth.X) * width / 2) + (Math.Abs(growth.Y) * height / 2);
            var middle = new LayoutPoint(bar.X + (bar.Width / 2), bar.Y + (bar.Height / 2));
            var length = Math.Abs(growth.X) * bar.Width + Math.Abs(growth.Y) * bar.Height;
            var end = new LayoutPoint(middle.X + (growth.X * length / 2), middle.Y + (growth.Y * length / 2));
            var start = new LayoutPoint(middle.X - (growth.X * length / 2), middle.Y - (growth.Y * length / 2));

            return position switch
            {
                "ctr" or "bestFit" => middle,
                "inEnd" => new LayoutPoint(end.X - (growth.X * (reach + Gap)), end.Y - (growth.Y * (reach + Gap))),
                "inBase" => new LayoutPoint(start.X + (growth.X * (reach + Gap)), start.Y + (growth.Y * (reach + Gap))),
                _ => new LayoutPoint(end.X + (growth.X * (reach + Gap)), end.Y + (growth.Y * (reach + Gap))),
            };
        }

        var marker = spot.MarkerSize / 2;
        return position switch
        {
            "t" => new LayoutPoint(spot.At.X, spot.At.Y - marker - Gap - (height / 2)),
            "b" => new LayoutPoint(spot.At.X, spot.At.Y + marker + Gap + (height / 2)),
            "l" => new LayoutPoint(spot.At.X - marker - Gap - (width / 2), spot.At.Y),
            "r" => new LayoutPoint(spot.At.X + marker + Gap + (width / 2), spot.At.Y),
            _ => spot.At,
        };
    }

    /// <summary>Whether a label fits inside a slice: its corners within the slice's ring at the slice's middle, and across its sweep.</summary>
    private static bool Fits(ChartSlice slice, double width, double height)
    {
        var depth = slice.Outer - slice.Inner;
        var radius = slice.Inner + (depth * (slice.Inner > 0 ? 0.5 : 0.62));
        var chord = 2 * radius * Math.Sin(Math.Min(slice.Sweep, 180) * Math.PI / 360);
        var diagonal = Math.Sqrt((width * width) + (height * height));
        return diagonal < depth * 0.9 && Math.Max(width, height) < chord;
    }
}
