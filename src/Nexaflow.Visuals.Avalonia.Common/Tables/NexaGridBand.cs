using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Nexaflow.Interaction.Grid;
using Nexaflow.Visuals.Avalonia.Common.Behaviors;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

/// <summary>
/// A grid's rubber band: pressed in the empty space no row occupies and dragged, it selects every row it crosses — by index,
/// through the grid's row extents, so it covers rows the grid has never made and grows as it auto-scrolls past the view. Its
/// sideways extent is ignored: a row spans the grid, so a band that crosses one down the list crosses it at all, as Explorer's
/// details view does. Ctrl keeps what was selected before.
/// </summary>
internal sealed class NexaGridBand
{
    private readonly NexaGrid _grid;
    private readonly DragArming _arming = new();

    private Canvas? _layer;
    private Rectangle? _rectangle;
    private DispatcherTimer? _autoScroll;

    private bool _active, _additive;
    private Point _pressedAt, _current;        // the grid's coordinates
    private double _anchorOffset;               // where the press landed, down the whole list
    private int _anchorIndex;
    private IndexRange? _applied;
    private IndexRanges _kept = new();
    private IPointer? _pointer;

    public NexaGridBand(NexaGrid grid)
    {
        _grid = grid;
        // Tunnelled and heard handled or not: whatever the grid does with a move, the band is decided first.
        grid.AddHandler(InputElement.PointerMovedEvent, OnMove, RoutingStrategies.Tunnel, handledEventsToo: true);
        grid.AddHandler(InputElement.PointerReleasedEvent, OnRelease, RoutingStrategies.Tunnel, handledEventsToo: true);
        grid.AddHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    public bool IsActive => _active;

    /// <summary>A press in the empty space below the rows: a band if it is dragged far enough.</summary>
    public void Arm(PointerPressedEventArgs e)
    {
        End();
        if (_grid.RowsPresenter is not { } rows || _grid.RowCount == 0) return;

        _anchorOffset = e.GetPosition(rows).Y;
        _anchorIndex = MarqueeRange.IndexAt(_grid.Extents, _anchorOffset);
        _pressedAt = e.GetPosition(_grid);
        _current = _pressedAt;
        _additive = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        _pointer = e.Pointer;
        _arming.Arm(_pressedAt);
    }

    private void OnMove(object? sender, PointerEventArgs e)
    {
        var point = e.GetCurrentPoint(_grid);
        _arming.ObserveButton(point.Properties.IsLeftButtonPressed);
        if (!_active && !_arming.IsArmed) return;
        if (!point.Properties.IsLeftButtonPressed)
        {
            End();
            return;
        }

        _current = point.Position;
        if (!_active)
        {
            if (!_arming.ShouldStart(_current)) return;
            Begin();
        }

        Update();
        e.Handled = true;
    }

    private void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        var was = _active;
        _arming.Disarm();
        End();
        if (was) e.Handled = true;   // a band is not a click: nothing downstream should read it as one
    }

    private void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (_active) End();
    }

    private void Begin()
    {
        _active = true;
        _applied = null;
        _kept = new IndexRanges();
        if (_additive) foreach (var run in _grid.Selection.Rows.Runs) _kept.Add(run.First, run.Last);
        else _grid.Selection.Clear();

        _pointer?.Capture(_grid);

        if (AdornerLayer.GetAdornerLayer(_grid) is { } adorners)
        {
            _rectangle = new Rectangle { StrokeThickness = 1, IsHitTestVisible = false };
            _rectangle.Bind(Shape.StrokeProperty, _grid.GetResourceObservable("AccentBrush"));
            _rectangle.Bind(Shape.FillProperty, _grid.GetResourceObservable("AccentBrush",
                brush => brush is ISolidColorBrush solid ? new SolidColorBrush(solid.Color, 0.18) : null));
            _layer = new Canvas { IsHitTestVisible = false, ClipToBounds = true, Children = { _rectangle } };
            AdornerLayer.SetAdornedElement(_layer, _grid);
            adorners.Children.Add(_layer);
        }

        _autoScroll = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, OnAutoScroll);
        _autoScroll.Start();
    }

    private void End()
    {
        _arming.Disarm();
        if (!_active) return;
        _active = false;   // before letting go of the pointer: that raises PointerCaptureLost

        _autoScroll?.Stop();
        _autoScroll = null;

        if (_layer is not null && AdornerLayer.GetAdornerLayer(_grid) is { } adorners) adorners.Children.Remove(_layer);
        _layer = null;
        _rectangle = null;

        if (_pointer?.Captured == _grid) _pointer.Capture(null);
        _pointer = null;
    }

    /// <summary>The selection follows the band, touching only the rows that entered or left it.</summary>
    private void Update()
    {
        if (_grid.RowsPresenter is not { } rows) return;
        var offset = _grid.TranslatePoint(_current, rows)?.Y ?? 0;
        var range = MarqueeRange.Resolve(_anchorIndex, MarqueeRange.IndexAt(_grid.Extents, offset), _grid.RowCount);
        Apply(range);

        // The anchor is pinned to the list, not the screen, so an auto-scroll grows the band rather than dragging it.
        var anchor = rows.TranslatePoint(new Point(0, _anchorOffset), _grid) ?? default;
        var view = _grid.Scroller is { } scroller ? new Rect(scroller.TranslatePoint(default, _grid) ?? default, scroller.Bounds.Size) : _grid.Bounds;
        var band = new Rect(new Point(_pressedAt.X, anchor.Y), _current).Intersect(view);
        if (_rectangle is null) return;
        Canvas.SetLeft(_rectangle, band.X);
        Canvas.SetTop(_rectangle, band.Y);
        _rectangle.Width = Math.Max(0, band.Width);
        _rectangle.Height = Math.Max(0, band.Height);
    }

    private void Apply(IndexRange? range)
    {
        if (_applied == range) return;
        var selection = _grid.Selection;
        using (selection.Defer())
        {
            if (_applied is { } was)
                for (var i = was.First; i <= was.Last; i++)
                    if (range is not { } still || !still.Contains(i))
                        if (!_kept.Contains(i)) selection.RemoveRow(i);

            if (range is { } now)
                for (var i = now.First; i <= now.Last; i++)
                    if (_applied is not { } had || !had.Contains(i))
                        selection.AddRow(i);
        }
        _applied = range;
    }

    private void OnAutoScroll(object? sender, EventArgs e)
    {
        if (!_active || _grid.RowsPresenter is not { } rows) return;
        var view = rows.Viewport;
        var y = _grid.TranslatePoint(_current, rows)?.Y ?? 0;
        int next;
        if (y < view.Top) next = _grid.Extents.IndexAt(view.Top) - 1;
        else if (y > view.Bottom) next = _grid.Extents.IndexAt(view.Bottom) + 1;
        else return;

        if (next < 0 || next >= _grid.RowCount) return;
        _grid.ScrollIntoView(next);
        Update();
    }
}
