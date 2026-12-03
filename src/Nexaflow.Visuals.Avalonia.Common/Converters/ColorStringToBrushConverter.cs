using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Visuals.Avalonia.Common.Converters;

/// <summary>A colour written as text (<c>#AARRGGBB</c>, <c>#RRGGBB</c> or a colour's name) to a brush of it; anything
/// unreadable is transparent. Back, a solid brush is its <c>#AARRGGBB</c>.</summary>
public sealed class ColorStringToBrushConverter : IValueConverter
{
    public static ColorStringToBrushConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => new ImmutableSolidColorBrush(value is string text && Color.TryParse(text, out var color) ? color : Colors.Transparent);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is ISolidColorBrush brush ? ColorHex.Format(brush.Color) : "#00000000";
}
