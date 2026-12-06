namespace Nexaflow.Interaction.Grid;

/// <summary>
/// What a column asks for: <see cref="Width"/> pixels, or with <see cref="IsStar"/> that many shares of the room the fixed
/// columns leave; held to <see cref="MinWidth"/>…<see cref="MaxWidth"/> either way.
/// </summary>
public readonly record struct ColumnSpec(double Width, bool IsStar, double MinWidth = 0, double MaxWidth = double.PositiveInfinity)
{
    public static ColumnSpec Pixels(double width, double min = 0, double max = double.PositiveInfinity) => new(width, false, min, max);

    public static ColumnSpec Star(double weight = 1, double min = 0, double max = double.PositiveInfinity) => new(weight, true, min, max);
}

/// <summary>How wide each of a grid's columns is drawn, and so where each begins.</summary>
public static class ColumnWidths
{
    /// <summary>
    /// Each column's width when the grid has <paramref name="available"/> pixels across. A fixed column takes what it asks;
    /// the star columns share what is left by their weights, a column its limits hold out of the share leaving the rest to the
    /// others. With no room left, or none known (an unbounded measure), a star column is as narrow as it may be — the grid then
    /// scrolls across rather than squeezing.
    /// </summary>
    public static double[] Resolve(IReadOnlyList<ColumnSpec> columns, double available)
    {
        var widths = new double[columns.Count];
        double fixedTotal = 0;
        var stars = new List<int>();

        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            if (column.IsStar)
            {
                stars.Add(i);
                continue;
            }
            widths[i] = Clamp(column, column.Width);
            fixedTotal += widths[i];
        }

        if (stars.Count == 0) return widths;

        var room = double.IsFinite(available) ? Math.Max(0, available - fixedTotal) : 0;

        // Shares are handed out; a column its limits clamp takes its limit and leaves the share, and the rest are shared again.
        var open = new List<int>(stars);
        while (open.Count > 0)
        {
            var weights = open.Sum(i => Math.Max(0, columns[i].Width));
            var clamped = false;

            for (var k = open.Count - 1; k >= 0; k--)
            {
                var i = open[k];
                var share = weights > 0 ? room * Math.Max(0, columns[i].Width) / weights : 0;
                var held = Clamp(columns[i], share);
                if (Math.Abs(held - share) < 0.001) continue;

                widths[i] = held;
                room = Math.Max(0, room - held);
                open.RemoveAt(k);
                clamped = true;
            }

            if (clamped) continue;
            foreach (var i in open) widths[i] = weights > 0 ? room * Math.Max(0, columns[i].Width) / weights : 0;
            break;
        }

        return widths;
    }

    /// <summary>Where each column begins, from the widths <see cref="Resolve"/> gave; one more entry gives where the last ends.</summary>
    public static double[] Offsets(IReadOnlyList<double> widths)
    {
        var offsets = new double[widths.Count + 1];
        for (var i = 0; i < widths.Count; i++) offsets[i + 1] = offsets[i] + widths[i];
        return offsets;
    }

    /// <summary>The columns any part of which lies across <paramref name="from"/>…<paramref name="to"/>; null when none does.</summary>
    public static IndexRange? Visible(IReadOnlyList<double> offsets, double from, double to)
    {
        var count = offsets.Count - 1;
        int first = -1, last = -1;
        for (var i = 0; i < count; i++)
        {
            if (offsets[i + 1] <= from || offsets[i] >= to || offsets[i + 1] <= offsets[i]) continue;
            if (first < 0) first = i;
            last = i;
        }
        return first < 0 ? null : new IndexRange(first, last);
    }

    private static double Clamp(ColumnSpec column, double width)
        => Math.Max(column.MinWidth, Math.Min(column.MaxWidth, Math.Max(0, width)));
}
