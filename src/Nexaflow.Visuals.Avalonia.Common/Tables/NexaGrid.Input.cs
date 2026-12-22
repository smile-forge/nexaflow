using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Nexaflow.Interaction.Grid;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

public partial class NexaGrid
{
    // A plain press on a row already in a multiple selection decides on release, so the selection can still be dragged.
    private GridCell? _selectOnRelease;

    // A plain press on the cell of the one selected row, in an editable column: released without a drag or a second click, it
    // opens the cell — Explorer's slow click on a name.
    private NexaGridCell? _editOnRelease;
    private DispatcherTimer? _slowClick;
    private NexaGridCell? _slowClickCell;

    private readonly DragArming _pressArming = new();
    private NexaGridBand? _band;

    // ── Finding what is under the pointer ──────────────────────────────────

    /// <summary>The row <paramref name="source"/> is in, if it is in one of this grid's rows.</summary>
    public NexaGridRow? RowUnder(object? source) => Under<NexaGridRow>(source);

    /// <summary>The cell <paramref name="source"/> is in, if it is in one of this grid's cells.</summary>
    public NexaGridCell? CellUnder(object? source) => Under<NexaGridCell>(source);

    /// <summary>The column of the header or cell <paramref name="source"/> is in.</summary>
    public NexaGridColumn? ColumnUnder(object? source)
        => Under<NexaGridColumnHeader>(source)?.Column ?? CellUnder(source)?.Column;

    /// <summary>Whether <paramref name="source"/> is on the grid's own chrome — a header or a scroll bar — rather than its rows.</summary>
    public bool IsOnChrome(object? source)
        => Under<NexaGridHeadersPresenter>(source) is not null || Under<ScrollBar>(source) is not null;

    private T? Under<T>(object? source) where T : Visual
    {
        for (var at = source as Visual; at is not null; at = at.GetVisualParent())
        {
            if (at is T found && (found is not NexaGridRow row || row.Grid == this)) return found;
            if (ReferenceEquals(at, this)) break;
        }
        return null;
    }

