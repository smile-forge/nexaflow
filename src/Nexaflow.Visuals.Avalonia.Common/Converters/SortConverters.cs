using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;

namespace Nexaflow.Visuals.Avalonia.Common.Converters;

/// <summary>
/// Sort-direction glyph for a sortable column's header. Bound values: [0] active sort key (string),
/// [1] ascending (bool), [2] this column's key (string). Returns ▲ / ▼ for the active column,
/// ↕ for an inactive (but sortable) column.
/// </summary>
public sealed class SortGlyphConverter : IMultiValueConverter
{
    public static readonly SortGlyphConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Count < 3) return "↕";
        var active = values[0] as string;
        var key    = values[2] as string;
        if (string.IsNullOrEmpty(key) || !string.Equals(active, key, StringComparison.Ordinal))
            return "↕";
        return values[1] is bool b && b ? "▲" : "▼";
    }
}

/// <summary>
/// Brush for the sort glyph: accent when this column is the active sort, dim otherwise, in the application's current theme.
/// Bound values: [0] active sort key (string), [1] this column's key (string).
/// </summary>
public sealed class SortBrushConverter : IMultiValueConverter
{
    public static readonly SortBrushConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        bool active = values.Count >= 2
                      && values[1] is string key && !string.IsNullOrEmpty(key)
                      && string.Equals(values[0] as string, key, StringComparison.Ordinal);
        return Application.Current is { } app && app.TryGetResource(active ? "AccentBrush" : "TextMutedBrush", app.ActualThemeVariant, out var brush)
            ? brush
            : AvaloniaProperty.UnsetValue;
    }
}
