using Nexaflow.Markdown.Docx.Charts;

namespace Nexaflow.Markdown.Layout.Docx.Charts;

/// <summary>How an axis measures what it shows out along its length: a share of the length, from its start, for each place along it.</summary>
internal abstract class ChartScale(bool reversed)
{
    /// <summary>Whether it runs from its greatest to its least.</summary>
    public bool Reversed { get; } = reversed;

    /// <summary>The share of the axis' length, from its start, that <paramref name="at"/> stands at.</summary>
    public double Share(double at)
    {
        var share = Along(at);
        return Reversed ? 1 - share : share;
    }

    /// <summary>The share <paramref name="at"/> stands at, the axis running from its least.</summary>
    protected abstract double Along(double at);
}

/// <summary>
/// A value axis' scale: the least and greatest it shows, how far apart its major and minor ticks are, and whether it counts in powers of a
/// base — worked out as Excel works it out where the axis does not say.
/// </summary>
internal sealed class ChartValueScale(double min, double max, double major, double minor, double? logBase, bool reversed) : ChartScale(reversed)
{
    public double Min { get; } = min;

    public double Max { get; } = max;

    /// <summary>How far apart the major ticks are — for a scale in powers, the factor between them.</summary>
    public double Major { get; } = major;

    public double Minor { get; } = minor;

    public double? LogBase { get; } = logBase;

    protected override double Along(double at)
    {
        if (LogBase is { } logBase)
        {
            if (at <= 0) return 0;
            var (low, high) = (Math.Log(Min, logBase), Math.Log(Max, logBase));
            return high <= low ? 0 : (Math.Log(at, logBase) - low) / (high - low);
        }

        return Max <= Min ? 0 : (at - Min) / (Max - Min);
    }

    /// <summary><paramref name="value"/> kept within the scale.</summary>
    public double Within(double value) => Math.Clamp(value, Min, Max);

    /// <summary>Where each major tick stands, least to greatest.</summary>
    public IEnumerable<double> MajorTicks() => Ticks(Major);

    /// <summary>Where each minor tick stands, least to greatest.</summary>
    public IEnumerable<double> MinorTicks() => Ticks(Minor);

    private IEnumerable<double> Ticks(double step)
    {
        if (LogBase is { } logBase)
        {
            // A scale in powers ticks at each power, and its minor ticks at the whole multiples between.
            var factor = step == Minor ? logBase : Math.Max(Major, logBase);
            for (var value = Min; value <= Max * 1.000001 && value > 0; value *= factor)
            {
                if (step == Minor)
                    for (var multiple = 2; multiple < logBase && value * multiple < Max; multiple++) yield return value * multiple;
                else yield return value;
            }

            yield break;
        }

        if (step <= 0 || Max <= Min) yield break;

        var count = (int)Math.Min(1000, Math.Floor(((Max - Min) / step) + 1e-9));
        for (var at = 0; at <= count; at++) yield return Min + (at * step);
    }

