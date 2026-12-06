namespace Nexaflow.Interaction.Grid;

/// <summary>What a grid's selection picks out: whole rows, whole columns, or cells.</summary>
public enum GridSelectionUnit
{
    Row,
    Column,
    Cell,
}

/// <summary>How much a grid's selection can hold: one, or as many as a Ctrl- or Shift-click adds.</summary>
public enum GridSelectionMode
{
    Single,
    Extended,
}

/// <summary>A cell of a grid by its row and column index; -1 for either is none.</summary>
public readonly record struct GridCell(int Row, int Column)
{
    public static GridCell None { get; } = new(-1, -1);

    public bool IsNone => Row < 0 && Column < 0;
}

/// <summary>A rectangle of cells: the rows and the columns it spans.</summary>
public readonly record struct CellBlock(IndexRange Rows, IndexRange Columns)
{
    public bool Contains(int row, int column) => Rows.Contains(row) && Columns.Contains(column);
}

/// <summary>What a change to a <see cref="GridSelection"/> touched.</summary>
public sealed class GridSelectionChangedEventArgs(bool selection, bool current) : EventArgs
{
    /// <summary>What is selected changed.</summary>
    public bool Selection { get; } = selection;

    /// <summary>The current cell — where the keyboard is — moved.</summary>
    public bool Current { get; } = current;
}

/// <summary>
/// What a grid has selected, and where its keyboard is — by index, never by item, so it costs the same over a million rows as
/// over ten and holds for rows a virtualizing grid has never made. It follows the rows and the columns as they are inserted,
/// removed and moved, and forgets everything when a list is replaced wholesale.
/// <para>
/// The gestures are a spreadsheet's and Explorer's: <see cref="Select"/> is a plain click or move, which leaves just that;
/// <see cref="Toggle"/> a Ctrl-click; <see cref="ExtendTo"/> a Shift-click, covering everything from the anchor — the last
/// plain or Ctrl click — to where it lands; <see cref="MoveCurrent"/> a Ctrl+arrow, which moves the keyboard and leaves the
/// selection. In <see cref="GridSelectionMode.Single"/> each of them selects one thing at most.
/// </para>
/// </summary>
public sealed class GridSelection
{
    private readonly IndexRanges _rows = new();
    private readonly IndexRanges _columns = new();
    private readonly List<CellBlock> _cells = [];

    private int _deferred;
    private bool _pendingSelection, _pendingCurrent;

    /// <summary>Raised once each change is complete — once for a whole <see cref="Defer"/>red batch.</summary>
    public event EventHandler<GridSelectionChangedEventArgs>? Changed;

