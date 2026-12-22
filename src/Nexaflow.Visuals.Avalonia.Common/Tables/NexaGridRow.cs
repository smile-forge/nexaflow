using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Nexaflow.Interaction.Grid;
using Nexaflow.Visuals.Avalonia.Common.Tables.Automation;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

/// <summary>
/// A row of a <see cref="NexaGrid"/>: the item at <see cref="Index"/> as its data context, its cells laid out by the grid's
/// columns. A grid makes a row only while it is near the screen and hands it on to another item as it scrolls, so a row is a
/// place on screen, not an item: everything it shows follows its data context.
/// </summary>
[TemplatePart("PART_Cells", typeof(NexaGridCellsPresenter))]
[TemplatePart("PART_Section", typeof(ContentPresenter))]
[PseudoClasses(":selected", ":current", ":editing", ":lined", ":dragging", ":pending", ":motion", ":section")]
public class NexaGridRow : TemplatedControl
{
    private NexaGridCellsPresenter? _cells;
    private ContentPresenter? _section;

    internal NexaGridRow(NexaGrid grid) => Grid = grid;

    public NexaGrid Grid { get; }

    /// <summary>Which of the grid's rows this is; -1 while it waits to be used again.</summary>
    public int Index { get; internal set; } = -1;

    /// <summary>The item the row shows.</summary>
    public object? Item => DataContext;

    public bool IsSelected { get; private set; }

    /// <summary>The cells made so far, one for each column that has been on screen.</summary>
    public IEnumerable<NexaGridCell> Cells => _cells?.Cells ?? [];

    /// <summary>This row's cell in <paramref name="column"/>, made for it if it was not yet.</summary>
    public NexaGridCell? CellFor(NexaGridColumn column) => _cells?.CellFor(column, make: true);

    internal void SetSelected(bool selected)
    {
        IsSelected = selected;
        PseudoClasses.Set(":selected", selected);
    }

    internal void SetCurrent(bool current) => PseudoClasses.Set(":current", current);

    internal void SetEditing(bool editing) => PseudoClasses.Set(":editing", editing);

    internal void SetLined(bool lined) => PseudoClasses.Set(":lined", lined);

    internal void SetDragging(bool dragging) => PseudoClasses.Set(":dragging", dragging);

    internal void SetMotion(bool motion) => PseudoClasses.Set(":motion", motion);

    /// <summary>A row with no item yet — a window onto a file still reading it — shows a quiet placeholder rather than blank cells.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        RefreshPending();
        RefreshSection();
    }

    /// <summary>Says whether the row is waiting on its item — also where it was handed none, which changes no data context.</summary>
    internal void RefreshPending() => PseudoClasses.Set(":pending", Index >= 0 && DataContext is null);

    /// <summary>
    /// Says whether the row is a heading (an <see cref="IGridSection"/> item): drawn by the grid's
    /// <see cref="NexaGrid.SectionTemplate"/> across the row, its cells put away.
    /// </summary>
    internal void RefreshSection()
    {
        var heading = DataContext is IGridSection;
        if (heading != PseudoClasses.Contains(":section")) _peer?.OnHeadingChanged();
        PseudoClasses.Set(":section", heading);
        // The cells stand for an item: a heading's row puts them away and hands them nothing, so no binding in a cell — a command
        // given its row, say — ever reads a heading as the item it was written for.
        if (_cells is not null) _cells.DataContext = heading ? null : DataContext;
        if (_section is null) return;
        // The heading arrives before its template and leaves after it, so the template is only ever handed a heading.
        if (heading)
        {
            _section.Content         = DataContext;
            _section.ContentTemplate = Grid.SectionTemplate;
        }
        else
        {
            _section.ContentTemplate = null;
            _section.Content         = null;
        }
    }

    /// <summary>The columns changed: cells of columns that went are let go, and the rest laid out again.</summary>
    internal void OnColumnsChanged() => _cells?.OnColumnsChanged();

    /// <summary>The column widths or the columns on screen changed.</summary>
    internal void OnColumnLayoutChanged() => _cells?.InvalidateMeasure();

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _cells = e.NameScope.Find<NexaGridCellsPresenter>("PART_Cells");
        _cells?.Attach(this);
        _section = e.NameScope.Find<ContentPresenter>("PART_Section");
        RefreshSection();
    }

    /// <summary>The cells the row shows are others than they were: a reader asks for them again, rather than keep cells let go.</summary>
    internal void OnCellsChanged() => _peer?.OnCellsChanged();

    // Told when the row turns into a heading or back, and when its cells change, since what it hands a reader changes with them.
    private NexaGridRowAutomationPeer? _peer;

    protected override AutomationPeer OnCreateAutomationPeer() => _peer = new NexaGridRowAutomationPeer(this);
}

/// <summary>
/// Lays a row's cells out at the grid's column offsets, and makes a cell only for a column on screen — so a table hundreds of
/// columns wide costs a row only the cells that can be seen. The cell naming the row, and the one the keyboard is in, are
/// always made, since UI Automation reads them whether or not they are on screen.
/// </summary>
public sealed class NexaGridCellsPresenter : Panel
{
    private readonly Dictionary<NexaGridColumn, NexaGridCell> _cells = [];
    private NexaGridRow? _row;

    internal IEnumerable<NexaGridCell> Cells => _cells.Values;

    internal void Attach(NexaGridRow row)
    {
        _row = row;
        InvalidateMeasure();
    }

    internal NexaGridCell? CellFor(NexaGridColumn column, bool make)
    {
        if (_cells.TryGetValue(column, out var cell)) return cell;
        if (!make || _row is null || column.Grid != _row.Grid) return null;

        cell = new NexaGridCell(column) { Row = _row };
        _cells.Add(column, cell);
        Children.Add(cell);
        _row.Grid.OnCellMade(_row, cell);
        return cell;
    }

    internal void OnColumnsChanged()
    {
        if (_row is null) return;
        foreach (var (column, cell) in _cells.ToList())
        {
            if (column.Grid == _row.Grid) continue;
            _cells.Remove(column);
            Children.Remove(cell);
        }
        _row.OnCellsChanged();
        InvalidateMeasure();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_row is null) return default;
        var grid = _row.Grid;
        var columns = grid.Columns;
        var shown = grid.ColumnsOnScreen;
        double height = 0;
        var changed = false;

        for (var i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            var wanted = shown is { } range && range.Contains(i) || grid.MustMakeCell(_row, column);
            var made = _cells.Count;
            var cell = CellFor(column, make: wanted);
            if (cell is null) continue;

            changed |= _cells.Count != made || cell.IsVisible != wanted;
            cell.IsVisible = wanted;
            if (!wanted) continue;
            cell.Measure(new Size(column.ActualWidth, availableSize.Height));
            height = Math.Max(height, cell.DesiredSize.Height);
        }

        if (changed) _row.OnCellsChanged();
        return new Size(grid.ColumnsWidth, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_row is null) return finalSize;
        foreach (var (column, cell) in _cells)
        {
            if (!cell.IsVisible || column.DisplayIndex < 0) continue;
            cell.Arrange(new Rect(_row.Grid.ColumnOffset(column.DisplayIndex), 0, column.ActualWidth, finalSize.Height));
        }
        return finalSize;
    }
}