    /// <summary>
    /// The scale an axis takes for values from <paramref name="low"/> to <paramref name="high"/>: what it says of its least, greatest and
    /// units, and the rest worked out as Excel does — nought taken in where the values are near enough to it (their spread more than a sixth of
    /// their greatest), a margin left above the greatest, the major unit the least of 1, 2 or 5 times a power of ten that fits no more ticks
    /// than <paramref name="length"/> has room for labels <paramref name="labelHeight"/> tall, the ends on whole units.
    /// </summary>
    public static ChartValueScale Of(ChartAxis axis, double low, double high, double length, double labelHeight, bool percent)
    {
        if (double.IsNaN(low) || double.IsNaN(high) || low > high) (low, high) = (0, 0);

        // Values so great their spread is no number are scaled as the greatest whose is.
        (low, high) = (Math.Clamp(low, -1e300, 1e300), Math.Clamp(high, -1e300, 1e300));

        if (axis.LogBase is { } logBase) return Logarithmic(axis, low, high, logBase);

        if (percent)
        {
            low = Math.Min(low, 0);
            high = Math.Max(high, 0);
        }

        var min = axis.Min;
        var max = axis.Max;
        if (min is { } fixedMin && max is { } fixedMax && fixedMax <= fixedMin) max = fixedMin + 1;

        // Excel takes nought in where the values all stand one side of it and are spread over more than a sixth of their reach from it.
        var lower = min ?? low;
        var upper = max ?? high;
        if (min is null && low >= 0 && high > 0 && (high - low) / high >= 1.0 / 6) lower = 0;
        else if (min is null && low >= 0 && high > 0) lower = low - ((high - low) / 2);
        if (max is null && high <= 0 && low < 0 && (high - low) / -low >= 1.0 / 6) upper = 0;
        else if (max is null && high <= 0 && low < 0) upper = high + ((high - low) / 2);

        if (min is null && max is null && lower == upper)
        {
            if (lower == 0) upper = 1;
            else if (lower > 0) lower = 0;
            else upper = 0;
        }
        else if (lower >= upper)
        {
            if (min is null) lower = upper - Math.Max(1, Math.Abs(upper));
            else upper = lower + Math.Max(1, Math.Abs(lower));
        }

        // A margin of a twentieth of the spread beyond the greatest and the least, where they are not nought.
        var spread = upper - lower;
        var paddedUpper = max is null && upper != 0 ? upper + (0.05 * spread) : upper;
        var paddedLower = min is null && lower != 0 && lower < 0 ? lower - (0.05 * spread) : lower;

        var intervals = Math.Clamp((int)Math.Floor(length / Math.Max(labelHeight * 1.5, 1)), 2, 10);
        var major = axis.MajorUnit ?? Nice((paddedUpper - paddedLower) / intervals);
        if (percent && axis.MajorUnit is null) major = Math.Max(major, 0.1);

        // Whole units at both ends, and a unit's worth of room where the greatest falls exactly on one.
        var start = min ?? Math.Floor((paddedLower / major) + 1e-9) * major;
        var end = max ?? Math.Ceiling((paddedUpper / major) - 1e-9) * major;
        if (max is null && end < paddedUpper) end += major;
        if (percent)
        {
            if (min is null) start = Math.Max(start, -1);
            if (max is null) end = Math.Min(end, 1);
        }

        if (end <= start) end = start + major;
        if ((end - start) / major > 1000) major = Nice((end - start) / 10);

        var minor = axis.MinorUnit ?? major / 5;
        return new ChartValueScale(start, end, major, minor, null, axis.Reversed);
    }

    /// <summary>A scale in powers of <paramref name="logBase"/>: from the power at or below the least value to the power at or above the greatest.</summary>
    private static ChartValueScale Logarithmic(ChartAxis axis, double low, double high, double logBase)
    {
        if (high <= 0) high = logBase;
        if (low <= 0) low = Math.Min(1, high);

        var min = axis.Min is > 0 and var fixedMin ? fixedMin : Math.Pow(logBase, Math.Floor(Math.Log(low, logBase) + 1e-9));
        var max = axis.Max is > 0 and var fixedMax ? fixedMax : Math.Pow(logBase, Math.Ceiling(Math.Log(high, logBase) - 1e-9));
        if (max <= min) max = min * logBase;

        var major = axis.MajorUnit is > 1 and var unit ? unit : logBase;
        return new ChartValueScale(min, max, major, axis.MinorUnit ?? 0, logBase, axis.Reversed);
    }

    /// <summary>The least of 1, 2 or 5 times a power of ten that is at least <paramref name="step"/>.</summary>
    public static double Nice(double step)
    {
        if (step <= 0 || double.IsNaN(step) || double.IsInfinity(step)) return 1;

        var power = Math.Pow(10, Math.Floor(Math.Log10(step)));
        foreach (var multiple in (double[])[1, 2, 5, 10])
            if (multiple * power >= step * (1 - 1e-9)) return multiple * power;

        return 10 * power;
    }
}

/// <summary>
/// A category axis' scale: how many places it has, and whether its categories stand between its ticks — bars in slots — or on them; for
/// dates, the date its first place stands for and the time each place is.
/// </summary>
internal sealed class ChartCategoryScale(int count, bool between, bool reversed, double? first, string? unit) : ChartScale(reversed)
{
    /// <summary>How many places the axis has.</summary>
    public int Count { get; } = Math.Max(1, count);

