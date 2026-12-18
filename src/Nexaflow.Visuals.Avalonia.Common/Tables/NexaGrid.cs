using System.Collections;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows.Input;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Metadata;
using Nexaflow.Interaction.Grid;
using Nexaflow.Visuals.Avalonia.Common.Tables.Automation;
using Nexaflow.Visuals.Avalonia.Common.Theming;
using Avalonia.Controls.Templates;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

/// <summary>
/// Nexaflow's grid: rows of a list under column headers, virtualized both ways — only the rows in view are made, and in each
/// only the cells of the columns in view — so a folder of ten thousand files, or a table a million rows long and hundreds of
/// columns wide, costs what fits on screen.
/// <para>
/// What it decides is said in <c>Nexaflow.Interaction.Grid</c>, in no toolkit: the selection by index (<see cref="Selection"/>
/// — rows, columns or cells, one or many, with a current cell the keyboard moves), where each row stands
/// (<see cref="RowExtents"/>), how wide each column is (<see cref="ColumnWidths"/>), where a key lands
/// (<see cref="GridNavigation"/>), and the rows as filtered and sorted (<see cref="RowProjection"/>). This draws them, and
/// takes the pointer and the keyboard: Explorer's clicks, with a press on a selected row in a multiple selection deciding on
/// release so the selection can be dragged; a band dragged in the empty space below the rows; cells that open for editing.
/// </para>
/// <para>
/// It is built to be read by UI Automation: the grid scrolls and reports its selection, its headers are header items that
/// sort or select their column when invoked, each row is a data item named by its naming column that can be selected — and is
/// brought into view when it is — and invoked, and each cell is named by its value, which an editable cell takes a new value
/// through.
/// </para>
/// </summary>
[TemplatePart("PART_Headers", typeof(NexaGridHeadersPresenter))]
[TemplatePart("PART_Scroller", typeof(ScrollViewer))]
[TemplatePart("PART_Rows", typeof(NexaGridRowsPresenter))]
public partial class NexaGrid : TemplatedControl
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<NexaGrid, IEnumerable?>(nameof(ItemsSource));

    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<NexaGrid, double>(nameof(RowHeight), double.NaN);

    public static readonly StyledProperty<GridSelectionUnit> SelectionUnitProperty =
        AvaloniaProperty.Register<NexaGrid, GridSelectionUnit>(nameof(SelectionUnit));

    public static readonly StyledProperty<GridSelectionMode> SelectionModeProperty =
        AvaloniaProperty.Register<NexaGrid, GridSelectionMode>(nameof(SelectionMode));

    public static readonly StyledProperty<NexaGridHeaderClick> HeaderClickProperty =
        AvaloniaProperty.Register<NexaGrid, NexaGridHeaderClick>(nameof(HeaderClick));

    public static readonly StyledProperty<bool> CanReturnToOwnOrderProperty =
        AvaloniaProperty.Register<NexaGrid, bool>(nameof(CanReturnToOwnOrder));

    public static readonly StyledProperty<bool> ShowsRowLinesProperty =
        AvaloniaProperty.Register<NexaGrid, bool>(nameof(ShowsRowLines), true);

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<NexaGrid, bool>(nameof(IsReadOnly));

    public static readonly StyledProperty<bool> CanSelectByBandProperty =
        AvaloniaProperty.Register<NexaGrid, bool>(nameof(CanSelectByBand));

    public static readonly StyledProperty<Func<object?, bool>?> RowFilterProperty =
        AvaloniaProperty.Register<NexaGrid, Func<object?, bool>?>(nameof(RowFilter));

    public static readonly StyledProperty<ICommand?> RowActivatedCommandProperty =
        AvaloniaProperty.Register<NexaGrid, ICommand?>(nameof(RowActivatedCommand));

    /// <summary>Draws a row whose item is an <see cref="IGridSection"/>: a heading across the grid, over the rows it gathers.</summary>
    public static readonly StyledProperty<IDataTemplate?> SectionTemplateProperty =
        AvaloniaProperty.Register<NexaGrid, IDataTemplate?>(nameof(SectionTemplate));

    public static readonly RoutedEvent<NexaGridSortEventArgs> SortRequestedEvent =
        RoutedEvent.Register<NexaGrid, NexaGridSortEventArgs>(nameof(SortRequested), RoutingStrategies.Bubble);

    public static readonly RoutedEvent<NexaGridRowEventArgs> RowActivatedEvent =
        RoutedEvent.Register<NexaGrid, NexaGridRowEventArgs>(nameof(RowActivated), RoutingStrategies.Bubble);

    private readonly AvaloniaList<NexaGridColumn> _columns = [];
    private readonly GridSelection _selection = new() { Mode = GridSelectionMode.Single };

    private IList _source = Array.Empty<object>();
    private INotifyCollectionChanged? _sourceChanging;
    private RowProjection? _projection;
    private IList _rows = Array.Empty<object>();
    private INotifyCollectionChanged? _rowsChanging;
    private Dictionary<object, int>? _itemIndex;

    private RowExtents _extents = new(double.NaN);
    private double[] _offsets = [0];
    private double _viewportWidth;
    private IndexRange? _columnsOnScreen;

    private NexaGridHeadersPresenter? _headers;
    private ScrollViewer? _scroller;
    private NexaGridRowsPresenter? _rowsPresenter;
    private NexaGridAutomationPeer? _peer;

    // The column the grid itself ordered the rows by, when the page left the sort to it.
    private NexaGridColumn? _sortedBy;

    static NexaGrid()
    {
        FocusableProperty.OverrideDefaultValue<NexaGrid>(true);
    }

    public NexaGrid()
    {
        _columns.CollectionChanged += OnColumnsCollectionChanged;
        _selection.Changed += OnSelectionChanged;
        SelectedItems = new NexaGridSelectedItems(this);
        AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
    }

    // ── Properties ─────────────────────────────────────────────────────────

    /// <summary>The rows. A list is shown as it is and followed as it changes; anything else is read once.</summary>
    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>The columns, in the order they are drawn.</summary>
    [Content]
    public AvaloniaList<NexaGridColumn> Columns => _columns;

    /// <summary>Every row's height; NaN, the default, sizes each row to its content.</summary>
    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    /// <summary>What a selection picks out: rows, the default; columns; or cells.</summary>
    public GridSelectionUnit SelectionUnit
    {
        get => GetValue(SelectionUnitProperty);
        set => SetValue(SelectionUnitProperty, value);
    }

    /// <summary>One, the default, or as many as Ctrl- and Shift-clicks add.</summary>
    public GridSelectionMode SelectionMode
    {
        get => GetValue(SelectionModeProperty);
        set => SetValue(SelectionModeProperty, value);
    }

    /// <summary>What a click on a header does: sort, the default, or select its column.</summary>
    public NexaGridHeaderClick HeaderClick
    {
        get => GetValue(HeaderClickProperty);
        set => SetValue(HeaderClickProperty, value);
    }

    /// <summary>
    /// How far below the grid's top edge its column headers end, the rule beneath them included: where its rows begin. What stands
    /// beside the grid rules itself off level with it; NaN until the grid is first laid out.
    /// </summary>
    public static readonly DirectProperty<NexaGrid, double> HeaderBandHeightProperty =
        AvaloniaProperty.RegisterDirect<NexaGrid, double>(nameof(HeaderBandHeight), grid => grid.HeaderBandHeight);

    private double _headerBandHeight = double.NaN;

    /// <inheritdoc cref="HeaderBandHeightProperty"/>
    public double HeaderBandHeight
    {
        get => _headerBandHeight;
        private set => SetAndRaise(HeaderBandHeightProperty, ref _headerBandHeight, value);
    }

    /// <summary>
    /// Whether a header clicked a third time puts the rows back in the list's own order: up, down, then as the list has them —
    /// a table whose order means something, as a spreadsheet's does. Off, the default, a header turns the rows only up and down.
    /// </summary>
    public bool CanReturnToOwnOrder
    {
        get => GetValue(CanReturnToOwnOrderProperty);
        set => SetValue(CanReturnToOwnOrderProperty, value);
    }

    /// <summary>Whether a rule is drawn under each row.</summary>
    public bool ShowsRowLines
    {
        get => GetValue(ShowsRowLinesProperty);
        set => SetValue(ShowsRowLinesProperty, value);
    }

    /// <summary>Whether no cell opens for editing, whatever its column says.</summary>
    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    /// <summary>Whether a drag in the empty space below the rows draws a band that selects every row it crosses.</summary>
    public bool CanSelectByBand
    {
        get => GetValue(CanSelectByBandProperty);
        set => SetValue(CanSelectByBandProperty, value);
    }

    /// <summary>Which rows are shown; all when null. Set again to filter again.</summary>
    public Func<object?, bool>? RowFilter
    {
        get => GetValue(RowFilterProperty);
        set => SetValue(RowFilterProperty, value);
    }

    /// <summary>Run with a row's item when the row is opened and nothing handled <see cref="RowActivated"/>.</summary>
    public ICommand? RowActivatedCommand
    {
        get => GetValue(RowActivatedCommandProperty);
        set => SetValue(RowActivatedCommandProperty, value);
    }

    /// <summary>How a heading row (an <see cref="IGridSection"/> item) is drawn, across every column.</summary>
    public IDataTemplate? SectionTemplate
    {
        get => GetValue(SectionTemplateProperty);
        set => SetValue(SectionTemplateProperty, value);
    }

    /// <summary>What is selected and where the keyboard is, by index.</summary>
    public GridSelection Selection => _selection;

    /// <summary>The rows as shown — filtered and sorted, where the grid filters or sorts them.</summary>
    public IReadOnlyList<object?> Rows => _rows as IReadOnlyList<object?> ?? new ShownRows(_rows);

    /// <summary>A list that is not a read-only list of its own, read through as one — never copied, as it may be any length.</summary>
    private sealed class ShownRows(IList rows) : IReadOnlyList<object?>
    {
        public int Count => rows.Count;

        public object? this[int index] => rows[index];

        public IEnumerator<object?> GetEnumerator()
        {
            for (var i = 0; i < rows.Count; i++) yield return rows[i];
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public int RowCount => _rows.Count;

    public event EventHandler<NexaGridSortEventArgs>? SortRequested
    {
        add => AddHandler(SortRequestedEvent, value);
        remove => RemoveHandler(SortRequestedEvent, value);
    }

    public event EventHandler<NexaGridRowEventArgs>? RowActivated
    {
        add => AddHandler(RowActivatedEvent, value);
        remove => RemoveHandler(RowActivatedEvent, value);
    }

    /// <summary>The item at <paramref name="index"/> of the rows shown.</summary>
    public object? ItemAt(int index) => index >= 0 && index < _rows.Count ? _rows[index] : null;

    /// <summary>Where <paramref name="item"/> is among the rows shown, or -1.</summary>
    public int IndexOf(object? item)
    {
        if (item is null) return -1;
        // A list holding only a window of its rows says where an item is itself: the grid's own look-up would read it all.
        if (_rows is IWindowedRows) return _rows.IndexOf(item);
        if (_itemIndex is null)
        {
            _itemIndex = new Dictionary<object, int>(_rows.Count, ReferenceEqualityComparer.Instance);
            for (var i = 0; i < _rows.Count; i++)
                if (_rows[i] is { } row) _itemIndex.TryAdd(row, i);
        }
        return _itemIndex.TryGetValue(item, out var index) ? index : IndexByEquality(item);
    }

    private int IndexByEquality(object item)
    {
        // A value-equal item stands for the row only when nothing holds that very instance — a record handed in afresh.
        for (var i = 0; i < _rows.Count; i++)
            if (Equals(_rows[i], item)) return i;
        return -1;
    }

    /// <summary>The row made for the item at <paramref name="index"/>, while it is made.</summary>
    public NexaGridRow? RowAt(int index) => _rowsPresenter?.RowAt(index);

    /// <summary>The row made for <paramref name="item"/>, while it is made.</summary>
    public NexaGridRow? RowFor(object? item) => RowAt(IndexOf(item));

    /// <summary>The rows made, top first.</summary>
    public IEnumerable<NexaGridRow> RealizedRows => _rowsPresenter?.RowsInOrder() ?? [];

    /// <summary>Scrolls so <paramref name="item"/>'s row is in view.</summary>
    public void ScrollIntoView(object? item) => ScrollIntoView(IndexOf(item));

    /// <summary>Scrolls so the row at <paramref name="index"/> is in view — and the cell of <paramref name="column"/> in it.</summary>
    public void ScrollIntoView(int index, NexaGridColumn? column = null)
    {
        if (_rowsPresenter is null || index < 0 || index >= _rows.Count) return;
        if (column is { DisplayIndex: >= 0 } shown)
            _rowsPresenter.BringRowIntoView(index, ColumnOffset(shown.DisplayIndex), shown.ActualWidth);
        else
        {
            // Only down the list: across, the view stays where it is.
            var left = _rowsPresenter.Viewport.X;
            _rowsPresenter.BringRowIntoView(index, left, Math.Max(1, _rowsPresenter.Viewport.Width));
        }
    }

    // ── The template ───────────────────────────────────────────────────────

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (_scroller is not null)
        {
            _scroller.ScrollChanged -= OnScrollChanged;
            _scroller.PropertyChanged -= OnScrollerPropertyChanged;
        }

        _headers = e.NameScope.Find<NexaGridHeadersPresenter>("PART_Headers");
        _scroller = e.NameScope.Find<ScrollViewer>("PART_Scroller");
        _rowsPresenter = e.NameScope.Find<NexaGridRowsPresenter>("PART_Rows");
        TakeCopyStrip(e.NameScope);

        _headers?.Attach(this);
        _rowsPresenter?.Attach(this);
        if (_scroller is not null)
        {
            _scroller.ScrollChanged += OnScrollChanged;
            _scroller.PropertyChanged += OnScrollerPropertyChanged;
        }
    }

    internal ScrollViewer? Scroller => _scroller;

    internal NexaGridHeadersPresenter? HeadersPresenter => _headers;

    internal NexaGridRowsPresenter? RowsPresenter => _rowsPresenter;

    private void OnScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (_scroller is null) return;
        _headers?.ScrollAcross(_scroller.Offset.X);
        if (_columnDrag is not null) EndColumnDrag(commit: false);   // a drag measured against a view that moved under it
    }

    /// <summary>
    /// The view moved: the rows for where it now is are made in the same layout pass that moves it — not the one after, as a
    /// viewport-changed event would have them — so a screen reader that scrolls and then reads finds the rows it scrolled to.
    /// </summary>
    private void OnScrollerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ScrollViewer.OffsetProperty || e.Property == ScrollViewer.ViewportProperty) _rowsPresenter?.InvalidateMeasure();

    }

    /// <summary>
    /// Lays the grid out, then reads where its rows begin: only once the whole template is arranged does the rows' place
    /// include the padding and border around them, which a reading while it is still being arranged would miss.
    /// </summary>
    protected override Size ArrangeOverride(Size finalSize)
    {
        var arranged = base.ArrangeOverride(finalSize);
        if (_scroller?.TranslatePoint(default, this) is { } rowsTop) HeaderBandHeight = rowsTop.Y;
        return arranged;
    }

    /// <summary>The part of the rows in view, read from the scroll viewer itself; null before it has been laid out.</summary>
    internal Rect? ScrollView => _scroller is { Viewport.Height: > 0 } scroller
        ? new Rect(new Point(scroller.Offset.X, scroller.Offset.Y), scroller.Viewport)
        : null;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);

        if (change.Property == ItemsSourceProperty) TakeSource(change.GetNewValue<IEnumerable?>());
        else if (change.Property == RowFilterProperty)
        {
            if (_source is IFilterableRows filterable) filterable.FilterBy(RowFilter);
            else Reshape();
        }
        else if (change.Property == RowHeightProperty)
        {
            _extents = new RowExtents(RowHeight);
            _extents.Reset(_rows.Count);
            _rowsPresenter?.Reset();
        }
        else if (change.Property == SelectionUnitProperty)
        {
            _selection.Unit = SelectionUnit;
            RefreshSelectionVisuals();
        }
        else if (change.Property == SelectionModeProperty) _selection.Mode = SelectionMode;
        else if (change.Property == ShowsRowLinesProperty)
            foreach (var row in RealizedRows) row.SetLined(ShowsRowLines);
        else if (change.Property == SectionTemplateProperty)
            foreach (var row in RealizedRows) row.RefreshSection();
    }

    // ── The rows ───────────────────────────────────────────────────────────

    /// <summary>The rows the grid is given: followed as they change, and shown through a projection while filtered or sorted.</summary>
    private void TakeSource(IEnumerable? items)
    {
        CommitEdit();
        if (_sourceChanging is not null) _sourceChanging.CollectionChanged -= OnSourceChanged;
        _sourceChanging = null;

        _source = items switch
        {
            null => Array.Empty<object>(),
            IList list => list,
            _ => items.Cast<object?>().ToList(),
        };

        // A sort the grid made was of the list it had; a new list arrives in its own order.
        if (_sortedBy is not null)
        {
            _sortedBy.SortDirection = null;
            _sortedBy = null;
        }

        Reshape(keepSelection: false);
        ScrollToTop();
    }

    private void ScrollToTop()
    {
        if (_scroller is { Offset.Y: > 0 } scroller) scroller.Offset = scroller.Offset.WithY(0);
    }

    private void OnSourceChanged(object? sender, NotifyCollectionChangedEventArgs e) => OnRowsChanged(e);

    /// <summary>
    /// Shows the source through a projection while it is filtered or the grid sorts it, and as it is otherwise. Whatever was
    /// selected stays selected where it is still shown.
    /// </summary>
    private void Reshape(bool keepSelection = true)
    {
        CommitEdit();
        var kept = keepSelection ? SelectionToKeep() : SelectionKept.Nothing;
        // A list that sorts or filters itself is handed those (Sort, and RowFilter's change); the grid orders and hides only
        // what it holds all of — never a list holding a window of its rows, which only the list can see whole.
        var order = _sortedBy is { SortKey: { } key, SortDirection: { } direction } && _source is not (ISortableRows or IWindowedRows)
            ? new MemberPath(key).Comparer(direction == ListSortDirection.Ascending)
            : null;
        var filter = _source is IFilterableRows or IWindowedRows ? null : RowFilter;

        if (_rowsChanging is not null) _rowsChanging.CollectionChanged -= OnRowsChangedHandler;
        _rowsChanging = null;
        if (_sourceChanging is not null) _sourceChanging.CollectionChanged -= OnSourceChanged;
        _sourceChanging = null;

        if (filter is null && order is null)
        {
            _projection?.Dispose();
            _projection = null;
            _rows = _source;
        }
        else if (_projection is not null && ReferenceEquals(_projection.Source, _source))
        {
            _rows = _projection;
            _rowsChanging = _projection;
            _projection.Reshape(filter, order);   // a Reset, which the handler below is not yet hearing
        }
        else
        {
            _projection?.Dispose();
            _projection = new RowProjection(_source, filter, order);
            _rows = _projection;
        }

        if (_rows is INotifyCollectionChanged changing)
        {
            _rowsChanging = changing;
            changing.CollectionChanged += OnRowsChangedHandler;
        }

        using (_selection.Defer())
        {
            ResetRows();
            KeepSelection(kept);
        }
    }

    private void OnRowsChangedHandler(object? sender, NotifyCollectionChangedEventArgs e) => OnRowsChanged(e);

    private void ResetRows()
    {
        _itemIndex = null;
        StopRowWork();
        _extents.Reset(_rows.Count);
        _selection.RowsReset(_rows.Count);
        _rowsPresenter?.Reset();
        _peer?.OnRowsChanged();
    }

    private void OnRowsChanged(NotifyCollectionChangedEventArgs e)
    {
        _itemIndex = null;
        // A search or a copy goes by index: rows that moved under it would have it read the wrong ones. Rows read in place do not.
        if (e.Action != NotifyCollectionChangedAction.Replace) StopRowWork();
        using (_selection.Defer())
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add when e.NewItems is { } added && e.NewStartingIndex >= 0:
                    if (_editing is { } adding && adding.Row?.Index >= e.NewStartingIndex) CommitEdit();
                    _extents.Inserted(e.NewStartingIndex, added.Count);
                    _selection.RowsInserted(e.NewStartingIndex, added.Count);
                    _rowsPresenter?.Inserted(e.NewStartingIndex, added.Count);
                    break;
                case NotifyCollectionChangedAction.Remove when e.OldItems is { } removed && e.OldStartingIndex >= 0:
                    if (_editing is { } removing && removing.Row?.Index >= e.OldStartingIndex) CancelEdit();
                    _extents.Removed(e.OldStartingIndex, removed.Count);
                    _selection.RowsRemoved(e.OldStartingIndex, removed.Count);
                    _rowsPresenter?.Removed(e.OldStartingIndex, removed.Count);
                    break;
                case NotifyCollectionChangedAction.Replace when e.NewStartingIndex >= 0 && e.NewItems is { } now:
                    for (var i = 0; i < now.Count; i++) _rowsPresenter?.Replaced(e.NewStartingIndex + i);
                    break;
                case NotifyCollectionChangedAction.Move when e.OldStartingIndex >= 0 && e.NewStartingIndex >= 0:
                    _extents.Moved(e.OldStartingIndex, e.NewStartingIndex);
                    _selection.RowMoved(e.OldStartingIndex, e.NewStartingIndex);
                    _rowsPresenter?.Moved(e.OldStartingIndex, e.NewStartingIndex);
                    break;
                default:
                    CancelEdit();
                    ResetRows();
                    ScrollToTop();   // a list replaced wholesale is a new list, read from its start
                    break;
            }
        }
        _peer?.OnRowsChanged();
    }

    internal RowExtents Extents => _extents;

    /// <summary>Rows kept made wherever they scroll to: the keyboard's, and an open edit's.</summary>
    internal IEnumerable<int> RowsToKeep()
    {
        if (_selection.Current.Row >= 0) yield return _selection.Current.Row;
        if (_editing?.Row is { Index: >= 0 } editing) yield return editing.Index;
    }

    internal void OnRowRealized(NexaGridRow row)
    {
        row.SetLined(ShowsRowLines);
        row.SetMotion(Moves);
        ApplySelection(row);
    }

    internal void OnRowRecycling(NexaGridRow row)
    {
        if (_editing is { } cell && cell.Row == row) CommitEdit();
    }

    internal void OnRowsRealized() => _peer?.OnRowsChanged();

    internal void OnCellMade(NexaGridRow row, NexaGridCell cell)
    {
        cell.SetMotion(Moves);
        ApplySelection(row, cell);
    }

    // ── Motion ─────────────────────────────────────────────────────────────

    /// <summary>Whether the grid's parts show their changes by moving — the reader's choice, through <see cref="MotionPolicy"/>.</summary>
    internal bool Moves => MotionPolicy.Enabled;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        MotionPolicy.Changed += OnMotionChanged;
        OnMotionChanged(null, EventArgs.Empty);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        MotionPolicy.Changed -= OnMotionChanged;
        EndColumnDrag(commit: false);
        EndRowDrag(commit: false, null);
        StopRowWork();
    }

    private void OnMotionChanged(object? sender, EventArgs e)
    {
        var moves = Moves;
        foreach (var header in _headers?.Headers ?? []) header.SetMotion(moves);
        foreach (var row in RealizedRows)
        {
            row.SetMotion(moves);
            foreach (var cell in row.Cells) cell.SetMotion(moves);
        }
    }

    // ── The columns ────────────────────────────────────────────────────────

    private void OnColumnsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        CommitEdit();
        if (e.OldItems is { } gone)
            foreach (NexaGridColumn column in gone)
            {
                if (_columns.Contains(column)) continue;
                column.Grid = null;
                column.DisplayIndex = -1;
                LogicalChildren.Remove(column);
            }
        if (e.Action == NotifyCollectionChangedAction.Reset)
            foreach (var column in LogicalChildren.OfType<NexaGridColumn>().Where(c => !_columns.Contains(c)).ToList())
            {
                column.Grid = null;
                column.DisplayIndex = -1;
                LogicalChildren.Remove(column);
            }

        for (var i = 0; i < _columns.Count; i++)
        {
            var column = _columns[i];
            if (column.Grid != this)
            {
                column.Grid = this;
                LogicalChildren.Add(column);
            }
            column.DisplayIndex = i;
        }

        if (_sortedBy is not null && !_columns.Contains(_sortedBy))
        {
            _sortedBy = null;
            Reshape();
        }

        _selection.ColumnsReset(_columns.Count);
        _headers?.OnColumnsChanged();
        _rowsPresenter?.OnColumnsChanged();
        LayOutColumns();
        _peer?.OnRowsChanged();
    }

    /// <summary>How wide the columns are together.</summary>
    internal double ColumnsWidth => _offsets[^1];

    /// <summary>Where the column at <paramref name="displayIndex"/> begins.</summary>
    internal double ColumnOffset(int displayIndex) => displayIndex >= 0 && displayIndex < _offsets.Length ? _offsets[displayIndex] : 0;

    /// <summary>The columns any part of which is in view; null before the view is known, when every column is drawn.</summary>
    internal IndexRange? ColumnsOnScreen => _columnsOnScreen;

    /// <summary>Whether a row's cell in <paramref name="column"/> is made though its column is not in view.</summary>
    internal bool MustMakeCell(NexaGridRow row, NexaGridColumn column)
        => column == NamingColumn
           || _columnsOnScreen is null
           || _selection.Current.Row == row.Index && _selection.Current.Column == column.DisplayIndex
           || _editing is { } editing && editing.Column == column && editing.Row == row;

    /// <summary>The column whose cell names a row: the one marked so, else the first with words of its own.</summary>
    public NexaGridColumn? NamingColumn => _columns.FirstOrDefault(c => c.NamesRow) ?? _columns.FirstOrDefault(c => c.Text is not null);

    internal void OnViewportWidthChanged(double width)
    {
        _viewportWidth = width;
        LayOutColumns();
    }

    internal void OnHorizontalViewChanged(double left, double width)
    {
        var shown = width > 0 ? ColumnWidths.Visible(_offsets, left, left + width) : null;
        if (shown == _columnsOnScreen) return;
        _columnsOnScreen = shown;
        _rowsPresenter?.OnColumnLayoutChanged();
    }

    internal void OnColumnWidthChanged() => LayOutColumns();

    internal void OnColumnHeaderChanged(NexaGridColumn column) => _headers?.HeaderFor(column)?.Refresh();

    /// <summary>Works out every column's width and offset for the width in view, and lays the headers and rows out again.</summary>
    private void LayOutColumns()
    {
        var widths = ColumnWidths.Resolve(_columns.Select(c => c.Spec).ToList(), _viewportWidth);
        for (var i = 0; i < _columns.Count; i++) _columns[i].ActualWidth = widths[i];
        _offsets = ColumnWidths.Offsets(widths);

        if (_rowsPresenter is { } rows)
            _columnsOnScreen = rows.Viewport.Width > 0 ? ColumnWidths.Visible(_offsets, rows.Viewport.X, rows.Viewport.Right) : null;

        _headers?.InvalidateMeasure();
        _rowsPresenter?.InvalidateMeasure();
        _rowsPresenter?.OnColumnLayoutChanged();
    }

    // ── Sorting ────────────────────────────────────────────────────────────

    internal void OnHeaderClicked(NexaGridColumn column, global::Avalonia.Input.KeyModifiers modifiers)
    {
        switch (HeaderClick)
        {
            case NexaGridHeaderClick.Sort when column.IsSortable:
                Sort(column);
                break;
            case NexaGridHeaderClick.SelectColumn when SelectionUnit == GridSelectionUnit.Column:
                Focus();
                ApplyGesture(new GridCell(_selection.Current.Row, column.DisplayIndex), modifiers);
                break;
        }
    }

    /// <summary>
    /// Orders the rows by <paramref name="column"/>, the other way from now — or, after down where the grid lets a header return
    /// there (<see cref="CanReturnToOwnOrder"/>), back in the list's own order: the page's sort where it takes
    /// <see cref="SortRequested"/>; else the list's own, where it sorts itself (<see cref="ISortableRows"/>) — a window onto a
    /// file, a model's tree; else the grid's, by the column's <see cref="NexaGridColumn.SortKey"/>, over the list it holds — never
    /// over a list holding a window of its rows (<see cref="IWindowedRows"/>), which stays as it is. Whatever was selected stays
    /// selected where it now stands.
    /// </summary>
    public void Sort(NexaGridColumn column)
    {
        if (!column.IsSortable || column.SortKey is not { } key) return;
        ListSortDirection? direction = column.SortDirection switch
        {
            ListSortDirection.Ascending => ListSortDirection.Descending,
            ListSortDirection.Descending when CanReturnToOwnOrder => null,
            _ => ListSortDirection.Ascending,
        };
        var asked = new NexaGridSortEventArgs(SortRequestedEvent, column, direction);
        RaiseEvent(asked);
        if (asked.Handled) return;
        // Rows the grid does not hold all of are ordered only by the list that does.
        if (_source is IWindowedRows and not ISortableRows) return;

        foreach (var other in _columns)
            if (other != column) other.SortDirection = null;
        column.SortDirection = direction;
        _sortedBy = direction is null ? null : column;

        if (_source is ISortableRows sortable)
        {
            var kept = SelectionToKeep();
            if (direction is { } way) sortable.SortBy(key, way == ListSortDirection.Ascending);
            else sortable.RestoreOwnOrder();
            using (_selection.Defer()) KeepSelection(kept);
            return;
        }
        Reshape();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => _peer = new NexaGridAutomationPeer(this);
}
