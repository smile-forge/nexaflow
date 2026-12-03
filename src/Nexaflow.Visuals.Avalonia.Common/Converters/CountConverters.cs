using Avalonia.Data.Converters;

namespace Nexaflow.Visuals.Avalonia.Common.Converters;

/// <summary>
/// Whether a count shows something: bound to <c>IsVisible</c>, which is a bool in Avalonia rather than a three-state
/// visibility. The rest of the WPF library's show/hide converters are Avalonia's own: a bool binds <c>IsVisible</c> as it is,
/// and its inverse is <see cref="BoolConverters.Not"/>; a value present or absent is <see cref="ObjectConverters.IsNotNull"/>
/// and <see cref="ObjectConverters.IsNull"/>; words present are <see cref="StringConverters.IsNotNullOrEmpty"/>.
/// </summary>
public static class CountConverters
{
    /// <summary>A count above zero: there is something to show.</summary>
    public static readonly IValueConverter IsPositive = new FuncValueConverter<int, bool>(count => count > 0);

    /// <summary>A count of zero: what stands in while there is nothing — an empty state.</summary>
    public static readonly IValueConverter IsZero = new FuncValueConverter<int, bool>(count => count == 0);
}
