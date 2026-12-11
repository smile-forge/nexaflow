using Nexaflow.Markdown.Docx.Charts;

namespace Nexaflow.Markdown.Layout.Docx.Charts;

/// <summary>
/// One axis as placed: what it says, which way it runs, its scale, the categories it shows, the axis it crosses, the plot it measures, and
/// its labels as set.
/// </summary>
internal sealed class ChartAxisPlace(ChartAxis axis, bool horizontal)
{
    public ChartAxis Axis { get; } = axis;

    /// <summary>Whether it runs across the page — at the plot's top or bottom.</summary>
    public bool Horizontal { get; } = horizontal;

    /// <summary>The plots drawn against it.</summary>
    public List<ChartPlot> Plots { get; } = [];

    public ChartScale Scale { get; set; } = new ChartCategoryScale(1, true, false, null, null);

    /// <summary>The categories it shows, for a category axis.</summary>
    public ChartData? Categories { get; set; }

    /// <summary>The axis it crosses, or null where there is none.</summary>
    public ChartAxisPlace? Crossing { get; set; }

    /// <summary>The rectangle its plot is drawn in.</summary>
    public LayoutRect Plot { get; set; }

    /// <summary>Its labels as set: where each stands along it, as a share, and its words.</summary>
    public List<(double Share, ChartWords Words)> Labels { get; } = [];

    /// <summary>How far its labels reach out from it, across it.</summary>
    public double LabelDepth { get; set; }

    /// <summary>Its title as set, or null.</summary>
    public ChartWords? Title { get; set; }

    /// <summary>The label naming the unit its numbers are shown in, or null.</summary>
    public ChartWords? UnitLabel { get; set; }

    /// <summary>Its outer category levels' labels, each with the share it starts and ends at, innermost level first.</summary>
    public List<List<(double From, double To, ChartWords Words)>> Levels { get; } = [];

    public ChartValueScale? Values => Scale as ChartValueScale;

    public ChartCategoryScale? Places => Scale as ChartCategoryScale;

    /// <summary>The coordinate across the page (for an axis running across) or down it at which share <paramref name="share"/> stands.</summary>
    public double Coordinate(double share) => Horizontal ? Plot.Left + (share * Plot.Width) : Plot.Bottom - (share * Plot.Height);

    /// <summary>The coordinate at which <paramref name="at"/> — a value, or a category's place — stands.</summary>
    public double At(double at) => Coordinate(Scale.Share(at));

    /// <summary>How long it is.</summary>
    public double Length => Horizontal ? Plot.Width : Plot.Height;

    /// <summary>
    /// The value or place on this axis where <paramref name="other"/> crosses it, as the other says: nought kept within the scale, its least,
    /// its greatest, or where it names — for a category axis, the edge before the category it names.
    /// </summary>
    public double CrossShare(ChartAxis other)
    {
        switch (Scale)
        {
            case ChartValueScale values:
                var value = other.Crosses switch
                {
                    "min" => values.Min,
                    "max" => values.Max,
                    "at" => values.Within(other.CrossesAt ?? 0),
                    _ => values.LogBase is not null ? values.Min : values.Within(0),
                };
                return Scale.Share(value);

            case ChartCategoryScale places:
                return other.Crosses switch
                {
                    "max" => places.Reversed ? 0 : 1,
                    "at" => places.Edge((other.CrossesAt ?? 1) - 1),
                    _ => places.Reversed ? 1 : 0,
                };

            default:
                return 0;
        }
    }

    /// <summary>The value bars and areas grow from: where the axis along the categories crosses this one.</summary>
    public double Baseline
    {
        get
        {
            if (Values is not { } values) return 0;
            if (Crossing?.Axis is not { } other) return values.LogBase is not null ? values.Min : values.Within(0);

            return other.Crosses switch
            {
                "min" => values.Min,
                "max" => values.Max,
                "at" => values.Within(other.CrossesAt ?? 0),
                _ => values.LogBase is not null ? values.Min : values.Within(0),
            };
        }
    }
}

/// <summary>
/// The plot area of a chart drawn against axes: its axes, placed and scaled, the rectangle its data is drawn in once their labels and titles
/// have room — or as the chart places it by hand — and its back, gridlines and axes drawn as Office draws them.
/// </summary>
internal sealed class ChartGrid
{
    private readonly ChartScene _scene;
    private readonly Dictionary<int, ChartAxisPlace> _axes = [];

    /// <summary>How long a tick mark is.</summary>
    private static readonly double Tick = DocxUnits.Dip(4);

    /// <summary>How far labels stand from their axis.</summary>
    private static readonly double Gap = DocxUnits.Dip(3);

