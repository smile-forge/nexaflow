using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;

using Nexaflow.Features.Hdf5.Models;
using Nexaflow.Features.Hdf5.ViewModels;
using Nexaflow.Localization;
using Nexaflow.Visuals.Avalonia.Common.Tables;

namespace Nexaflow.Features.Hdf5.Views;

/// <summary>
/// A dataset grid's columns from its table's headings: first the row's index, counted from 0 as HDF5's indices are, naming the row for a
/// screen reader and for digits typed into the grid; then one text column per heading, reading the row's cell in its place (<c>row[i]</c>).
/// <para>
/// Set on a <see cref="NexaGrid"/> as attached properties, so a grid whose columns are only known from the data — a record's fields, a
/// window of indices along a dimension — still declares itself in markup. Headings of the same count only rename the columns there are,
/// so moving the window of columns across wide data keeps each column's width.
/// </para>
/// </summary>
public static class Hdf5GridColumns
{
    /// <summary>The headings, one column each, in order.</summary>
    public static readonly AttachedProperty<IReadOnlyList<string>?> HeadersProperty =
        AvaloniaProperty.RegisterAttached<NexaGrid, IReadOnlyList<string>?>("Headers", typeof(Hdf5GridColumns));

    /// <summary>How wide each heading's column starts.</summary>
    public static readonly AttachedProperty<double> ColumnWidthProperty =
        AvaloniaProperty.RegisterAttached<NexaGrid, double>("ColumnWidth", typeof(Hdf5GridColumns), 110);

    private const double IndexWidth = 72;

    static Hdf5GridColumns()
    {
        HeadersProperty.Changed.AddClassHandler<NexaGrid>((grid, _) => Build(grid));
        ColumnWidthProperty.Changed.AddClassHandler<NexaGrid>((grid, _) => Build(grid));
    }

    public static IReadOnlyList<string>? GetHeaders(NexaGrid grid) => grid.GetValue(HeadersProperty);
    public static void SetHeaders(NexaGrid grid, IReadOnlyList<string>? headers) => grid.SetValue(HeadersProperty, headers);

    public static double GetColumnWidth(NexaGrid grid) => grid.GetValue(ColumnWidthProperty);
    public static void SetColumnWidth(NexaGrid grid, double width) => grid.SetValue(ColumnWidthProperty, width);

    private static void Build(NexaGrid grid)
    {
        var headers = GetHeaders(grid) ?? [];
        var width   = GetColumnWidth(grid);

        if (grid.Columns.Count == headers.Count + 1 && grid.Columns.Skip(1).All(c => c.Width.Value == width))
        {
            for (int i = 0; i < headers.Count; i++) grid.Columns[i + 1].Header = headers[i];
            return;
        }

        grid.Columns.Clear();
        if (headers.Count == 0) return;

        grid.Columns.Add(IndexColumn());
        for (int i = 0; i < headers.Count; i++)
        {
            grid.Columns.Add(new NexaGridTextColumn
            {
                Header   = headers[i],
                Text     = new ReflectionBinding($"[{i}]"),
                Width    = new GridLength(width),
                MinWidth = 40,
            });
        }
    }

    /// <summary>The row's index, muted beside the values it stands for.</summary>
    private static NexaGridTemplateColumn IndexColumn() => new()
    {
        Header       = Str.Get("Hdf5.Table.Index"),
        Text         = new ReflectionBinding(nameof(Hdf5TableRow.Index)),
        NamesRow     = true,
        SortKey      = Hdf5TableRows.IndexKey,
        CanSort      = false,
        CanReorder   = false,
        Width        = new GridLength(IndexWidth),
        MinWidth     = 40,
        CellTemplate = new FuncDataTemplate<Hdf5TableRow>((_, _) => new TextBlock
        {
            Classes                     = { "index" },
            HorizontalAlignment         = HorizontalAlignment.Right,
            VerticalAlignment           = VerticalAlignment.Center,
            [!TextBlock.TextProperty]   = new ReflectionBinding(nameof(Hdf5TableRow.Index)),
        }),
    };
}
