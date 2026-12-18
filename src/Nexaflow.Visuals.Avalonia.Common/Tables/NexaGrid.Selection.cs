using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

public partial class NexaGrid
{
    public static readonly DirectProperty<NexaGrid, object?> SelectedItemProperty =
        AvaloniaProperty.RegisterDirect<NexaGrid, object?>(nameof(SelectedItem), g => g.SelectedItem, (g, v) => g.SelectedItem = v,
            defaultBindingMode: BindingMode.TwoWay);

    public static readonly DirectProperty<NexaGrid, int> SelectedIndexProperty =
        AvaloniaProperty.RegisterDirect<NexaGrid, int>(nameof(SelectedIndex), g => g.SelectedIndex, (g, v) => g.SelectedIndex = v,
            unsetValue: -1, defaultBindingMode: BindingMode.TwoWay);

    public static readonly RoutedEvent<SelectionChangedEventArgs> SelectionChangedEvent =
        RoutedEvent.Register<NexaGrid, SelectionChangedEventArgs>(nameof(SelectionChanged), RoutingStrategies.Bubble);

    /// <summary>Past this many rows selected, a selection change names no items: the page reads <see cref="SelectedItems"/>.</summary>
    private const int ItemisedChangeLimit = 10_000;

    private object? _selectedItem;
    private int _selectedIndex = -1;
    private bool _publishing;
    private HashSet<object> _selectedBefore = new(ReferenceEqualityComparer.Instance);
    private GridCell _shownCurrent = GridCell.None;

    /// <summary>
    /// The selected row's item — the one the keyboard is on when it is selected, else the first selected. Set, it selects that
    /// row alone; null lets go of every row.
    /// </summary>
    public object? SelectedItem
    {
        get => _selectedItem;
        set
        {
            if (_publishing) return;
            var index = IndexOf(value);
            if (index < 0) _selection.Clear();
            else _selection.Select(new GridCell(index, Math.Max(0, _selection.Current.Column)));
            Publish();
        }
    }