    private ChartGrid(ChartScene scene) => _scene = scene;

    /// <summary>The rectangle the data is drawn in.</summary>
    public LayoutRect Plot { get; private set; }

    /// <summary>Every axis, in the order the chart writes them.</summary>
    public IReadOnlyList<ChartAxisPlace> Axes => [.. _axes.Values];

    /// <summary>The axes <paramref name="plot"/> is drawn against: along its categories (or its x values) and of its values — or null where they are not both there.</summary>
    public (ChartAxisPlace Along, ChartAxisPlace Values)? AxesOf(ChartPlot plot)
    {
        if (plot.AxisIds.Count < 2 || !_axes.TryGetValue(plot.AxisIds[0], out var along) || !_axes.TryGetValue(plot.AxisIds[Across(plot)], out var values)) return null;

        return (along, values);
    }

    /// <summary>Which of a plot's axes runs across its first: its second — or, for a surface seen from above, its third, along its series.</summary>
    private static int Across(ChartPlot plot) => plot.Kind == "surface" && plot.AxisIds.Count > 2 ? 2 : 1;

    /// <summary>The grid <paramref name="plots"/> are drawn on, with every axis they name — or null where they name none the chart has.</summary>
    public static ChartGrid? Of(ChartScene scene, IReadOnlyList<ChartPlot> plots)
    {
        var grid = new ChartGrid(scene);
        var area = scene.Chart.PlotArea;

        foreach (var plot in plots)
        {
            // A plot's first axis runs along its categories, or its x values; its second is of its values — for a surface seen from above,
            // its series. A bar chart lying along turns both.
            foreach (var at in (int[])[0, Across(plot)])
            {
                if (at >= plot.AxisIds.Count || area.Axis(plot.AxisIds[at]) is not { } axis) continue;

                if (!grid._axes.TryGetValue(axis.Id, out var place))
                {
                    var horizontal = axis.Kind == "serAx" ? plot.Kind != "surface" && axis.Position is "b" or "t" : axis.Position is "b" or "t";
                    grid._axes[axis.Id] = place = new ChartAxisPlace(axis, horizontal);
                }

                place.Plots.Add(plot);
            }
        }

        foreach (var place in grid._axes.Values)
            if (grid._axes.TryGetValue(place.Axis.CrossId, out var crossing)) place.Crossing = crossing;

        // Axes standing the same way as the axis they cross — what a chart written by hand may say — are turned to cross it.
        foreach (var place in grid._axes.Values.ToList())
            if (place.Crossing is { } crossing && crossing.Horizontal == place.Horizontal)
            {
                var turned = new ChartAxisPlace(place.Axis, !place.Horizontal) { Crossing = crossing };
                turned.Plots.AddRange(place.Plots);
                grid._axes[place.Axis.Id] = turned;
                crossing.Crossing = turned;
            }

        return grid._axes.Count == 0 ? null : grid;
    }

    // ── Laying out ────────────────────────────────────────────────────────

    /// <summary>
    /// Lays the grid out in <paramref name="outer"/>: the data's rectangle what is left once every axis' labels and title have room — or as
    /// <paramref name="manual"/> places it — and every axis scaled to it.
    /// </summary>
    public void Lay(LayoutRect outer, ChartManualLayout? manual)
    {
        var inner = outer;
        if (manual is not null)
        {
            var (x, y, w, h) = manual.Placed(outer.X, outer.Y, outer.Width, outer.Height, _scene.Width, _scene.Height);
            inner = new LayoutRect(x, y, Math.Max(w, 8), Math.Max(h, 8));
            if (manual.Target == "outer") outer = inner;
        }

        var fixedInner = manual is { Target: "inner" };

        // Twice: the room the labels take depends on the scales, and the scales on the room left.
        for (var pass = 0; pass < 2; pass++)
        {
            Place(inner);
            Scaled();
            Labelled();
            if (fixedInner) break;

            var (left, top, right, bottom) = Reserved();
            var width = Math.Max(outer.Width - left - right, Math.Min(outer.Width, DocxUnits.Dip(20)));
            var height = Math.Max(outer.Height - top - bottom, Math.Min(outer.Height, DocxUnits.Dip(20)));
            inner = new LayoutRect(outer.X + Math.Min(left, outer.Width - width), outer.Y + Math.Min(top, outer.Height - height), width, height);
        }

        Place(inner);
        Scaled();
        Labelled();
    }

    private void Place(LayoutRect inner)
    {
        Plot = inner;
        foreach (var place in _axes.Values) place.Plot = inner;
    }

