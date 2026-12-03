using System.Globalization;
using Avalonia;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Visuals.Avalonia.Common.Converters;

/// <summary>A <see cref="ColorSpec"/> to the brush it paints — a swatch token through the live theme. The theme
/// default has no brush of its own and comes back unset, so a binding's <c>FallbackValue</c> (or the property's own
/// default) shows instead.</summary>
public sealed class ColorSpecToBrushConverter : IValueConverter
{
    public static ColorSpecToBrushConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is ColorSpec spec && spec.ToBrush() is { } brush ? brush : AvaloniaProperty.UnsetValue;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => BindingOperations.DoNothing;
}