    /// <summary>Where <see cref="SelectedItem"/> is among the rows shown, or -1.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (_publishing) return;
            if (value < 0 || value >= _rows.Count) _selection.Clear();
            else _selection.Select(new GridCell(value, Math.Max(0, _selection.Current.Column)));
            Publish();
        }
    }

    /// <summary>The selected rows' items, in the order they are shown; adding or removing one selects or lets go of its row.</summary>
    public IList SelectedItems { get; }

    public event EventHandler<SelectionChangedEventArgs>? SelectionChanged
    {
        add => AddHandler(SelectionChangedEvent, value);
        remove => RemoveHandler(SelectionChangedEvent, value);
    }

    /// <summary>Selects every row, column or cell, as Ctrl+A does.</summary>
    public void SelectAll() => _selection.SelectAll();

    /// <summary>The selected rows' items, top first.</summary>
    internal IEnumerable<object> SelectedRowItems()
    {
        if (_selection.Unit != GridSelectionUnit.Row) yield break;
        foreach (var index in _selection.Rows.Indexes())
            if (ItemAt(index) is { } item) yield return item;
    }

    /// <summary>
    /// What a reshape keeps of the selection: every row, where every row was selected; else the selected rows' items, where they
    /// are few enough to name one by one — past that, the keyboard's row's alone, for a selection of a million rows is not carried
    /// item by item through a sort.
    /// </summary>
    private readonly record struct SelectionKept(bool All, IReadOnlyList<object> Items)
    {
        public static SelectionKept Nothing { get; } = new(false, []);
    }

    private SelectionKept SelectionToKeep()
    {
        if (_selection.Unit != GridSelectionUnit.Row || _selection.Rows.IsEmpty) return SelectionKept.Nothing;
        if (_selection.Rows.Count == _rows.Count) return new SelectionKept(true, []);
        if (_selection.Rows.Count <= ItemisedChangeLimit) return new SelectionKept(false, [.. SelectedRowItems()]);
        return new SelectionKept(false, ItemAt(_selection.Current.Row) is { } current ? [current] : []);
    }

    /// <summary>Selects again what <see cref="SelectionToKeep"/> kept, wherever it now stands.</summary>
    private void KeepSelection(SelectionKept kept)
    {
        if (kept.All)
        {
            if (_rows.Count > 0) _selection.SelectAll();
            return;
        }
        foreach (var item in kept.Items)
            if (IndexOf(item) is var index and >= 0) _selection.AddRow(index);
    }

    private void OnSelectionChanged(object? sender, GridSelectionChangedEventArgs e)
    {
        if (e.Selection && LetGoOfSections()) return;   // the selection says itself again, without them
        RefreshSelectionVisuals();
        if (!e.Selection) return;

        Publish();
        RaiseSelectionChanged();
        _peer?.OnSelectionChanged();
    }

    /// <summary>
    /// Takes out of the selection any heading a gesture swept in — a Shift+click across a group, Select all — since a heading is
    /// never chosen; true when there was one. A list holding only a window of its rows has none to sweep in.
    /// </summary>
    private bool LetGoOfSections()
    {
        if (_selection.Unit != GridSelectionUnit.Row || _source is IWindowedRows) return false;
        List<int>? headings = null;
        foreach (var index in _selection.Rows.Indexes())
            if (ItemAt(index) is IGridSection) (headings ??= []).Add(index);
        if (headings is null) return false;

        using (_selection.Defer())
            foreach (var index in headings) _selection.RemoveRow(index);
        return true;
    }

    /// <summary>Says what is selected through <see cref="SelectedItem"/> and <see cref="SelectedIndex"/>.</summary>
    private void Publish()
    {
        var index = -1;
        if (_selection.Unit == GridSelectionUnit.Row && !_selection.Rows.IsEmpty)
            index = _selection.Rows.Contains(_selection.Current.Row) ? _selection.Current.Row : _selection.Rows.First;

        _publishing = true;
        try
        {
            var item = ItemAt(index);
            SetAndRaise(SelectedItemProperty, ref _selectedItem, item);
            SetAndRaise(SelectedIndexProperty, ref _selectedIndex, index);
        }
        finally
        {
            _publishing = false;
        }
    }

    private void RaiseSelectionChanged()
    {
        if (_selection.Unit != GridSelectionUnit.Row || _selection.Rows.Count > ItemisedChangeLimit || _selectedBefore.Count > ItemisedChangeLimit)
        {
            _selectedBefore = new HashSet<object>(ReferenceEqualityComparer.Instance);
            RaiseEvent(new SelectionChangedEventArgs(SelectionChangedEvent, Array.Empty<object>(), Array.Empty<object>()));
            return;
        }

        var now = new HashSet<object>(SelectedRowItems(), ReferenceEqualityComparer.Instance);
        var removed = _selectedBefore.Where(item => !now.Contains(item)).ToArray();
        var added = now.Where(item => !_selectedBefore.Contains(item)).ToArray();
        _selectedBefore = now;
        if (removed.Length == 0 && added.Length == 0) return;
        RaiseEvent(new SelectionChangedEventArgs(SelectionChangedEvent, removed, added));
    }

    /// <summary>Marks every row and cell made with what is selected and where the keyboard is.</summary>
    private void RefreshSelectionVisuals()
    {
        foreach (var row in RealizedRows) ApplySelection(row);
        foreach (var header in _headers?.Headers ?? [])
            header.SetSelected(_selection.IsColumnSelected(header.Column.DisplayIndex));

        if (_shownCurrent != _selection.Current)
        {
            _shownCurrent = _selection.Current;
            _peer?.OnCurrentChanged();
            FocusCurrent();
        }
    }

    private void ApplySelection(NexaGridRow row)
    {
        row.SetSelected(_selection.IsRowSelected(row.Index));
        row.SetCurrent(_selection.Current.Row == row.Index);
        foreach (var cell in row.Cells) ApplySelection(row, cell);
    }

    private void ApplySelection(NexaGridRow row, NexaGridCell cell)
    {
        var column = cell.Column.DisplayIndex;
        var byCell = _selection.Unit != GridSelectionUnit.Row;
        cell.SetSelected(byCell && _selection.IsCellSelected(row.Index, column));
        cell.SetCurrent(byCell && _selection.Current == new GridCell(row.Index, column));
    }

    /// <summary>The selected rows' items as a list a page can read and change.</summary>
    private sealed class NexaGridSelectedItems(NexaGrid grid) : IList
    {
        public int Count => grid._selection.Unit == GridSelectionUnit.Row ? grid._selection.Rows.Count : 0;

        public object? this[int index]
        {
            get
            {
                foreach (var run in grid._selection.Rows.Runs)
                {
                    if (index < run.Count) return grid.ItemAt(run.First + index);
                    index -= run.Count;
                }
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            set => throw new NotSupportedException();
        }

        public bool Contains(object? value) => grid.IndexOf(value) is var index and >= 0 && grid._selection.IsRowSelected(index);

        public int IndexOf(object? value)
        {
            var index = grid.IndexOf(value);
            if (index < 0 || !grid._selection.IsRowSelected(index)) return -1;
            var position = 0;
            foreach (var run in grid._selection.Rows.Runs)
            {
                if (run.Contains(index)) return position + index - run.First;
                position += run.Count;
            }
            return -1;
        }

        public int Add(object? value)
        {
            var index = grid.IndexOf(value);
            if (index < 0) return -1;
            grid._selection.AddRow(index);
            return IndexOf(value);
        }

        public void Remove(object? value)
        {
            var index = grid.IndexOf(value);
            if (index >= 0) grid._selection.RemoveRow(index);
        }

        public void RemoveAt(int index) => Remove(this[index]);

        public void Clear() => grid._selection.Clear();

        public IEnumerator GetEnumerator() => grid.SelectedRowItems().GetEnumerator();

        public void CopyTo(Array array, int index)
        {
            foreach (var item in this) array.SetValue(item, index++);
        }

        public void Insert(int index, object? value) => Add(value);

        public bool IsReadOnly => false;
        public bool IsFixedSize => false;
        public bool IsSynchronized => false;
        public object SyncRoot => this;
    }
}