    /// <summary>Every axis scaled for what is drawn against it, over its length.</summary>
    private void Scaled()
    {
        // Category axes first: a value axis' scale does not depend on them, but what crosses them does.
        foreach (var place in _axes.Values.Where(place => !IsValues(place)))
        {
            var (categories, count) = CategoriesOf(place);
            var between = place.Crossing?.Axis.CrossBetween is { } crossBetween ? crossBetween == "between" : !place.Plots.All(plot => plot.Kind is "area" or "surface");
            place.Categories = categories;
            place.Scale = ChartCategoryScale.Of(place.Axis, categories, count, between, _scene.Chart.Date1904);
        }

        foreach (var place in _axes.Values.Where(IsValues))
        {
            var (low, high, percent) = Extent(place);
            var font = _scene.Font("valueAxis", place.Axis.TextLook);
            var label = place.Horizontal ? Math.Max(_scene.Advance(Sample(place, high, low, percent), font), 1) : _scene.LineHeight(font);
            place.Scale = ChartValueScale.Of(place.Axis, low, high, place.Length, label, percent);
        }
    }

    /// <summary>Whether an axis is scaled by values: one of values, or a scatter's axis along its x values.</summary>
    private static bool IsValues(ChartAxisPlace place) => place.Axis.OfValues;

    /// <summary>A label as wide as the widest an axis of values from <paramref name="low"/> to <paramref name="high"/> would write.</summary>
    private string Sample(ChartAxisPlace place, double high, double low, bool percent)
    {
        var code = Format(place, percent);
        var widest = Math.Max(Math.Abs(high), Math.Abs(low));
        var unit = place.Axis.DisplayUnit ?? 1;
        return ChartNumberFormat.Format((low < 0 ? -widest : widest) / unit * 1.1, code, _scene.Chart.Date1904);
    }

    /// <summary>The categories a category axis shows — the first of its plots' series to have any — and how many places it needs.</summary>
    private static (ChartData? Categories, int Count) CategoriesOf(ChartAxisPlace place)
    {
        // An axis along a chart's series shows their names.
        if (place.Axis.Kind == "serAx")
        {
            var named = place.Plots.SelectMany(plot => plot.Ordered).ToList();
            string?[] names = [.. named.Select(series => series.Name?.Plain is { Length: > 0 } name ? name : $"Series{series.Index + 1}")];
            return (new ChartData(names.Length, new double?[names.Length], names, new string?[names.Length], [], ChartNumberFormat.General, null, false), names.Length);
        }

        ChartData? categories = null;
        var count = 0;
        foreach (var plot in place.Plots)
            foreach (var series in plot.Ordered)
            {
                categories ??= series.Categories;
                count = Math.Max(count, series.Count);
            }

        return (categories, Math.Max(count, categories?.Count ?? 0));
    }

    /// <summary>The least and greatest an axis of values shows of what is drawn against it, and whether it shows shares of a whole.</summary>
    private (double Low, double High, bool Percent) Extent(ChartAxisPlace place)
    {
        var low = double.MaxValue;
        var high = double.MinValue;
        var percent = false;

        void Take(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return;
            low = Math.Min(low, value);
            high = Math.Max(high, value);
        }

        foreach (var plot in place.Plots)
        {
            var alongX = plot.Paired && plot.AxisIds.Count > 0 && plot.AxisIds[0] == place.Axis.Id;
            if (plot.Percent) percent = true;

            if (plot.Stacked && !plot.Paired)
            {
                foreach (var (positive, negative) in ChartStacks.Sums(plot)) { Take(positive); Take(negative); }
                continue;
            }

            foreach (var series in plot.Series)
            {
                var data = alongX ? series.Categories : series.Values;
                for (var at = 0; at < series.Count; at++)
                {
                    var value = alongX ? ChartStacks.X(series, at) : data?.Number(at);
                    if (value is not { } number) continue;

                    Take(number);
                    if (!alongX)
                        foreach (var bars in series.ErrorBars.Where(bars => bars.Direction == "y" || !plot.Paired))
                        {
                            var (minus, plus) = ChartStacks.Error(bars, series, at, number);
                            Take(number - minus);
                            Take(number + plus);
                        }
                    else
                        foreach (var bars in series.ErrorBars.Where(bars => bars.Direction == "x"))
                        {
                            var (minus, plus) = ChartStacks.Error(bars, series, at, number);
                            Take(number - minus);
                            Take(number + plus);
                        }
                }
            }
        }

        return low > high ? (0, 0, percent) : (low, high, percent);
    }

