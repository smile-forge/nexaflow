using Nexaflow.Markdown.Docx.Charts;
using Nexaflow.Markdown.Docx.Drawing;

namespace Nexaflow.Markdown.Layout.Docx.Charts;

/// <summary>A slice of a pie or a doughnut as drawn: its centre, the radii it runs between, and the angles it starts at and sweeps, clockwise from three o'clock in degrees.</summary>
internal sealed record ChartSlice(LayoutPoint Centre, double Inner, double Outer, double From, double Sweep)
{
    /// <summary>The angle through its middle, in radians.</summary>
    public double Middle => (From + (Sweep / 2)) * Math.PI / 180;
}

/// <summary>
/// A point drawn, where its data label stands against: its plot, series and index, where it is — a point, a bar's rectangle and the way the
/// bar grows, or a slice — and the value, share and size it says.
/// </summary>
/// <param name="Growth">For a bar, the way it grows from its base to its end, a length of one.</param>
internal sealed record ChartSpot(ChartPlot Plot, ChartSeries Series, int Index, LayoutPoint At, LayoutRect? Bar, LayoutVector Growth, double Value,
                                 double? Share, double? Size, ChartSlice? Slice, double MarkerSize);

/// <summary>What stacked series add up to, the x a scatter's point stands at, and how far an error bar reaches — worked out alike wherever they are asked.</summary>
internal static class ChartStacks
{
    /// <summary>For each category of a stacked plot, what its series' values above nought and below it add up to — as shares, for a plot stacked to the whole.</summary>
    public static IEnumerable<(double Positive, double Negative)> Sums(ChartPlot plot)
    {
        var count = plot.Series.Count == 0 ? 0 : plot.Series.Max(series => series.Count);
        for (var at = 0; at < count; at++)
        {
            double positive = 0, negative = 0, whole = 0;
            foreach (var series in plot.Series)
                if (series.Values?.Number(at) is { } value)
                {
                    if (value >= 0) positive += value;
                    else negative += value;
                    whole += Math.Abs(value);
                }

            yield return plot.Percent ? (whole == 0 ? 0 : positive / whole, whole == 0 ? 0 : negative / whole) : (positive, negative);
        }
    }

    /// <summary>The whole of category <paramref name="at"/>'s values — what a share of it is a share of.</summary>
    public static double Whole(ChartPlot plot, int at)
    {
        var whole = 0.0;
        foreach (var series in plot.Series)
            if (series.Values?.Number(at) is { } value) whole += Math.Abs(value);

        return whole;
    }

    /// <summary>The x a scatter's point <paramref name="at"/> stands at: its x value, or its place counted from one where its x values are not numbers.</summary>
    public static double? X(ChartSeries series, int at)
    {
        if (series.Categories is not { } xs) return at + 1;
        if (!xs.Numeric && Enumerable.Range(0, xs.Count).Any(index => xs.Text(index) is { } text && xs.Number(index) is null && text.Length > 0)) return at + 1;

        return xs.Number(at) ?? (xs.Numeric ? null : at + 1);
    }

    /// <summary>How far below and above <paramref name="value"/> — point <paramref name="at"/> of <paramref name="series"/> — <paramref name="bars"/> reach.</summary>
    public static (double Minus, double Plus) Error(ChartErrorBars bars, ChartSeries series, int at, double value)
    {
        double minus, plus;
        switch (bars.ValueType)
        {
            case "percentage":
                minus = plus = Math.Abs(value) * bars.Value / 100;
                break;

            case "stdDev":
                minus = plus = bars.Value * Deviation(series);
                break;

            case "stdErr":
                var count = Numbers(series).Count();
                minus = plus = count == 0 ? 0 : Deviation(series) / Math.Sqrt(count);
                break;

            case "cust":
                plus = Math.Abs(bars.Plus?.Number(at) ?? 0);
                minus = Math.Abs(bars.Minus?.Number(at) ?? 0);
                break;

            default:
                minus = plus = Math.Abs(bars.Value);
                break;
        }

        return bars.Type switch
        {
            "plus" => (0, plus),
            "minus" => (minus, 0),
            _ => (minus, plus),
        };
    }

    /// <summary>The mean of a series' values.</summary>
    public static double Mean(ChartSeries series) => Numbers(series).DefaultIfEmpty(0).Average();

