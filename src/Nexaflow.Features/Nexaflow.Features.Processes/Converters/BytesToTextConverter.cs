using System.Globalization;
using Avalonia.Data.Converters;
using Nexaflow.Features.Processes.Models;

namespace Nexaflow.Features.Processes.Converters;

/// <summary>A byte count as a compact size, e.g. <c>1.2 MB</c>, as <see cref="ProcessWords.Bytes"/> words it; blank for none.</summary>
public sealed class BytesToTextConverter : IValueConverter
{
    public static readonly BytesToTextConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => ProcessWords.Bytes(value switch { long l => l, int i => i, double d => (long)d, _ => 0 });

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