    /// <summary>The number format an axis' labels are written in: its own, else its first series' values', else a whole share for shares.</summary>
    public static string Format(ChartAxisPlace place, bool percent)
    {
        if (!place.Axis.SourceLinked && place.Axis.FormatCode is { Length: > 0 } own) return own;

        var alongX = place.Plots.FirstOrDefault()?.Paired == true && place.Plots[0].AxisIds.Count > 0 && place.Plots[0].AxisIds[0] == place.Axis.Id;
        var data = place.Plots.SelectMany(plot => plot.Ordered).Select(series => alongX ? series.Categories : series.Values).FirstOrDefault(data => data is not null);
        if (percent) return place.Axis.FormatCode is { Length: > 0 } written && written.Contains('%') ? written : "0%";

        return data is { FormatCode: { Length: > 0 } code } && !code.Equals(ChartNumberFormat.General, StringComparison.OrdinalIgnoreCase) ? code
             : place.Axis.FormatCode ?? ChartNumberFormat.General;
    }

    // ── Labels ────────────────────────────────────────────────────────────

    /// <summary>Every axis' labels, title and unit set, for the scale and length it has.</summary>
    private void Labelled()
    {
        foreach (var place in _axes.Values)
        {
            place.Labels.Clear();
            place.Levels.Clear();
            place.LabelDepth = 0;
            place.Title = null;
            place.UnitLabel = null;
            if (place.Axis.Deleted) continue;

            var element = place.Axis.OfValues ? "valueAxis" : place.Axis.Kind == "serAx" ? "seriesAxis" : "categoryAxis";
            var font = _scene.Font(element, place.Axis.TextLook);

            if (place.Axis.LabelPosition != "none")
            {
                if (place.Values is { } values) ValueLabels(place, values, font);
                else if (place.Places is { } places) CategoryLabels(place, places, font);
            }

            if (place.Axis.Title is { } title)
            {
                var titleFont = _scene.Font("axisTitle", title.TextLook);
                var turn = titleFont.Rotation ?? (place.Horizontal ? 0 : -90);
                place.Title = _scene.Words(title.Text, "Axis Title", titleFont, place.Length, turn);
            }

            if (place.Axis.DisplayUnit is { } unit && place.Axis.DisplayUnitLabel is { } unitLabel)
            {
                var unitFont = _scene.Font("axisTitle", unitLabel.TextLook);
                var turn = unitFont.Rotation ?? (place.Horizontal ? 0 : -90);
                place.UnitLabel = _scene.Words(unitLabel.Text, UnitName(unit), unitFont, place.Length, turn);
            }
        }
    }

    private static string UnitName(double unit) => unit switch
    {
        1e2 => "Hundreds",
        1e3 => "Thousands",
        1e4 => "x 10000",
        1e5 => "x 100000",
        1e6 => "Millions",
        1e7 => "x 10000000",
        1e8 => "x 100000000",
        1e9 => "Billions",
        1e12 => "Trillions",
        _ => "x " + ChartNumberFormat.Generally(unit),
    };

    private void ValueLabels(ChartAxisPlace place, ChartValueScale values, ChartFont font)
    {
        var percent = place.Plots.Any(plot => plot.Percent);
        var code = Format(place, percent);
        var unit = place.Axis.DisplayUnit ?? 1;
        var turn = font.Rotation ?? 0;

        foreach (var value in values.MajorTicks())
        {
            var words = _scene.Plain(ChartNumberFormat.Format(value / unit, code, _scene.Chart.Date1904), font, double.MaxValue, turn);
            place.Labels.Add((values.Share(value), words));
        }

        place.LabelDepth = Depth(place, place.Labels.Select(label => label.Words));
    }

