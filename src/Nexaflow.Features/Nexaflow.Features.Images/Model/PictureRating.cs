namespace Nexaflow.Features.Images.Model;

/// <summary>
/// How a reader has judged a picture, on the scale File Explorer, Lightroom and Bridge share: unrated, one to five stars, or
/// rejected. Kept in the picture's own file, so it goes wherever the picture goes and every one of them reads it.
/// </summary>
public readonly record struct PictureRating
{
    private PictureRating(int stars) => Stars = stars;

    /// <summary>−1 rejected, 0 unrated, 1 to 5 stars.</summary>
    public int Stars { get; }

    public static PictureRating None => default;

    public static PictureRating Rejected { get; } = new(-1);

    public static PictureRating FromStars(int stars) => new(Math.Clamp(stars, -1, 5));

    public bool IsRejected => Stars < 0;

    public bool IsRated => Stars > 0;

    /// <summary>
    /// The same judgement as Windows keeps it beside the stars, a percentage — 1, 25, 50, 75 or 99; none for a picture unrated or
    /// rejected, which Windows has no number for.
    /// </summary>
    public int? Percent => Stars switch { 1 => 1, 2 => 25, 3 => 50, 4 => 75, 5 => 99, _ => null };

    /// <summary>Windows' percentage read back as stars, by the bands Windows itself reads it with.</summary>
    public static PictureRating FromPercent(int percent) => percent switch
    {
        <= 0  => None,
        <= 12 => FromStars(1),
        <= 37 => FromStars(2),
        <= 62 => FromStars(3),
        <= 87 => FromStars(4),
        _     => FromStars(5),
    };
}
