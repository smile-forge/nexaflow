using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Nexaflow.Interaction.Grid;
using Nexaflow.Visuals.Avalonia.Common.Theming;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

public partial class NexaGrid
{
    public static readonly StyledProperty<bool> CanReorderColumnsProperty =
        AvaloniaProperty.Register<NexaGrid, bool>(nameof(CanReorderColumns));

    public static readonly StyledProperty<bool> CanReorderRowsProperty =
        AvaloniaProperty.Register<NexaGrid, bool>(nameof(CanReorderRows));

    public static readonly RoutedEvent<NexaGridColumnMoveEventArgs> ColumnMovingEvent =
        RoutedEvent.Register<NexaGrid, NexaGridColumnMoveEventArgs>(nameof(ColumnMoving), RoutingStrategies.Bubble);

    public static readonly RoutedEvent<NexaGridColumnMoveEventArgs> ColumnMovedEvent =
        RoutedEvent.Register<NexaGrid, NexaGridColumnMoveEventArgs>(nameof(ColumnMoved), RoutingStrategies.Bubble);

    public static readonly RoutedEvent<NexaGridRowMoveEventArgs> RowMoveRequestedEvent =
        RoutedEvent.Register<NexaGrid, NexaGridRowMoveEventArgs>(nameof(RowMoveRequested), RoutingStrategies.Bubble);

    /// <summary>Whether a header can be dragged to another place among the columns, and Ctrl+Shift+arrows move the keyboard's.</summary>
    public bool CanReorderColumns
    {
        get => GetValue(CanReorderColumnsProperty);
        set => SetValue(CanReorderColumnsProperty, value);
    }

    /// <summary>Whether a row can be dragged to another place, and Alt+Up/Down move the keyboard's — the page carrying each move out.</summary>
    public bool CanReorderRows
    {
        get => GetValue(CanReorderRowsProperty);
        set => SetValue(CanReorderRowsProperty, value);
    }

    public event EventHandler<NexaGridColumnMoveEventArgs>? ColumnMoving
    {
        add => AddHandler(ColumnMovingEvent, value);
        remove => RemoveHandler(ColumnMovingEvent, value);
    }

    public event EventHandler<NexaGridColumnMoveEventArgs>? ColumnMoved
    {
        add => AddHandler(ColumnMovedEvent, value);
        remove => RemoveHandler(ColumnMovedEvent, value);
    }

    public event EventHandler<NexaGridRowMoveEventArgs>? RowMoveRequested
    {
        add => AddHandler(RowMoveRequestedEvent, value);
        remove => RemoveHandler(RowMoveRequestedEvent, value);
    }

    // ── Moving a column ────────────────────────────────────────────────────

    /// <summary>A header being dragged: the column, where it began and where it would land, and how far into it it was grabbed.</summary>
    private sealed class ColumnDrag(NexaGridColumnHeader header, int from, double grab)
    {
        public NexaGridColumnHeader Header { get; } = header;
        public int From { get; } = from;
        public double Grab { get; } = grab;
        public int To { get; set; } = from;
    }

    private ColumnDrag? _columnDrag;
    private Rectangle? _dropMark;

    /// <summary>
    /// Moves <paramref name="column"/> to <paramref name="to"/> among the columns: asked first (<see cref="ColumnMoving"/>, which
    /// may refuse it), then moved, the cells on screen sliding from where they stood, then said (<see cref="ColumnMoved"/>).
    /// </summary>
    public bool MoveColumn(NexaGridColumn column, int to)
    {
        var from = _columns.IndexOf(column);
        to = Math.Clamp(to, 0, _columns.Count - 1);
        if (from < 0 || from == to) return false;

        var asking = new NexaGridColumnMoveEventArgs(ColumnMovingEvent, column, from, to);
        RaiseEvent(asking);
        if (asking.Cancel) return false;

        var before = _columns.ToDictionary(c => c, c => ColumnOffset(c.DisplayIndex));
        var current = _selection.Current;
        _columns.Move(from, to);
        if (current.Column == from) _selection.MoveCurrent(current with { Column = to });
        SlideCellsFrom(before);

        RaiseEvent(new NexaGridColumnMoveEventArgs(ColumnMovedEvent, column, from, to));
        return true;
    }

    /// <summary>A header pressed and dragged far enough: it lifts, and follows the pointer along the band.</summary>
    internal void BeginColumnDrag(NexaGridColumnHeader header, double x)
    {
        if (!CanReorderColumns || !header.Column.CanReorder || _columnDrag is not null) return;
        CommitEdit();
        var from = header.Column.DisplayIndex;
        _columnDrag = new ColumnDrag(header, from, ColumnSpace(x) - ColumnOffset(from));
        header.SetDragging(true);
        DragColumnTo(x);
    }

