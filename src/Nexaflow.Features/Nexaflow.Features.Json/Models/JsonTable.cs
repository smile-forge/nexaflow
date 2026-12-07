using System.Globalization;
using Nexaflow.Interaction;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Features.Json.Models;

/// <summary>
/// An array read as a table: one column per key its objects hold, in the order the keys first appear, and one row per item, each
/// cell the item's value under that key — a nested value as its size (<c>{ 4 }</c>, <c>[ 12 ]</c>), a key the item lacks as a blank.
/// An item that is not an object stands in the first column.
/// <para>
/// A snapshot of the array as it was when tabled; its rows can be put in the order of any column, numbers by value and words by
/// their letters, without touching the document.
/// </para>
/// </summary>
internal sealed class JsonTable
{
    private JsonTable(IReadOnlyList<string> columns, IEnumerable<JsonTableRow> rows)
    {
        Columns = columns;
        Rows    = new JsonTableRows(columns);
        Rows.AddRange(rows);
    }

    /// <summary>The keys, one column each, in the order they first appear.</summary>
    public IReadOnlyList<string> Columns { get; }

    /// <summary>The items, one row each.</summary>
    public JsonTableRows Rows { get; }

    /// <summary>Whether <paramref name="node"/> can be tabled: an array holding at least one object, so there is a column to show.</summary>
    public static bool CanTable(JsonNodeModel? node)
        => node is JsonArrayNodeModel array && array.Children.OfType<JsonObjectNodeModel>().Any();

    /// <summary><paramref name="array"/> as a table, or null when none of its items is an object and so no column exists.</summary>
    public static JsonTable? Of(JsonArrayNodeModel array)
    {
        var columns = ColumnsOf(array.Children);
        if (columns.Count == 0) return null;
        return new JsonTable(columns, array.Children
            .Where(c => c is not VirtualJsonNodeModel)
            .Select((c, place) => new JsonTableRow(c, CellsOf(c, columns), place)));
    }

    /// <summary>Every key the objects among <paramref name="items"/> hold, each once, in the order it first appears.</summary>
    public static IReadOnlyList<string> ColumnsOf(IEnumerable<JsonNodeModel> items)
    {
        var keys = new List<string>();
        var seen = new HashSet<string>();
        foreach (var item in items.OfType<JsonObjectNodeModel>())
            foreach (var child in item.Children)
                if (child.Key is not null && seen.Add(child.Key))
                    keys.Add(child.Key);
        return keys;
    }

    /// <summary><paramref name="item"/>'s cells under <paramref name="columns"/>.</summary>
    public static IReadOnlyList<string> CellsOf(JsonNodeModel item, IReadOnlyList<string> columns)
    {
        var cells = new string[columns.Count];
        Array.Fill(cells, string.Empty);

        if (item is JsonObjectNodeModel obj)
        {
            var byKey = new Dictionary<string, JsonNodeModel>();
            foreach (var child in obj.Children)
                if (child.Key is not null) byKey.TryAdd(child.Key, child);
            for (var i = 0; i < columns.Count; i++)
                if (byKey.TryGetValue(columns[i], out var value)) cells[i] = Summary(value);
        }
        else if (cells.Length > 0)
        {
            cells[0] = Summary(item);
        }
        return cells;
    }

    /// <summary>A value as one cell shows it: a scalar as it is written, a container by its size.</summary>
    private static string Summary(JsonNodeModel node) => node switch
    {
        JsonValueNodeModel v  => v.DisplayValue,
        JsonObjectNodeModel o => $"{{ {o.Children.Count} }}",
        JsonArrayNodeModel a  => $"[ {a.Children.Count} ]",
        _                     => "…",
    };
}

/// <summary>
/// One item of a <see cref="JsonTable"/>: the node it is, its cells, column by column, and its place among the array's tabled
/// items — the order the table returns to when no column orders it.
/// </summary>
public sealed record JsonTableRow(JsonNodeModel Node, IReadOnlyList<string> Cells, int Place);

/// <summary>
/// A table's rows, which a grid hands its sorting to: by a column's key, numbers by value — <c>9</c> before <c>10</c> — and anything
/// else by its letters, a blank last whichever way. Ordering is stable, so rows that tie keep the order the array gave them.
/// </summary>
internal sealed class JsonTableRows(IReadOnlyList<string> columns) : RangeObservableCollection<JsonTableRow>, ISortableRows
{
    public void SortBy(string key, bool ascending)
    {
        var column = IndexOfColumn(key);
        if (column < 0) return;

        var ordered = this.Select((row, at) => (row, at))
                          .OrderBy(r => r.row.Cells[column], new CellOrder(ascending))
                          .ThenBy(r => r.at)
                          .Select(r => r.row)
                          .ToList();
        ReplaceAll(ordered);
    }

    /// <summary>The rows in the array's order again.</summary>
    public void RestoreOwnOrder() => ReplaceAll([.. this.OrderBy(row => row.Place)]);

    private int IndexOfColumn(string key)
    {
        for (var i = 0; i < columns.Count; i++)
            if (string.Equals(columns[i], key, StringComparison.Ordinal)) return i;
        return -1;
    }

    private sealed class CellOrder(bool ascending) : IComparer<string>
    {
        public int Compare(string? x, string? y)
        {
            var xBlank = string.IsNullOrEmpty(x);
            var yBlank = string.IsNullOrEmpty(y);
            if (xBlank || yBlank) return xBlank == yBlank ? 0 : xBlank ? 1 : -1;

            var order = AsNumber(x!) is { } a && AsNumber(y!) is { } b
                ? a.CompareTo(b)
                : string.Compare(Unquoted(x!), Unquoted(y!), StringComparison.CurrentCultureIgnoreCase);
            return ascending ? order : -order;
        }

        private static double? AsNumber(string cell)
            => double.TryParse(cell, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n : null;

        private static string Unquoted(string cell)
            => cell.Length >= 2 && cell[0] == '"' && cell[^1] == '"' ? cell[1..^1] : cell;
    }
}