    private void CategoryLabels(ChartAxisPlace place, ChartCategoryScale places, ChartFont font)
    {
        var texts = CategoryTexts(place, places);
        var slot = Math.Max(1, place.Length * places.Slot);
        var lineHeight = _scene.LineHeight(font);
        var given = place.Axis.LabelSkip;

        if (place.Horizontal)
        {
            // Across the page: each label on a line where it fits its slot, broken at its spaces where that fits, else turned to the slant.
            double turn;
            var room = slot * 0.98;
            var widths = texts.Select(text => text.Text.Split('\n').Max(line => _scene.Advance(line, font))).ToList();
            var longestWord = texts.Count == 0 ? 0 : texts.Max(text => text.Text.Split(' ', '\n').Max(word => _scene.Advance(word, font)));

            if (font.Rotation is { } written) turn = written;
            else if (widths.Count == 0 || widths.Max() <= room) turn = 0;
            else if (longestWord <= room) turn = 0;
            else turn = -45;

            var skip = given ?? (turn == 0 ? 1 : Math.Max(1, (int)Math.Ceiling(lineHeight / Math.Max(Math.Abs(Math.Sin(turn * Math.PI / 180)), 0.05) / slot)));
            foreach (var (share, text) in texts.Where((_, at) => at % skip == 0))
                place.Labels.Add((share, turn == 0 ? _scene.Plain(text, font, room) : _scene.Plain(text, font, double.MaxValue, turn)));
        }
        else
        {
            // Down the page: each label on its line, broken at its spaces where it is wider than a quarter of the chart; as many as there is room for.
            var room = Math.Max(_scene.Width / 4, DocxUnits.Dip(36));
            var words = texts.Select(text => (text.Share, Words: _scene.Plain(text.Text, font, room, font.Rotation ?? 0))).ToList();
            var tallest = words.Count == 0 ? lineHeight : words.Max(label => label.Words.Turned.Height);
            var skip = given ?? Math.Max(1, (int)Math.Ceiling(tallest / slot));
            place.Labels.AddRange(words.Where((_, at) => at % skip == 0));
        }

        place.LabelDepth = Depth(place, place.Labels.Select(label => label.Words));

        // The outer levels of categories in several: each label over the places it spans.
        if (place.Categories is { Levels.Count: > 0 } levelled && !place.Axis.NoMultiLevelLabels && places.First is null)
        {
            foreach (var level in levelled.Levels)
            {
                var row = new List<(double, double, ChartWords)>();
                for (var at = 0; at < level.Count; at++)
                {
                    var from = level[at].Index;
                    var to = at + 1 < level.Count ? level[at + 1].Index : places.Count;
                    var (start, end) = (places.Edge(from), places.Edge(to));
                    var span = Math.Abs(end - start) * place.Length;
                    row.Add((Math.Min(start, end), Math.Max(start, end), _scene.Plain(level[at].Text, font, place.Horizontal ? Math.Max(span, 8) : _scene.Width / 4)));
                }

                place.Levels.Add(row);
                place.LabelDepth += Gap + row.Select(label => place.Horizontal ? label.Item3.Turned.Height : label.Item3.Turned.Width).DefaultIfEmpty(0).Max();
            }
        }
    }

    /// <summary>A category axis' labels' places and words: each category's — or, on a date axis, each major unit's date.</summary>
    private List<(double Share, string Text)> CategoryTexts(ChartAxisPlace place, ChartCategoryScale places)
    {
        var texts = new List<(double, string)>();
        var categories = place.Categories;
        var date1904 = _scene.Chart.Date1904;

        if (places.First is { } first)
        {
            var code = !place.Axis.SourceLinked && place.Axis.FormatCode is { Length: > 0 } own ? own
                     : categories?.FormatCode is { Length: > 0 } cached && cached != ChartNumberFormat.General ? cached
                     : places.Unit switch { "years" => "yyyy", "months" => "mmm-yy", _ => "m/d/yyyy" };

            var step = Math.Max(1, (int)Math.Round(place.Axis.MajorUnit ?? 1));
            var majorUnit = place.Axis.MajorTimeUnit ?? places.Unit;
            var stride = Stride(majorUnit, places.Unit, step);

            // Where the axis names no unit, no more dates than its length has room for.
            if (place.Axis.MajorUnit is null)
            {
                var room = Math.Max(2, (int)(place.Length / DocxUnits.Dip(36)));
                stride = Math.Max(stride, (int)Math.Ceiling(places.Count / (double)room));
            }

            for (var at = 0; at < places.Count; at += stride)
                texts.Add((places.Share(at), ChartNumberFormat.Format(DateAt(first, at, places.Unit, date1904), code, date1904)));

            return texts;
        }

        for (var at = 0; at < places.Count; at++)
        {
            string text;
            if (categories?.Numeric == true && categories.Number(at) is { } number)
            {
                var code = !place.Axis.SourceLinked && place.Axis.FormatCode is { Length: > 0 } own ? own : categories.FormatOf(at);
                text = ChartNumberFormat.Format(number, code, date1904);
            }
            else text = categories?.Text(at) ?? (categories is null ? (at + 1).ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty);

            texts.Add((places.Share(at), text));
        }

        return texts;
    }

    /// <summary>How many places a major unit of <paramref name="step"/> <paramref name="major"/> is, on an axis whose places are <paramref name="unit"/>.</summary>
    private static int Stride(string? major, string? unit, int step) => (major, unit) switch
    {
        ("months", "days") => step * 30,
        ("years", "days") => step * 365,
        ("years", "months") => step * 12,
        _ => step,
    };