    /// <summary>The standard deviation of a series' values, as of a sample.</summary>
    private static double Deviation(ChartSeries series)
    {
        var values = Numbers(series).ToList();
        if (values.Count < 2) return 0;

        var mean = values.Average();
        return Math.Sqrt(values.Sum(value => (value - mean) * (value - mean)) / (values.Count - 1));
    }

    private static IEnumerable<double> Numbers(ChartSeries series)
    {
        for (var at = 0; at < (series.Values?.Count ?? 0); at++)
            if (series.Values!.Number(at) is { } value) yield return value;
    }
}

/// <summary>
/// A line fitted to points as Excel fits a trendline: by least squares, straight or through the logarithm or power its kind asks for, or a
/// polynomial of its order — what it comes to at any x, how well it fits, and its equation as written.
/// </summary>
internal sealed record ChartFit(Func<double, double> At, double RSquared, string Equation)
{
    /// <summary>The line <paramref name="trendline"/> fits through <paramref name="points"/>, or null where they are too few or of the wrong sign for its kind.</summary>
    public static ChartFit? Of(ChartTrendline trendline, IReadOnlyList<(double X, double Y)> points)
    {
        switch (trendline.Kind)
        {
            case "exp":
            {
                var taken = points.Where(point => point.Y > 0).Select(point => (point.X, Math.Log(point.Y))).ToList();
                var intercept = trendline.Intercept is > 0 and var set ? Math.Log(set) : (double?)null;
                if (Line(taken, intercept) is not { } fitted) return null;

                var (slope, offset, r2) = fitted;

                var a = Math.Exp(offset);
                return new ChartFit(x => a * Math.Exp(slope * x), r2, $"y = {Number(a)}e^{Number(slope)}x");
            }

            case "log":
            {
                var taken = points.Where(point => point.X > 0).Select(point => (Math.Log(point.X), point.Y)).ToList();
                if (Line(taken, null) is not { } fitted) return null;

                var (slope, offset, r2) = fitted;

                return new ChartFit(x => x > 0 ? (slope * Math.Log(x)) + offset : double.NaN, r2, $"y = {Number(slope)}ln(x){Signed(offset)}");
            }

            case "power":
            {
                var taken = points.Where(point => point.X > 0 && point.Y > 0).Select(point => (Math.Log(point.X), Math.Log(point.Y))).ToList();
                if (Line(taken, null) is not { } fitted) return null;

                var (slope, offset, r2) = fitted;

                var a = Math.Exp(offset);
                return new ChartFit(x => x > 0 ? a * Math.Pow(x, slope) : double.NaN, r2, $"y = {Number(a)}x^{Number(slope)}");
            }

            case "poly":
                return Polynomial(points, trendline.Order, trendline.Intercept);

            case "movingAvg":
                return null;

            default:
            {
                if (Line(points, trendline.Intercept) is not { } fitted) return null;

                var (slope, offset, r2) = fitted;
                return new ChartFit(x => (slope * x) + offset, r2, $"y = {Number(slope)}x{Signed(offset)}");
            }
        }
    }

    /// <summary>The straight line fitted through <paramref name="points"/> by least squares — through <paramref name="intercept"/> where it is set — and how well it fits.</summary>
    private static (double Slope, double Offset, double RSquared)? Line(IReadOnlyList<(double X, double Y)> points, double? intercept)
    {
        if (points.Count < 2) return null;

        double slope, offset;
        if (intercept is { } fixedOffset)
        {
            var across = points.Sum(point => point.X * point.X);
            if (across == 0) return null;

            slope = points.Sum(point => point.X * (point.Y - fixedOffset)) / across;
            offset = fixedOffset;
        }
        else
        {
            var meanX = points.Average(point => point.X);
            var meanY = points.Average(point => point.Y);
            var spread = points.Sum(point => (point.X - meanX) * (point.X - meanX));
            if (spread == 0) return null;

            slope = points.Sum(point => (point.X - meanX) * (point.Y - meanY)) / spread;
            offset = meanY - (slope * meanX);
        }

        return (slope, offset, Fitness(points, x => (slope * x) + offset));
    }