    // ── The pointer ────────────────────────────────────────────────────────

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled) return;

        var point = e.GetCurrentPoint(this);
        CancelSlowClick();
        _selectOnRelease = null;
        _editOnRelease = null;
        _rowDragCandidate = null;

        if (_editing is { } editing && editing.IsVisualAncestorOf(e.Source as Visual)) return;   // a press inside the editor is the editor's
        if (IsOnChrome(e.Source)) return;
        if (!point.Properties.IsLeftButtonPressed) return;

        if (_editing is not null) CommitEdit();
        Focus();

        var row = RowUnder(e.Source);
        if (row is null)
        {
            if (CanSelectByBand && SelectionUnit == GridSelectionUnit.Row && SelectionMode == GridSelectionMode.Extended && e.ClickCount == 1)
                (_band ??= new NexaGridBand(this)).Arm(e);
            return;
        }

        // A heading is not a row to choose: a press folds or opens what it gathers, as its owner says, and the second press of a
        // double-click does nothing more.
        if (row.Item is IGridSection)
        {
            if (e.ClickCount == 1) ActivateRow(row.Index, NexaGridActivation.Pointer, e.KeyModifiers);
            e.Handled = true;
            return;
        }

        if (e.ClickCount > 1) return;   // the second press of a double-click opens the row: DoubleTapped says so

        var cell = CellUnder(e.Source);
        var at = new GridCell(row.Index, cell?.Column.DisplayIndex ?? Math.Max(0, _selection.Current.Column));
        var keys = e.KeyModifiers;
        var wasSoleSelection = _selection.IsCellSelected(at.Row, at.Column) && SelectedCount() == 1;

        if (keys == KeyModifiers.None && _selection.IsCellSelected(at.Row, at.Column) && SelectedCount() > 1)
        {
            _selectOnRelease = at;
            _selection.MoveCurrent(at);
        }
        else ApplyGesture(at, keys);
        ScrollIntoView(at.Row, SelectionUnit == GridSelectionUnit.Cell ? cell?.Column : null);   // a row pressed half out of view comes in whole

        if (keys == KeyModifiers.None && wasSoleSelection && cell is not null && CanEdit(cell.Column))
            _editOnRelease = cell;

        _pressArming.Arm(point.Position);
        _rowDragCandidate = CanReorderRows && keys == KeyModifiers.None && SelectionUnit == GridSelectionUnit.Row ? row : null;
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var point = e.GetCurrentPoint(this);
        if (_rowDrag is not null)
        {
            DragRowTo(point.Position);
            return;
        }
        _pressArming.ObserveButton(point.Properties.IsLeftButtonPressed);

        // A press that travels is a drag, not a click: it decides nothing on release — and where rows move, it moves its row.
        if ((_selectOnRelease is not null || _editOnRelease is not null || _rowDragCandidate is not null)
            && _pressArming.ShouldStart(point.Position))
        {
            _selectOnRelease = null;
            _editOnRelease = null;
            if (_rowDragCandidate is { } row)
            {
                _rowDragCandidate = null;
                BeginRowDrag(row, e.Pointer);
                DragRowTo(point.Position);
            }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _pressArming.Disarm();
        _rowDragCandidate = null;
        if (_rowDrag is not null)
        {
            EndRowDrag(commit: true, e.Pointer);
            e.Handled = true;
            return;
        }
        if (e.InitialPressMouseButton != MouseButton.Left) return;

        if (_selectOnRelease is { } at)
        {
            _selectOnRelease = null;
            _selection.Select(at);
        }

        if (_editOnRelease is { } cell)
        {
            _editOnRelease = null;
            StartSlowClick(cell);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _selectOnRelease = null;
        _editOnRelease = null;
        _rowDragCandidate = null;
        EndRowDrag(commit: false, null);
    }

    protected override void OnDoubleTapped(TappedEventArgs e)
    {
        base.OnDoubleTapped(e);
        CancelSlowClick();
        if (e.Handled || IsOnChrome(e.Source) || _editing is not null) return;
        if (RowUnder(e.Source) is not { Index: >= 0 } row || row.Item is IGridSection) return;
        ActivateRow(row.Index, NexaGridActivation.Pointer, e.KeyModifiers);
        e.Handled = true;
    }

    /// <summary>A click's effect on the selection: Shift extends from the anchor (Ctrl+Shift adds the run), Ctrl toggles, a plain click selects.</summary>
    private void ApplyGesture(GridCell at, KeyModifiers keys)
    {
        var shift = keys.HasFlag(KeyModifiers.Shift);
        var ctrl = keys.HasFlag(KeyModifiers.Control);
        if (shift) _selection.ExtendTo(at, adding: ctrl);
        else if (ctrl) _selection.Toggle(at);
        else _selection.Select(at);
    }

    private int SelectedCount() => _selection.Unit switch
    {
        GridSelectionUnit.Row => _selection.Rows.Count,
        GridSelectionUnit.Column => _selection.Columns.Count,
        _ => _selection.Cells.Sum(block => block.Rows.Count * block.Columns.Count),
    };

    private void StartSlowClick(NexaGridCell cell)
    {
        _slowClickCell = cell;
        var wait = Application.Current?.PlatformSettings?.GetDoubleTapTime(PointerType.Mouse) ?? TimeSpan.FromMilliseconds(500);
        _slowClick ??= new DispatcherTimer(DispatcherPriority.Input);
        _slowClick.Interval = wait;
        _slowClick.Tick -= OnSlowClick;
        _slowClick.Tick += OnSlowClick;
        _slowClick.Start();
    }

    private void OnSlowClick(object? sender, EventArgs e)
    {
        var cell = _slowClickCell;
        CancelSlowClick();
        if (cell?.Row is { Index: >= 0 } row && _selection.IsCellSelected(row.Index, cell.Column.DisplayIndex) && SelectedCount() == 1)
            BeginEdit(row.Index, cell.Column);
    }

    private void CancelSlowClick()
    {
        _slowClick?.Stop();
        _slowClickCell = null;
    }

    // ── The keyboard ───────────────────────────────────────────────────────

    /// <summary>
    /// The grid's keys, heard on their way down — before the scroll viewer the rows sit in takes the page keys for itself — and
    /// only from the grid, a row or a cell: a control inside a cell keeps its own keys, and an open editor all but those that
    /// end it.
    /// </summary>
    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;

        if (_editing is { } editing)
        {
            if (ReferenceEquals(e.Source, editing) || editing.IsVisualAncestorOf(e.Source as Visual)) OnEditingKey(e);
            return;
        }

        if (!HearsKeysFrom(e.Source)) return;
        if (OnMoveKey(e) || TryCopyStripKey(e) || TryCopy(e))
        {
            e.Handled = true;
            return;
        }

        var keys = e.KeyModifiers;
        var ctrl = keys.HasFlag(KeyModifiers.Control);
        var shift = keys.HasFlag(KeyModifiers.Shift);

        GridMove? move = e.Key switch
        {
            Key.Up => GridMove.Up,
            Key.Down => GridMove.Down,
            Key.Left => GridMove.Left,
            Key.Right => GridMove.Right,
            Key.PageUp => GridMove.PageUp,
            Key.PageDown => GridMove.PageDown,
            Key.Home => ctrl ? GridMove.First : GridMove.RowStart,
            Key.End => ctrl ? GridMove.Last : GridMove.RowEnd,
            _ => null,
        };

        if (move is { } m)
        {
            MoveKeyboard(m, shift, ctrl);
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.A when ctrl && !shift:
                SelectAll();
                e.Handled = true;
                break;
            case Key.Space when ctrl:
                _selection.Toggle(_selection.Current);
                e.Handled = true;
                break;
            case Key.F2 when keys == KeyModifiers.None:
                e.Handled = BeginEdit();
                break;
            case Key.Enter when keys == KeyModifiers.None && _selection.Current.Row >= 0:
                ActivateRow(_selection.Current.Row, NexaGridActivation.Keyboard, keys);
                e.Handled = true;
                break;
        }
    }

    private bool HearsKeysFrom(object? source) => source switch
    {
        NexaGrid grid => ReferenceEquals(grid, this),
        NexaGridRow row => row.Grid == this,
        NexaGridCell cell => cell.Column.Grid == this,
        _ => false,
    };

    /// <summary>Moves the keyboard: Shift extends the selection with it, Ctrl leaves the selection, a plain key selects where it lands.</summary>
    private void MoveKeyboard(GridMove move, bool shift, bool ctrl)
    {
        // Across a grid of rows the keyboard moves between the columns only to say which an edit opens in.
        var byRow = SelectionUnit == GridSelectionUnit.Row;
        var rows = SelectionUnit == GridSelectionUnit.Column ? Math.Max(1, _rows.Count) : _rows.Count;
        var from = _selection.Current;
        var to = GridNavigation.Target(from, move, rows, _columns.Count, _rowsPresenter?.RowsPerPage ?? 10, byRow);
        if (to.IsNone) return;
        if (SelectionUnit == GridSelectionUnit.Column) to = to with { Row = Math.Min(to.Row, _rows.Count - 1) };
        to = PastSections(to, move);
        if (to.IsNone) return;

        if (shift) _selection.ExtendTo(to, adding: ctrl);
        else if (ctrl) _selection.MoveCurrent(to);
        else _selection.Select(to);

        if (to.Row >= 0) ScrollIntoView(to.Row, byRow && move is not (GridMove.Left or GridMove.Right) ? null : ColumnAt(to.Column));
    }

    /// <summary>
    /// Where the keyboard lands: <paramref name="to"/>, or — a heading there — the nearest row past it the way the key was going,
    /// and back the other way where only headings lie ahead (a shut group last in the list). None where every row is a heading.
    /// </summary>
    private GridCell PastSections(GridCell to, GridMove move)
    {
        if (to.Row < 0 || ItemAt(to.Row) is not IGridSection) return to;
        var ahead = move is GridMove.Up or GridMove.PageUp or GridMove.Last or GridMove.Previous ? -1 : 1;
        foreach (var step in (int[])[ahead, -ahead])
            for (var row = to.Row + step; row >= 0 && row < _rows.Count; row += step)
                if (ItemAt(row) is not IGridSection) return to with { Row = row };
        return GridCell.None;
    }

    private NexaGridColumn? ColumnAt(int displayIndex) => displayIndex >= 0 && displayIndex < _columns.Count ? _columns[displayIndex] : null;

    protected override void OnTextInput(TextInputEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || _editing is not null || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || !HearsKeysFrom(e.Source)) return;

        // In a list of rows — and in a sheet none of whose cells takes writing, as a table only read is — letters typed go to the row whose
        // name they begin; in a sheet that is written in, they open the cell with them.
        if (SelectionUnit != GridSelectionUnit.Cell || !_columns.Any(CanEdit))
        {
            e.Handled = FindByTyping(e.Text);
            return;
        }

        // Typing into a cell opens it with what was typed, as a spreadsheet's does.
        if (BeginEdit() && _editing?.Editor is TextBox box)
        {
            box.Text = e.Text;
            box.CaretIndex = box.Text.Length;
            e.Handled = true;
        }
    }

    // ── UI Automation's selections ─────────────────────────────────────────

    internal enum AutomationSelect
    {
        Only,
        Add,
        Remove,
    }

    /// <summary>
    /// A selection UI Automation asks for, of a row — or of a cell, where <paramref name="column"/> names one — brought into view as
    /// it is selected, since UI Automation's selections are what a reader moves to next.
    /// </summary>
    internal void SelectFromAutomation(int row, int column, AutomationSelect how)
    {
        if (row < 0 || row >= _rows.Count) return;
        var at = new GridCell(row, column >= 0 ? column : Math.Max(0, _selection.Current.Column));
        var held = _selection.IsCellSelected(at.Row, at.Column);

        switch (how)
        {
            case AutomationSelect.Only:
                _selection.Select(at);
                break;
            case AutomationSelect.Add when !held && SelectionUnit == GridSelectionUnit.Row:
                _selection.AddRow(row);
                break;
            case AutomationSelect.Add when !held:
                _selection.Toggle(at);
                break;
            case AutomationSelect.Remove when held && SelectionUnit == GridSelectionUnit.Row:
                _selection.RemoveRow(row);
                break;
            case AutomationSelect.Remove when held:
                _selection.Toggle(at);
                break;
        }

        ScrollIntoView(row, column >= 0 ? ColumnAt(column) : null);
    }

    // ── Focus ──────────────────────────────────────────────────────────────

    /// <summary>
    /// Keyboard focus follows the keyboard's place — onto its row, or its cell where cells are selected — so a screen reader hears
    /// each row or cell as the arrows reach it, as it hears a list's items.
    /// </summary>
    private void FocusCurrent()
    {
        if (_editing is not null || !IsKeyboardFocusWithin) return;
        var current = _selection.Current;
        if (current.Row < 0) return;

        // A row the keyboard reached past the view is made now, so the focus has somewhere to go before the view scrolls to it
        // and lets go of the row that had it.
        if (RowAt(current.Row) is null && _rowsPresenter is { } rows)
        {
            rows.InvalidateMeasure();
            rows.UpdateLayout();
        }
        if (RowAt(current.Row) is not { } row) return;
        Control target = SelectionUnit == GridSelectionUnit.Cell && ColumnAt(current.Column) is { } column && row.CellFor(column) is { } cell
            ? cell
            : row;
        // Focus moving within the grid never scrolls it (its scroller is told not to): the grid brings rows into view itself, where
        // a key, a press, an edit or UI Automation asks for one — so a jump made while focus is on its way to a row stays made.
        if (!target.IsFocused) target.Focus(NavigationMethod.Directional);
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        // Focus given the grid itself goes on to where the keyboard is in it.
        if (ReferenceEquals(e.Source, this)) Dispatcher.UIThread.Post(TakeFocusAtCurrent, DispatcherPriority.Input);
    }

    /// <summary>
    /// The focus come into the grid goes to the row the keyboard is on — the first, when it is on none yet — so a keyboard that
    /// arrives can see where it is, as Explorer's list shows its first row: current, not selected.
    /// </summary>
    private void TakeFocusAtCurrent()
    {
        if (_selection.Current.Row < 0 && _rows.Count > 0 && IsKeyboardFocusWithin && _editing is null)
            _selection.MoveCurrent(new GridCell(0, 0));
        FocusCurrent();
    }

    // ── Opening a row ──────────────────────────────────────────────────────

    /// <summary>Opens the row at <paramref name="index"/>: <see cref="RowActivated"/>, and the command where nothing handled it.</summary>
    public void ActivateRow(int index, NexaGridActivation how, KeyModifiers modifiers = KeyModifiers.None)
    {
        if (index < 0 || index >= _rows.Count) return;
        _typed.Clear();   // the word that led to the row is done with: what is typed next, back from what it opened, is another
        var item = ItemAt(index);
        var args = new NexaGridRowEventArgs(RowActivatedEvent, item, index, how, modifiers);
        RaiseEvent(args);
        if (args.Handled || RowActivatedCommand is not { } command || !command.CanExecute(item)) return;
        command.Execute(item);
    }
}