    /// <summary>Whether categories stand between ticks, each in a slot of its own.</summary>
    public bool Between { get; } = between;

    /// <summary>For a date axis, the date its first place stands for, as a serial number; null for categories.</summary>
    public double? First { get; } = first;

    /// <summary>For a date axis, the time a place stands for: <c>days</c>, <c>months</c> or <c>years</c>.</summary>
    public string? Unit { get; } = unit;

    /// <summary>The share of the axis one category's slot takes.</summary>
    public double Slot => Between ? 1.0 / Count : Count <= 1 ? 1 : 1.0 / (Count - 1);

    /// <summary>The share at which a category placed at <paramref name="at"/> (its place, counted from nought, or between) stands.</summary>
    protected override double Along(double at) => Between ? (at + 0.5) / Count : Count <= 1 ? 0.5 : at / (Count - 1);

    /// <summary>The share at which the edge before place <paramref name="at"/> stands — where a tick between categories is.</summary>
    public double Edge(double at)
    {
        var share = Between ? at / Count : Count <= 1 ? 0 : (at - 0.5) / (Count - 1);
        share = Math.Clamp(share, 0, 1);
        return Reversed ? 1 - share : share;
    }

    /// <summary>Where point <paramref name="index"/> of a series stands: its place, or for a date axis, the place its date falls in.</summary>
    public double Place(int index, ChartData? categories, bool date1904)
    {
        if (First is not { } first || categories?.Number(index) is not { } date) return index;

        return Unit switch
        {
            "months" => Months(first, date, date1904),
            "years" => ChartNumberFormat.Moment(date, date1904).Year - ChartNumberFormat.Moment(first, date1904).Year,
            _ => Math.Floor(date) - Math.Floor(first),
        };
    }

    /// <summary>How many whole months from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static int Months(double from, double to, bool date1904)
    {
        var start = ChartNumberFormat.Moment(from, date1904);
        var end = ChartNumberFormat.Moment(to, date1904);
        return ((end.Year - start.Year) * 12) + end.Month - start.Month;
    }

    /// <summary>
    /// The scale a category axis takes for <paramref name="categories"/>, <paramref name="count"/> of them: on a date axis, a place for
    /// each unit of time from the first date to the last — the unit the axis names, else days, months or years as the dates are spread.
    /// </summary>
    public static ChartCategoryScale Of(ChartAxis axis, ChartData? categories, int count, bool between, bool date1904)
    {
        var dated = axis.Kind == "dateAx" && categories is { Numeric: true } && Enumerable.Range(0, categories.Count).Any(at => categories.Number(at) is not null);
        if (!dated) return new ChartCategoryScale(count, between, axis.Reversed, null, null);

        var dates = Enumerable.Range(0, categories!.Count).Select(categories.Number).Where(date => date is not null).Select(date => date!.Value).ToList();
        var first = axis.Min ?? dates.Min();
        var last = axis.Max ?? dates.Max();

        var unit = axis.BaseTimeUnit ?? Usual(dates);
        var places = unit switch
        {
            "months" => Months(first, last, date1904) + 1,
            "years" => ChartNumberFormat.Moment(last, date1904).Year - ChartNumberFormat.Moment(first, date1904).Year + 1,
            _ => (int)(Math.Floor(last) - Math.Floor(first)) + 1,
        };

        return new ChartCategoryScale(Math.Clamp(places, 1, 100000), between, axis.Reversed, first, unit);
    }

    /// <summary>The unit of time the dates are written in: days where any two fall in one month, months where any two fall in one year, else years.</summary>
    private static string Usual(List<double> dates)
    {
        var ordered = dates.Select(Math.Floor).Distinct().Order().ToList();
        var least = double.MaxValue;
        for (var at = 1; at < ordered.Count; at++) least = Math.Min(least, ordered[at] - ordered[at - 1]);

        return least < 28 ? "days" : least < 365 ? "months" : "years";
    }
}