    /// <summary>A polynomial of <paramref name="order"/> fitted by least squares, by its normal equations.</summary>
    private static ChartFit? Polynomial(IReadOnlyList<(double X, double Y)> points, int order, double? intercept)
    {
        if (points.Count <= order) order = points.Count - 1;
        if (order < 1) return null;

        // The terms solved for: every power from nought, or from one where the intercept is set.
        var first = intercept is null ? 0 : 1;
        var terms = order - first + 1;
        var matrix = new double[terms, terms + 1];
        foreach (var (x, y) in points)
        {
            var target = y - (intercept ?? 0);
            for (var row = 0; row < terms; row++)
            {
                for (var column = 0; column < terms; column++) matrix[row, column] += Math.Pow(x, row + first + column + first);
                matrix[row, terms] += target * Math.Pow(x, row + first);
            }
        }

        if (Solve(matrix, terms) is not { } solved) return null;

        var coefficients = new double[order + 1];
        coefficients[0] = intercept ?? 0;
        for (var at = 0; at < terms; at++) coefficients[at + first] = solved[at];

        double At(double x)
        {
            var sum = 0.0;
            for (var power = order; power >= 0; power--) sum = (sum * x) + coefficients[power];
            return sum;
        }

        var equation = new System.Text.StringBuilder("y = ");
        for (var power = order; power >= 0; power--)
        {
            var coefficient = coefficients[power];
            var written = power == order ? Number(coefficient) : Signed(coefficient).TrimStart();
            equation.Append(power == order ? written : " " + written);
            if (power >= 1) equation.Append('x');
            if (power >= 2) equation.Append(Superscript(power));
        }

        return new ChartFit(At, Fitness(points, At), equation.ToString());
    }

    /// <summary>The system <paramref name="matrix"/> holds solved by elimination with pivoting, or null where it has no one answer.</summary>
    private static double[]? Solve(double[,] matrix, int size)
    {
        for (var column = 0; column < size; column++)
        {
            var pivot = column;
            for (var row = column + 1; row < size; row++)
                if (Math.Abs(matrix[row, column]) > Math.Abs(matrix[pivot, column])) pivot = row;

            if (Math.Abs(matrix[pivot, column]) < 1e-12) return null;

            for (var at = 0; at <= size; at++) (matrix[column, at], matrix[pivot, at]) = (matrix[pivot, at], matrix[column, at]);

            for (var row = 0; row < size; row++)
            {
                if (row == column) continue;
                var factor = matrix[row, column] / matrix[column, column];
                for (var at = column; at <= size; at++) matrix[row, at] -= factor * matrix[column, at];
            }
        }

        var solved = new double[size];
        for (var row = 0; row < size; row++) solved[row] = matrix[row, size] / matrix[row, row];
        return solved;
    }

    /// <summary>How much of the points' spread about their mean a fitted line accounts for — its R².</summary>
    private static double Fitness(IReadOnlyList<(double X, double Y)> points, Func<double, double> at)
    {
        var mean = points.Average(point => point.Y);
        var total = points.Sum(point => (point.Y - mean) * (point.Y - mean));
        var left = points.Sum(point => (point.Y - at(point.X)) * (point.Y - at(point.X)));
        return total == 0 ? 1 : 1 - (left / total);
    }

    /// <summary>A number as a trendline's label writes it: four significant figures at most.</summary>
    public static string Number(double value)
    {
        if (value == 0) return "0";

        var digits = Math.Clamp(3 - (int)Math.Floor(Math.Log10(Math.Abs(value))), 0, 15);
        return ChartNumberFormat.Generally(Math.Round(value, digits));
    }

    private static string Signed(double value) => value < 0 ? " - " + Number(-value) : " + " + Number(value);

    private static string Superscript(int power) => power switch
    {
        2 => "\u00B2",
        3 => "\u00B3",
        4 => "\u2074",
        5 => "\u2075",
        _ => "\u2076",
    };
}

/// <summary>The markers a chart draws at its points (21.2.2.106): each symbol's shape, filled and outlined as its looks say.</summary>
internal static class ChartMarkers
{
    /// <summary>The symbols Office gives series in turn where neither they nor the chart's style name one.</summary>
    private static readonly string[] Turns = ["diamond", "square", "triangle", "x", "star", "circle", "plus", "dot", "dash"];