    /// <summary>The date place <paramref name="at"/> stands for, as a serial number.</summary>
    private static double DateAt(double first, int at, string? unit, bool date1904)
    {
        if (unit is not ("months" or "years")) return Math.Floor(first) + at;

        var start = ChartNumberFormat.Moment(first, date1904);
        var months = unit == "months" ? at : at * 12;

        // Past the last date a calendar counts, a month is its average length.
        if (months > ((DateTime.MaxValue.Year - start.Year) * 12) + (12 - start.Month)) return first + (months * 30.436875);

        var moved = start.AddMonths(months);
        return first + (moved - start).TotalDays;
    }

    /// <summary>How far labels reach out from their axis: their turned height for an axis across the page, their turned width for one down it.</summary>
    private static double Depth(ChartAxisPlace place, IEnumerable<ChartWords> labels)
    {
        var depth = 0.0;
        foreach (var words in labels)
        {
            var (width, height) = words.Turned;
            depth = Math.Max(depth, place.Horizontal ? height : width);
        }

        return depth;
    }

    /// <summary>How much room each side of the plot needs for the axes standing at it: their ticks, labels, titles and units.</summary>
    private (double Left, double Top, double Right, double Bottom) Reserved()
    {
        double left = 0, top = 0, right = 0, bottom = 0;

        // Labels at an axis' ends reach past the plot's edges by half of themselves, and the plot is drawn in from them as far.
        double overLeft = 0, overTop = 0, overRight = 0, overBottom = 0;
        foreach (var place in _axes.Values)
            foreach (var (share, words) in place.Labels)
            {
                var (width, height) = words.Turned;
                var reach = place.Horizontal ? width / 2 : height / 2;
                var before = (place.Horizontal ? share : 1 - share) * place.Length;
                var after = (place.Horizontal ? 1 - share : share) * place.Length;
                if (place.Horizontal)
                {
                    overLeft = Math.Max(overLeft, reach - before);
                    overRight = Math.Max(overRight, reach - after);
                }
                else
                {
                    overTop = Math.Max(overTop, reach - before);
                    overBottom = Math.Max(overBottom, reach - after);
                }
            }

        foreach (var place in _axes.Values)
        {
            if (place.Axis.Deleted) continue;

            var side = Side(place);
            var need = Outside(place);
            if (place.UnitLabel is { } unit) need += Gap + Across(place, unit);
            if (place.Title is { } title) need += Gap + Across(place, title);

            switch (side)
            {
                case "l": left += need; break;
                case "r": right += need; break;
                case "t": top += need; break;
                default: bottom += need; break;
            }
        }

        return (Math.Max(left, overLeft), Math.Max(top, overTop), Math.Max(right, overRight), Math.Max(bottom, overBottom));
    }

    /// <summary>How far past the plot's edge an axis' ticks and labels reach.</summary>
    private static double Outside(ChartAxisPlace place)
    {
        var ticks = place.Axis.MajorTick is "out" or "cross" ? Tick : 0;
        return place.Labels.Count == 0 && place.Levels.Count == 0 ? ticks : ticks + (Gap * place.Axis.LabelOffset / 100) + place.LabelDepth;
    }

    /// <summary>The side of the plot an axis' labels stand at: <c>l</c>, <c>r</c>, <c>t</c> or <c>b</c>.</summary>
    private static string Side(ChartAxisPlace place)
    {
        var position = place.Axis.Position;
        var low = place.Axis.LabelPosition == "low";
        var high = place.Axis.LabelPosition == "high";
        var crossingReversed = place.Crossing?.Scale.Reversed == true;

        if (place.Horizontal)
        {
            if (low) return crossingReversed ? "t" : "b";
            if (high) return crossingReversed ? "b" : "t";
            return position == "t" ? "t" : "b";
        }

        if (low) return crossingReversed ? "r" : "l";
        if (high) return crossingReversed ? "l" : "r";
        return position == "r" ? "r" : "l";
    }

    /// <summary>The coordinate across an axis at which its line stands: where it crosses the axis it crosses, or the plot's edge on its side.</summary>
    private double LineAt(ChartAxisPlace place)
    {
        if (place.Crossing is { } crossing) return crossing.Coordinate(crossing.CrossShare(place.Axis));

        return Side(place) switch
        {
            "l" => Plot.Left,
            "r" => Plot.Right,
            "t" => Plot.Top,
            _ => Plot.Bottom,
        };
    }

