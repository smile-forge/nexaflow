using Avalonia.Data.Converters;
using Nexaflow.Features.Images.Model;

namespace Nexaflow.Features.Images.Views;

/// <summary>A rating as the stars over a picture show it.</summary>
public static class RatingMarks
{
    /// <summary>Whether the star numbered by the parameter is lit for the rating: every star up to the rating's.</summary>
    public static readonly IValueConverter Lit = new FuncValueConverter<PictureRating, object?, bool>(
        (rating, star) => star is not null && int.TryParse(star.ToString(), out var number) && rating.Stars >= number);
}
