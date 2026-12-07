using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Threading;

using Nexaflow.Visuals.Avalonia.Common.Tables;

namespace Nexaflow.Features.Json.Views;

/// <summary>
/// A grid's columns from a table's keys: one text column per key, headed by it and reading the row's cell in its place
/// (<c>Cells[i]</c>), the first naming the row for a screen reader. Each is sized to what it shows once its rows are drawn.
/// <para>
/// Set on a <see cref="NexaGrid"/> as attached properties, so a grid whose columns are only known from the data — the keys a JSON
/// array's objects hold — still declares itself in markup, and a grid recycled for another row rebuilds for that row's keys.
/// <see cref="SortableProperty"/> offers a header click to order the rows by that column, for rows that sort themselves.
/// </para>
/// </summary>
public static class JsonGridColumns
{
    /// <summary>The keys, one column each, in order.</summary>
    public static readonly AttachedProperty<IReadOnlyList<string>?> KeysProperty =
        AvaloniaProperty.RegisterAttached<NexaGrid, IReadOnlyList<string>?>("Keys", typeof(JsonGridColumns));

    /// <summary>Whether a header click orders the rows by its column.</summary>
    public static readonly AttachedProperty<bool> SortableProperty =
        AvaloniaProperty.RegisterAttached<NexaGrid, bool>("Sortable", typeof(JsonGridColumns));

    static JsonGridColumns()
    {
        KeysProperty.Changed.AddClassHandler<NexaGrid>((grid, _) => Build(grid));
        SortableProperty.Changed.AddClassHandler<NexaGrid>((grid, _) => Build(grid));
    }

    public static IReadOnlyList<string>? GetKeys(NexaGrid grid) => grid.GetValue(KeysProperty);
    public static void SetKeys(NexaGrid grid, IReadOnlyList<string>? keys) => grid.SetValue(KeysProperty, keys);

    public static bool GetSortable(NexaGrid grid) => grid.GetValue(SortableProperty);
    public static void SetSortable(NexaGrid grid, bool sortable) => grid.SetValue(SortableProperty, sortable);

    private static void Build(NexaGrid grid)
    {
        var keys     = GetKeys(grid) ?? [];
        var sortable = GetSortable(grid);

        grid.Columns.Clear();
        for (var i = 0; i < keys.Count; i++)
        {
            grid.Columns.Add(new NexaGridTextColumn
            {
                Header   = keys[i],
                Text     = new ReflectionBinding($"Cells[{i}]"),
                Width    = new GridLength(120),
                MinWidth = 48,
                NamesRow = i == 0,
                SortKey  = sortable ? keys[i] : null,
                CanSort  = sortable,
            });
        }

        // Each column to the width of what it shows, once the rows in view are drawn.
        if (keys.Count > 0)
            Dispatcher.UIThread.Post(() =>
            {
                foreach (var column in grid.Columns) grid.AutoFit(column);
            }, DispatcherPriority.Loaded);
    }
}
