using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Nexaflow.Features.Images.Views;

/// <summary>A collage card's tilt, in degrees, as the turn it is drawn with about its middle.</summary>
public static class CollageTilt
{
    public static readonly IValueConverter Turn = new FuncValueConverter<double, ITransform>(degrees => new RotateTransform(degrees));
}
