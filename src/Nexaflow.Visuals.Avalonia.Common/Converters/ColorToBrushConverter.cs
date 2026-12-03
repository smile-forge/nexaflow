using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace Nexaflow.Visuals.Avalonia.Common.Converters;

/// <summary>A <see cref="Color"/> to an immutable brush of it, for a template that binds a colour where a brush is drawn.</summary>
public sealed class ColorToBrushConverter : IValueConverter
{
    public static ColorToBrushConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Color color ? new ImmutableSolidColorBrush(color) : AvaloniaProperty.UnsetValue;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
