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