    /// <summary>The coordinate across an axis its labels stand out from: its line, or the plot's low or high edge as its labels say.</summary>
    private double LabelsFrom(ChartAxisPlace place)
    {
        var side = Side(place);
        return place.Axis.LabelPosition switch
        {
            "low" or "high" => side switch { "l" => Plot.Left, "r" => Plot.Right, "t" => Plot.Top, _ => Plot.Bottom },
            _ => LineAt(place),
        };
    }

    // ── Drawing ───────────────────────────────────────────────────────────

    /// <summary>The plot's back — its fill and outline — and every axis' gridlines, minor under major.</summary>
    public void DrawBack(LayoutBuilder into)
    {
        var area = _scene.Chart.PlotArea;
        _scene.Draw(into, _scene.Medium.Rectangle(Plot), _scene.Looks(area.Looks, "plotArea"), Plot, null);

        foreach (var place in _axes.Values)
            if (place.Axis.MinorGridlines is { } minor) Gridlines(into, place, _scene.Looks(minor, "gridlineMinor"), "gridlineMinor", major: false);

        foreach (var place in _axes.Values)
            if (place.Axis.MajorGridlines is { } major) Gridlines(into, place, _scene.Looks(major, "gridlineMajor"), "gridlineMajor", major: true);
    }

    private void Gridlines(LayoutBuilder into, ChartAxisPlace place, ChartLooks looks, string element, bool major)
    {
        if (_scene.Pen(looks.Line, _scene.LinePlaceholder(element)) is not { } pen) return;

        foreach (var share in TickShares(place, major))
        {
            var at = place.Coordinate(share);
            if (place.Horizontal) _scene.Rule(into, new LayoutPoint(at, Plot.Top), new LayoutPoint(at, Plot.Bottom), pen);
            else _scene.Rule(into, new LayoutPoint(Plot.Left, at), new LayoutPoint(Plot.Right, at), pen);
        }
    }

    /// <summary>Where an axis' major or minor ticks stand, as shares of it.</summary>
    private static IEnumerable<double> TickShares(ChartAxisPlace place, bool major)
    {
        switch (place.Scale)
        {
            case ChartValueScale values:
                foreach (var value in major ? values.MajorTicks() : values.MinorTicks()) yield return values.Share(value);
                break;

            case ChartCategoryScale places:
                // Ticks between categories, each slot's edges — or on them, where they stand on ticks.
                var skip = major ? place.Axis.MarkSkip ?? 1 : 1;
                if (!major && places.First is null) yield break;

                var edges = places.Between ? places.Count : places.Count - 1;
                for (var at = 0; at <= edges; at += skip)
                    yield return places.Between ? places.Edge(at) : places.Share(at);
                break;
        }
    }

    /// <summary>Every axis not taken out: its line, its ticks, its labels, its title and the unit its numbers are shown in.</summary>
    public void DrawAxes(LayoutBuilder into)
    {
        foreach (var place in _axes.Values)
        {
            if (place.Axis.Deleted) continue;

            var element = place.Axis.OfValues ? "valueAxis" : place.Axis.Kind == "serAx" ? "seriesAxis" : "categoryAxis";
            var looks = _scene.Looks(place.Axis.Looks, element);
            var pen = _scene.Pen(looks.Line, _scene.LinePlaceholder(element));
            var line = LineAt(place);
            var side = Side(place);
            var outward = side is "l" or "t" ? -1 : 1;

            if (pen is not null)
            {
                if (place.Horizontal) _scene.Rule(into, new LayoutPoint(Plot.Left, line), new LayoutPoint(Plot.Right, line), pen);
                else _scene.Rule(into, new LayoutPoint(line, Plot.Top), new LayoutPoint(line, Plot.Bottom), pen);

                Ticks(into, place, pen, line, outward, place.Axis.MajorTick, major: true);
                Ticks(into, place, pen, line, outward, place.Axis.MinorTick, major: false);
            }

            Labels(into, place, outward);
            Titled(into, place, outward);
        }
    }

    private void Ticks(LayoutBuilder into, ChartAxisPlace place, ChartPen pen, double line, int outward, string mark, bool major)
    {
        if (mark == "none") return;

        var length = major ? Tick : Tick / 2;
        var (from, to) = mark switch
        {
            "in" => (-length, 0.0),
            "cross" => (-length, length),
            _ => (0.0, length),
        };

        foreach (var share in TickShares(place, major))
        {
            var at = place.Coordinate(share);
            if (place.Horizontal) _scene.Rule(into, new LayoutPoint(at, line + (from * outward)), new LayoutPoint(at, line + (to * outward)), pen);
            else _scene.Rule(into, new LayoutPoint(line + (from * outward), at), new LayoutPoint(line + (to * outward), at), pen);
        }
    }

