using Nexaflow.Localization;

namespace Nexaflow.Features.Images.Model;

/// <summary>
/// Which pictures of a set to show, by how they are rated: all of them, those not rejected, those with at least so many stars,
/// those not rated yet, or only those rejected — the ways a reader narrows a shoot down to its keepers.
/// </summary>
public sealed record RatingFilter(string Label, Func<PictureRating, bool> Admits)
{
    /// <summary>Every way of narrowing a set, in the order a reader goes through them, worded in the reader's language now; the first shows all.</summary>
    public static IReadOnlyList<RatingFilter> Choices() =>
    [
        new(Str.Get("Images.Filter.All"), _ => true),
        new(Str.Get("Images.Filter.NotRejected"), rating => !rating.IsRejected),
        new(Str.Get("Images.Filter.OneUp"), rating => rating.Stars >= 1),
        new(Str.Get("Images.Filter.TwoUp"), rating => rating.Stars >= 2),
        new(Str.Get("Images.Filter.ThreeUp"), rating => rating.Stars >= 3),
        new(Str.Get("Images.Filter.FourUp"), rating => rating.Stars >= 4),
        new(Str.Get("Images.Filter.Five"), rating => rating.Stars >= 5),
        new(Str.Get("Images.Filter.Unrated"), rating => rating == PictureRating.None),
        new(Str.Get("Images.Filter.Rejected"), rating => rating.IsRejected),
    ];

    /// <summary>The label: what a list shows for the choice, and what assistive technology reads out for it — not the record's own dump.</summary>
    public override string ToString() => Label;
}