    /// <summary>The dragged header follows <paramref name="x"/>; the headers it passes slide aside to show where it would land.</summary>
    internal void DragColumnTo(double x)
    {
        if (_columnDrag is not { } drag) return;
        var at = ColumnSpace(x);
        var width = drag.Header.Column.ActualWidth;

        // Where it lands: after every other column whose middle its own middle has passed.
        var middle = at - drag.Grab + width / 2;
        var to = 0;
        for (var i = 0; i < _columns.Count; i++)
            if (i != drag.From && ColumnOffset(i) + _columns[i].ActualWidth / 2 < middle) to++;
        drag.To = to;

        foreach (var header in _headers?.Headers ?? [])
        {
            var i = header.Column.DisplayIndex;
            double shift = header == drag.Header ? at - drag.Grab - ColumnOffset(i)
                : drag.From < to && i > drag.From && i <= to ? -width
                : to < drag.From && i >= to && i < drag.From ? width
                : 0;
            header.Shift(shift);
        }

        ShowColumnMark(to <= drag.From ? ColumnOffset(to) : ColumnOffset(to) + _columns[to].ActualWidth);
    }

    /// <summary>The drag ends: dropped, the column moves where it was shown landing; cancelled, everything slides back.</summary>
    internal void EndColumnDrag(bool commit)
    {
        if (_columnDrag is not { } drag) return;
        _columnDrag = null;
        HideMark();

        drag.Header.SetDragging(false);
        foreach (var header in _headers?.Headers ?? []) header.Shift(0, animate: header != drag.Header);
        if (commit && drag.To != drag.From) MoveColumn(drag.Header.Column, drag.To);
    }

    /// <summary>A point across the header band in the columns' own coordinates, which do not move as the grid scrolls.</summary>
    private double ColumnSpace(double x) => x + (_scroller?.Offset.X ?? 0);

    /// <summary>
    /// After the columns moved: every cell on screen starts where it stood and slides to where it now belongs, so the eye follows
    /// the columns rather than seeing them jump. Without motion, they are simply there.
    /// </summary>
    private void SlideCellsFrom(Dictionary<NexaGridColumn, double> before)
    {
        if (!MotionPolicy.Enabled) return;
        UpdateLayout();
        foreach (var row in RealizedRows)
            foreach (var cell in row.Cells)
                if (cell.IsVisible && before.TryGetValue(cell.Column, out var was))
                    cell.SlideFrom(was - ColumnOffset(cell.Column.DisplayIndex));
    }

    // ── Moving a row ───────────────────────────────────────────────────────

    /// <summary>A row being dragged: where it was, and the gap between rows it would drop into.</summary>
    private sealed class RowDrag(NexaGridRow row, int from)
    {
        public NexaGridRow Row { get; } = row;
        public int From { get; } = from;
        public int Gap { get; set; } = from;
    }

    private RowDrag? _rowDrag;
    private NexaGridRow? _rowDragCandidate;
    private DispatcherTimer? _rowDragScroll;
    private Point _rowDragAt;

    /// <summary>
    /// Asks for the row at <paramref name="from"/> to move to <paramref name="to"/> (<see cref="RowMoveRequested"/>): the page
    /// moves it in its data, and the list says so. True when the page took it.
    /// </summary>
    public bool RequestRowMove(int from, int to)
    {
        to = Math.Clamp(to, 0, _rows.Count - 1);
        if (from < 0 || from >= _rows.Count || from == to) return false;
        var asking = new NexaGridRowMoveEventArgs(RowMoveRequestedEvent, ItemAt(from), from, to);
        RaiseEvent(asking);
        if (asking.Handled) ScrollIntoView(to);
        return asking.Handled;
    }