    private void Labels(LayoutBuilder into, ChartAxisPlace place, int outward)
    {
        var from = LabelsFrom(place) + (outward * ((place.Axis.MajorTick is "out" or "cross" ? Tick : 0) + (Gap * place.Axis.LabelOffset / 100)));

        foreach (var (share, words) in place.Labels)
        {
            var (width, height) = words.Turned;
            var along = place.Coordinate(share);

            if (place.Horizontal)
            {
                // A slanted label hangs from its place by its end, as Office hangs it.
                if (words.Rotation is not 0 and var turn && Math.Abs(turn) < 90)
                {
                    var radians = turn * Math.PI / 180;
                    var halfX = Math.Abs(Math.Cos(radians)) * words.Width / 2;
                    var centreX = turn < 0 ? along - halfX + (Math.Sin(-radians) * words.Height / 2) : along + halfX;
                    _scene.Place(into, words, new LayoutPoint(centreX, from + (outward * height / 2)));
                }
                else _scene.Place(into, words, new LayoutPoint(along, from + (outward * height / 2)));
            }
            else _scene.Place(into, words, new LayoutPoint(from + (outward * width / 2), along), outward < 0 ? "r" : "l");
        }

        // The outer levels' labels, a row each beyond the one before, apart by lines at their edges.
        var depth = place.Labels.Count == 0 ? 0 : place.Labels.Max(label => place.Horizontal ? label.Words.Turned.Height : label.Words.Turned.Width);
        var reach = from + (outward * depth);
        var looks = _scene.Looks(place.Axis.Looks, "categoryAxis");
        var pen = _scene.Pen(looks.Line, _scene.LinePlaceholder("categoryAxis"));

        foreach (var row in place.Levels)
        {
            var rowDepth = row.Select(label => place.Horizontal ? label.Words.Turned.Height : label.Words.Turned.Width).DefaultIfEmpty(0).Max() + Gap;
            foreach (var (start, end, words) in row)
            {
                var middle = place.Coordinate((start + end) / 2);
                var centre = place.Horizontal ? new LayoutPoint(middle, reach + (outward * (Gap + (words.Turned.Height / 2))))
                                              : new LayoutPoint(reach + (outward * (Gap + (words.Turned.Width / 2))), middle);
                _scene.Place(into, words, centre);

                if (pen is null) continue;
                foreach (var edge in (double[])[start, end])
                {
                    var at = place.Coordinate(edge);
                    if (place.Horizontal) _scene.Rule(into, new LayoutPoint(at, from), new LayoutPoint(at, reach + (outward * rowDepth)), pen);
                    else _scene.Rule(into, new LayoutPoint(from, at), new LayoutPoint(reach + (outward * rowDepth), at), pen);
                }
            }

            reach += outward * rowDepth;
        }
    }

    /// <summary>How far words stand out across an axis: their turned height for one across the page, their turned width for one down it.</summary>
    private static double Across(ChartAxisPlace place, ChartWords words) => place.Horizontal ? words.Turned.Height : words.Turned.Width;

    /// <summary>An axis' unit, beyond its labels at its far end, and its title beyond that, along its middle — or where it is placed by hand.</summary>
    private void Titled(LayoutBuilder into, ChartAxisPlace place, int outward)
    {
        var beyond = LabelsFrom(place) + (outward * Outside(place));

        if (place.UnitLabel is { } unit)
        {
            var (width, height) = unit.Turned;
            var centre = place.Horizontal
                ? new LayoutPoint(Plot.Right - (width / 2), beyond + (outward * (Gap + (height / 2))))
                : new LayoutPoint(beyond + (outward * (Gap + (width / 2))), Plot.Top + (height / 2));
            _scene.Place(into, unit, centre);
            beyond += outward * (Gap + Across(place, unit));
        }

        if (place.Title is not { } title) return;

        var (titleWidth, titleHeight) = title.Turned;
        var placed = place.Horizontal
            ? new LayoutPoint(Plot.Left + (Plot.Width / 2), beyond + (outward * (Gap + (titleHeight / 2))))
            : new LayoutPoint(beyond + (outward * (Gap + (titleWidth / 2))), Plot.Top + (Plot.Height / 2));

        if (place.Axis.Title?.Layout is { } manual)
        {
            var (x, y, _, _) = manual.Placed(placed.X - (titleWidth / 2), placed.Y - (titleHeight / 2), titleWidth, titleHeight, _scene.Width, _scene.Height);
            placed = new LayoutPoint(x + (titleWidth / 2), y + (titleHeight / 2));
        }

        _scene.Place(into, title, placed);
    }
}
