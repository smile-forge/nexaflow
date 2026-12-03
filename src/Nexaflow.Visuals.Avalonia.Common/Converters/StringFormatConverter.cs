using System.Globalization;
using Avalonia.Data.Converters;

namespace Nexaflow.Visuals.Avalonia.Common.Converters;

/// <summary>
/// Formats a bound value with the <c>ConverterParameter</c> as a composite format string (e.g. parameter
/// <c>"{0} Workspace"</c>). For a target that is object-typed (a tooltip, a content), where a binding's own
/// <c>StringFormat</c> is not what the target receives.
/// </summary>
public sealed class StringFormatConverter : IValueConverter
{
    public static StringFormatConverter Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => parameter is string fmt ? string.Format(culture, fmt, value) : value?.ToString();

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