    private void BeginRowDrag(NexaGridRow row, IPointer pointer)
    {
        if (row.Index < 0) return;
        CommitEdit();
        _rowDrag = new RowDrag(row, row.Index);
        row.SetDragging(true);
        pointer.Capture(this);
        _rowDragScroll ??= new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, OnRowDragScroll);
        _rowDragScroll.Start();
    }

    private void DragRowTo(Point at)
    {
        if (_rowDrag is not { } drag || _rowsPresenter is not { } rows) return;
        _rowDragAt = at;
        var y = this.TranslatePoint(at, rows)?.Y ?? 0;
        var index = Math.Clamp(_extents.IndexAt(y), 0, Math.Max(0, _rows.Count - 1));
        var gap = y > _extents.Top(index) + _extents.Height(index) / 2 ? index + 1 : index;
        drag.Gap = Math.Clamp(gap, 0, _rows.Count);

        var lineY = rows.TranslatePoint(new Point(0, _extents.Top(drag.Gap)), this)?.Y ?? 0;
        ShowRowMark(lineY);
    }

    private void EndRowDrag(bool commit, IPointer? pointer)
    {
        if (_rowDrag is not { } drag) return;
        _rowDrag = null;
        _rowDragScroll?.Stop();
        HideMark();
        drag.Row.SetDragging(false);
        if (pointer?.Captured == this) pointer.Capture(null);

        // Dropped into a gap below itself, the row lands one higher than the gap's index: it left its own place first.
        var to = drag.Gap > drag.From ? drag.Gap - 1 : drag.Gap;
        if (commit && to != drag.From) RequestRowMove(drag.From, to);
    }

    /// <summary>A drag held near the top or bottom of the view scrolls it, a row at a time, and the gap follows.</summary>
    private void OnRowDragScroll(object? sender, EventArgs e)
    {
        if (_rowDrag is null || _scroller is null) return;
        var view = _scroller.Bounds;
        var y = this.TranslatePoint(_rowDragAt, _scroller)?.Y ?? 0;
        var step = _extents.Estimate;
        if (y < step) _scroller.Offset = _scroller.Offset.WithY(Math.Max(0, _scroller.Offset.Y - step));
        else if (y > view.Height - step) _scroller.Offset = _scroller.Offset.WithY(_scroller.Offset.Y + step);
        else return;
        DragRowTo(_rowDragAt);
    }

    // ── The keys that move things ──────────────────────────────────────────

    /// <summary>Alt+Up/Down moves the keyboard's row; Ctrl+Shift+Left/Right its column. True where the key was one of them.</summary>
    private bool OnMoveKey(KeyEventArgs e)
    {
        var current = _selection.Current;
        if (e.KeyModifiers == KeyModifiers.Alt && CanReorderRows && current.Row >= 0 && e.Key is Key.Up or Key.Down)
        {
            RequestRowMove(current.Row, current.Row + (e.Key == Key.Up ? -1 : 1));
            return true;
        }

        if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && CanReorderColumns && e.Key is Key.Left or Key.Right
            && ColumnAt(current.Column) is { CanReorder: true } column)
        {
            MoveColumn(column, current.Column + (e.Key == Key.Left ? -1 : 1));
            return true;
        }

        if (e.Key == Key.Escape && (_columnDrag is not null || _rowDrag is not null))
        {
            EndColumnDrag(commit: false);
            EndRowDrag(commit: false, null);
            return true;
        }

        return false;
    }

    // ── The mark that says where a drag would land ─────────────────────────

    private void ShowColumnMark(double columnSpaceX)
    {
        if (_headers is null) return;
        var x = (_headers.TranslatePoint(default, this)?.X ?? 0) + columnSpaceX - (_scroller?.Offset.X ?? 0);
        PlaceMark(new Rect(x - 1, 0, 2, Bounds.Height));
    }

    private void ShowRowMark(double y) => PlaceMark(new Rect(0, y - 1, Bounds.Width, 2));

    private void PlaceMark(Rect where)
    {
        if (AdornerLayer.GetAdornerLayer(this) is not { } adorners) return;
        if (_dropMark is null)
        {
            _dropMark = new Rectangle { IsHitTestVisible = false };
            _dropMark.Bind(Shape.FillProperty, this.GetResourceObservable("AccentBrush"));
            var layer = new Canvas { IsHitTestVisible = false, ClipToBounds = true, Children = { _dropMark } };
            AdornerLayer.SetAdornedElement(layer, this);
            adorners.Children.Add(layer);
        }

        Canvas.SetLeft(_dropMark, where.X);
        Canvas.SetTop(_dropMark, where.Y);
        _dropMark.Width = where.Width;
        _dropMark.Height = where.Height;
    }

    private void HideMark()
    {
        if (_dropMark?.Parent is Canvas layer && AdornerLayer.GetAdornerLayer(this) is { } adorners) adorners.Children.Remove(layer);
        _dropMark = null;
    }

    /// <summary>A transform that moves something <paramref name="x"/> across and <paramref name="y"/> down, in the form motion animates.</summary>
    internal static ITransform Offset(double x, double y)
    {
        var builder = TransformOperations.CreateBuilder(1);
        builder.AppendTranslate(x, y);
        return builder.Build();
    }
}
