using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace Nexaflow.Visuals.Avalonia.Common.Converters;

/// <summary>
/// Two-way maps an enum value to a bool for radio-button-style toggles: returns true when the bound
/// enum equals the <c>ConverterParameter</c>; converting back returns that enum value when checked and
/// <see cref="BindingOperations.DoNothing"/> when unchecked (so the unchecked sibling never clears the source).
/// </summary>
public sealed class EnumToBoolConverter : IValueConverter
{
    public static EnumToBoolConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not null && parameter is not null
        && string.Equals(value.ToString(), parameter.ToString(), StringComparison.Ordinal);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true && parameter is not null
            ? Enum.Parse(Nullable.GetUnderlyingType(targetType) ?? targetType, parameter.ToString()!)
            : BindingOperations.DoNothing;
}