    /// <summary>What a selection picks out. Changing it lets go of everything selected.</summary>
    public GridSelectionUnit Unit
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            ClearSelection();
        }
    } = GridSelectionUnit.Row;

    /// <summary>How much a selection can hold. Changing it lets go of everything selected.</summary>
    public GridSelectionMode Mode
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            ClearSelection();
        }
    } = GridSelectionMode.Extended;

    public int RowCount { get; private set; }

    public int ColumnCount { get; private set; }

    /// <summary>Where the keyboard is: the cell that arrows move from, Enter acts on and an edit opens in.</summary>
    public GridCell Current { get; private set; } = GridCell.None;

    /// <summary>Where a Shift-click extends from.</summary>
    public GridCell Anchor { get; private set; } = GridCell.None;

    /// <summary>The selected rows, when the selection picks out rows.</summary>
    public IndexRanges Rows => _rows;

    /// <summary>The selected columns, when the selection picks out columns.</summary>
    public IndexRanges Columns => _columns;

    /// <summary>The selected cells, as the blocks they were selected in, when the selection picks out cells.</summary>
    public IReadOnlyList<CellBlock> Cells => _cells;

    public bool IsEmpty => _rows.IsEmpty && _columns.IsEmpty && _cells.Count == 0;

    public bool IsRowSelected(int row) => Unit == GridSelectionUnit.Row && _rows.Contains(row);

    public bool IsColumnSelected(int column) => Unit == GridSelectionUnit.Column && _columns.Contains(column);

    /// <summary>Whether the cell is selected — by its row, its column or itself, whichever the selection picks out.</summary>
    public bool IsCellSelected(int row, int column) => Unit switch
    {
        GridSelectionUnit.Row => _rows.Contains(row),
        GridSelectionUnit.Column => _columns.Contains(column),
        _ => _cells.Exists(block => block.Contains(row, column)),
    };

    /// <summary>Holds every <see cref="Changed"/> until the returned scope ends, then raises one for all of it.</summary>
    public IDisposable Defer()
    {
        _deferred++;
        return new Deferral(this);
    }

    private sealed class Deferral(GridSelection owner) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            if (--owner._deferred == 0) owner.Flush();
        }
    }

    // ── Gestures ───────────────────────────────────────────────────────────

    /// <summary>A plain click or a move: just <paramref name="at"/> is selected, and the keyboard and the anchor go there.</summary>
    public void Select(GridCell at)
    {
        if (!Valid(at)) return;
        ClearSelection();
        Include(at, at);
        SetCurrent(at, anchor: true);
        Flush();
    }

    /// <summary>
    /// A Ctrl-click: <paramref name="at"/> joins the selection, or leaves it if it was in it; the keyboard and the anchor go
    /// there. One that can only hold one swaps what it holds for <paramref name="at"/>, or lets go of it.
    /// </summary>
    public void Toggle(GridCell at)
    {
        if (!Valid(at)) return;
        var held = Unit switch
        {
            GridSelectionUnit.Row => _rows.Contains(at.Row),
            GridSelectionUnit.Column => _columns.Contains(at.Column),
            _ => IsCellSelected(at.Row, at.Column),
        };

        if (Mode == GridSelectionMode.Single) ClearSelection();
        if (held) Exclude(at);
        else Include(at, at);

        SetCurrent(at, anchor: true);
        Flush();
    }

    /// <summary>
    /// A Shift-click or Shift+arrow: everything from the anchor to <paramref name="at"/> is selected, in place of what was —
    /// or added to it, with <paramref name="adding"/> (Ctrl+Shift). The anchor stays, so the next Shift-click redraws the run.
    /// </summary>
    public void ExtendTo(GridCell at, bool adding = false)
    {
        if (!Valid(at)) return;
        if (Mode == GridSelectionMode.Single || Anchor.IsNone)
        {
            Select(at);
            return;
        }

        if (!adding) ClearSelection();
        Include(Anchor, at);
        SetCurrent(at, anchor: false);
        Flush();
    }

    /// <summary>A Ctrl+arrow: the keyboard moves to <paramref name="at"/> and the selection stays as it is.</summary>
    public void MoveCurrent(GridCell at)
    {
        if (!Valid(at)) return;
        SetCurrent(at, anchor: true);
        Flush();
    }

    /// <summary>Everything, as Ctrl+A selects it; nothing in a selection that holds one.</summary>
    public void SelectAll()
    {
        if (Mode == GridSelectionMode.Single || RowCount == 0 && Unit != GridSelectionUnit.Column) return;
        ClearSelection();
        switch (Unit)
        {
            case GridSelectionUnit.Row:
                _rows.Add(0, RowCount - 1);
                break;
            case GridSelectionUnit.Column when ColumnCount > 0:
                _columns.Add(0, ColumnCount - 1);
                break;
            case GridSelectionUnit.Cell when ColumnCount > 0:
                _cells.Add(new CellBlock(new IndexRange(0, RowCount - 1), new IndexRange(0, ColumnCount - 1)));
                break;
        }
        _pendingSelection = true;
        Flush();
    }

    /// <summary>Nothing selected; the keyboard stays where it is.</summary>
    public void Clear()
    {
        ClearSelection();
        Flush();
    }

    /// <summary>The row joins the selection, as a list's own <c>SelectedItems.Add</c> asks.</summary>
    public void AddRow(int row)
    {
        if (Unit != GridSelectionUnit.Row || row < 0 || row >= RowCount || _rows.Contains(row)) return;
        if (Mode == GridSelectionMode.Single) ClearSelection();
        _rows.Add(row);
        _pendingSelection = true;
        if (Current.Row < 0) SetCurrent(new GridCell(row, Math.Max(0, Current.Column)), anchor: true);
        Flush();
    }

    /// <summary>The row leaves the selection.</summary>
    public void RemoveRow(int row)
    {
        if (!_rows.Contains(row)) return;
        _rows.Remove(row);
        _pendingSelection = true;
        Flush();
    }

    // ── The rows and columns changing ──────────────────────────────────────

    /// <summary>The rows were replaced wholesale: nothing of the old ones is selected, and the keyboard is nowhere.</summary>
    public void RowsReset(int count)
    {
        RowCount = Math.Max(0, count);
        if (Unit != GridSelectionUnit.Column) ClearSelection();
        if (Current.Row >= 0 || Anchor.Row >= 0)
        {
            Current = Unit == GridSelectionUnit.Column ? Current with { Row = -1 } : GridCell.None;
            Anchor = Unit == GridSelectionUnit.Column ? Anchor with { Row = -1 } : GridCell.None;
            _pendingCurrent = true;
        }
        Flush();
    }

    public void RowsInserted(int at, int count)
    {
        if (count <= 0) return;
        RowCount += count;
        _rows.Inserted(at, count);
        ShiftCellRows(at, count);
        ShiftKeyboard(row => row >= at ? row + count : row, row => row >= at ? row + count : row);
        Flush();
    }

    public void RowsRemoved(int at, int count)
    {
        if (count <= 0) return;
        RowCount = Math.Max(0, RowCount - count);
        var before = _rows.Count;
        _rows.Removed(at, count);
        if (_rows.Count != before) _pendingSelection = true;
        ShiftCellRows(at, -count);

        // A current row that went is replaced by the one that took its place, as a list's keyboard stays put.
        ShiftKeyboard(row => row < at ? row : row >= at + count ? row - count : Math.Min(at, RowCount - 1),
                      row => row < at ? row : row >= at + count ? row - count : -1);
        Flush();
    }

    public void RowMoved(int from, int to)
    {
        if (from == to) return;
        _rows.Moved(from, to);
        ShiftKeyboard(row => MovedIndex(row, from, to), row => MovedIndex(row, from, to));
        if (Unit == GridSelectionUnit.Cell && _cells.Count > 0) ClearSelection();   // a block does not survive its rows reordering
        Flush();
    }

    /// <summary>The columns changed: nothing of them is selected, and the keyboard stays on its row.</summary>
    public void ColumnsReset(int count)
    {
        ColumnCount = Math.Max(0, count);
        if (Unit != GridSelectionUnit.Row) ClearSelection();
        if (Current.Column >= ColumnCount)
        {
            Current = Current with { Column = ColumnCount - 1 };
            _pendingCurrent = true;
        }
        if (Anchor.Column >= ColumnCount) Anchor = Anchor with { Column = ColumnCount - 1 };
        Flush();
    }

    private static int MovedIndex(int index, int from, int to)
    {
        if (index == from) return to;
        var gone = index > from ? index - 1 : index;
        return gone >= to ? gone + 1 : gone;
    }

    // ── Workings ───────────────────────────────────────────────────────────

    private bool Valid(GridCell at) => Unit switch
    {
        GridSelectionUnit.Column => at.Column >= 0 && at.Column < ColumnCount,
        GridSelectionUnit.Cell => at.Row >= 0 && at.Row < RowCount && at.Column >= 0 && at.Column < ColumnCount,
        _ => at.Row >= 0 && at.Row < RowCount,
    };

    private void Include(GridCell from, GridCell to)
    {
        switch (Unit)
        {
            case GridSelectionUnit.Row:
                _rows.Add(Math.Max(0, from.Row), Math.Max(0, to.Row));
                break;
            case GridSelectionUnit.Column:
                _columns.Add(Math.Max(0, from.Column), Math.Max(0, to.Column));
                break;
            default:
                _cells.Add(new CellBlock(Ordered(from.Row, to.Row), Ordered(from.Column, to.Column)));
                break;
        }
        _pendingSelection = true;
    }

    private void Exclude(GridCell at)
    {
        switch (Unit)
        {
            case GridSelectionUnit.Row:
                _rows.Remove(at.Row);
                break;
            case GridSelectionUnit.Column:
                _columns.Remove(at.Column);
                break;
            default:
                // A block that holds the cell is split round it: the rows above and below, and the cells either side on its row.
                for (var i = _cells.Count - 1; i >= 0; i--)
                {
                    var block = _cells[i];
                    if (!block.Contains(at.Row, at.Column)) continue;
                    _cells.RemoveAt(i);
                    if (block.Rows.First < at.Row) _cells.Add(block with { Rows = new IndexRange(block.Rows.First, at.Row - 1) });
                    if (block.Rows.Last > at.Row) _cells.Add(block with { Rows = new IndexRange(at.Row + 1, block.Rows.Last) });
                    var row = new IndexRange(at.Row, at.Row);
                    if (block.Columns.First < at.Column) _cells.Add(new CellBlock(row, new IndexRange(block.Columns.First, at.Column - 1)));
                    if (block.Columns.Last > at.Column) _cells.Add(new CellBlock(row, new IndexRange(at.Column + 1, block.Columns.Last)));
                }
                break;
        }
        _pendingSelection = true;
    }

    private void ClearSelection()
    {
        if (IsEmpty) return;
        _rows.Clear();
        _columns.Clear();
        _cells.Clear();
        _pendingSelection = true;
    }

    private void ShiftCellRows(int at, int delta)
    {
        if (_cells.Count == 0) return;
        for (var i = _cells.Count - 1; i >= 0; i--)
        {
            var block = _cells[i];
            var rows = new IndexRanges();
            rows.Add(block.Rows.First, block.Rows.Last);
            if (delta > 0) rows.Inserted(at, delta);
            else rows.Removed(at, -delta);

            _cells.RemoveAt(i);
            foreach (var run in rows.Runs) _cells.Add(block with { Rows = run });
            if (delta < 0 && rows.Count != block.Rows.Count) _pendingSelection = true;
        }
    }

    private static GridCell ShiftRow(GridCell cell, Func<int, int> shift)
    {
        if (cell.Row < 0) return cell;
        var row = shift(cell.Row);
        return row < 0 && cell.Column < 0 ? GridCell.None : cell with { Row = row };
    }

    /// <summary>Moves the keyboard and the anchor by <paramref name="shift"/>, saying so when the keyboard moved.</summary>
    private void ShiftKeyboard(Func<int, int> currentShift, Func<int, int> anchorShift)
    {
        var current = ShiftRow(Current, currentShift);
        if (current != Current)
        {
            Current = current;
            _pendingCurrent = true;
        }
        Anchor = ShiftRow(Anchor, anchorShift);
    }

    private void SetCurrent(GridCell at, bool anchor)
    {
        if (Current != at)
        {
            Current = at;
            _pendingCurrent = true;
        }
        if (anchor) Anchor = at;
    }

    private void Flush()
    {
        if (_deferred > 0 || !_pendingSelection && !_pendingCurrent) return;
        var args = new GridSelectionChangedEventArgs(_pendingSelection, _pendingCurrent);
        _pendingSelection = _pendingCurrent = false;
        Changed?.Invoke(this, args);
    }

    private static IndexRange Ordered(int a, int b) => a <= b ? new IndexRange(a, b) : new IndexRange(b, a);
}
