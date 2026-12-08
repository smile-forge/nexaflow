using System.ComponentModel;
using System.Globalization;
using Avalonia.Data.Converters;

namespace Nexaflow.Features.Processes.Converters;

/// <summary>
/// The way a grid column is sorted, from the page's own sort: bound with the sorted column's key and whether it runs ascending,
/// the parameter naming the column's own key. Null — no chevron — for every column but the sorted one.
/// </summary>
public sealed class SortDirectionConverter : IMultiValueConverter
{
    public static readonly SortDirectionConverter Instance = new();

    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [string sorted, bool ascending] || parameter is not string key || sorted != key) return null;
        return ascending ? ListSortDirection.Ascending : ListSortDirection.Descending;
    }
}