    /// <summary>
    /// The marker point <paramref name="point"/> of <paramref name="series"/> takes in <paramref name="plot"/>: its own over its series', the
    /// symbol where neither names one as the plot's kind and the chart's style say, and its looks over the style's.
    /// </summary>
    public static (string Symbol, double Size, ChartLooks Looks) Of(ChartScene scene, ChartPlot plot, ChartSeries series, int point)
    {
        var own = point >= 0 && series.Point(point)?.Marker is { } pointMarker ? pointMarker.Over(series.Marker) : series.Marker;
        var sheet = scene.Chart.Sheet;
        var auto = plot.Kind switch
        {
            "line" => plot.ShowMarkers != false,
            "scatter" => true,
            "radar" => plot.RadarStyle == "marker",
            _ => false,
        };

        var symbol = own?.Symbol is { } written && written != "auto" ? written
                   : auto ? (sheet.Written ? sheet.MarkerSymbol : null) ?? Turns[Math.Abs(series.Index) % Turns.Length]
                   : "none";
        var size = own?.Size ?? sheet.MarkerSize ?? (sheet.Written ? 5 : 7);
        return (symbol, Math.Clamp(size, 2, 72), (own?.Looks ?? ChartLooks.None).Over(scene.Style("dataPointMarker").Looks));
    }

    /// <summary>Draws a marker of <paramref name="symbol"/>, <paramref name="size"/> points across, centred on <paramref name="at"/>.</summary>
    public static void Draw(LayoutBuilder into, ChartScene scene, string symbol, double size, ChartLooks looks, LayoutPoint at, uint colour)
    {
        if (symbol == "none") return;

        var medium = scene.Medium;
        var half = DocxUnits.Dip(size) / 2;
        var box = new LayoutRect(at.X - half, at.Y - half, half * 2, half * 2);
        var fillColour = scene.FillPlaceholder("dataPointMarker", colour);
        var lineColour = scene.LinePlaceholder("dataPointMarker", colour);

        LayoutShape Polygon(params (double X, double Y)[] corners)
        {
            var outline = medium.Outline(evenOdd: false);
            outline.Begin(new LayoutPoint(at.X + (corners[0].X * half), at.Y + (corners[0].Y * half)));
            foreach (var (x, y) in corners.Skip(1)) outline.LineTo(new LayoutPoint(at.X + (x * half), at.Y + (y * half)));
            return outline.Close();
        }

        switch (symbol)
        {
            case "x" or "star" or "plus":
            {
                // Symbols of lines alone, drawn in the marker's line — or its fill where it has no line.
                var pen = scene.Pen(looks.Line, lineColour) ?? scene.Pen(new DrawingLine(0.75, looks.Fill as DrawingSolidFill ?? new DrawingSolidFill(new DrawingColor("schemeClr", "phClr", [])), null, null, null, null, null, null, null), fillColour);
                if (pen is null) return;

                var strokes = medium.Outline(evenOdd: false);
                void Stroke(double x1, double y1, double x2, double y2)
                {
                    strokes.Begin(new LayoutPoint(at.X + (x1 * half), at.Y + (y1 * half)), filled: false, closed: false);
                    strokes.LineTo(new LayoutPoint(at.X + (x2 * half), at.Y + (y2 * half)));
                }

                if (symbol is "x" or "star")
                {
                    Stroke(-1, -1, 1, 1);
                    Stroke(-1, 1, 1, -1);
                }

                if (symbol == "plus") Stroke(-1, 0, 1, 0);
                if (symbol is "plus" or "star") Stroke(0, -1, 0, 1);

                into.Draw(new GeometryMark(strokes.Close(), null, pen.Stroke));
                return;
            }

            case "circle":
                Filled(medium.Ellipse(at, half, half));
                return;

            case "diamond":
                Filled(Polygon((0, -1), (1, 0), (0, 1), (-1, 0)));
                return;

            case "triangle":
                Filled(Polygon((0, -1), (1, 1), (-1, 1)));
                return;

            case "dash":
                Filled(medium.Rectangle(new LayoutRect(at.X - half, at.Y - (half / 4), half * 2, half / 2)));
                return;

            case "dot":
                Filled(medium.Ellipse(at, half / 2, half / 2));
                return;

            default:
                Filled(medium.Rectangle(box));
                return;
        }

        void Filled(LayoutShape shape)
        {
            var fill = scene.Fill(looks.Fill, box, fillColour);
            var pen = scene.Pen(looks.Line, lineColour);
            if (fill is not null || pen is not null) into.Draw(new GeometryMark(shape, fill, pen?.Stroke));
        }
    }
}
