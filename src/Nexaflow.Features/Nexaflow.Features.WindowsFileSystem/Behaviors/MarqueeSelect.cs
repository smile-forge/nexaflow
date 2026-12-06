using System.Collections;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Nexaflow.Features.WindowsFileSystem.Behaviors;

/// <summary>
/// Rubber-band ("marquee") selection for a multi-select <see cref="DataGrid"/>: press in the empty space no row occupies,
/// drag, and every row the band crosses is selected. Switch it on with <c>beh:MarqueeSelect.IsEnabled="True"</c>.
/// <para>
/// A press that lands on a row is left alone — that gesture already means "select this, and maybe drag it somewhere" — so
/// this arms only where the grid would otherwise have nothing to say. Ctrl adds to the selection that was there instead
/// of replacing it.
/// </para>
/// <para>
/// The band is resolved to rows by index rather than by hit-testing (see <see cref="MarqueeRange"/>), which is what lets
/// it cover rows virtualisation has never made, and its horizontal extent is ignored: a details row spans the grid, so a
/// band that crosses one vertically crosses it at all — as Explorer's details view does.
/// </para>
/// </summary>
public static class MarqueeSelect
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<DataGrid, bool>("IsEnabled", typeof(MarqueeSelect));

    public static bool GetIsEnabled(DataGrid grid) => grid.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DataGrid grid, bool value) => grid.SetValue(IsEnabledProperty, value);

    /// <summary>Per-grid state, hung off the grid itself so the behaviour stays static.</summary>
    private static readonly AttachedProperty<Controller?> ControllerProperty =
        AvaloniaProperty.RegisterAttached<DataGrid, Controller?>("Controller", typeof(MarqueeSelect));

    static MarqueeSelect()
    {
        IsEnabledProperty.Changed.AddClassHandler<DataGrid>((grid, e) =>
        {
            grid.GetValue(ControllerProperty)?.Detach();
            grid.SetValue(ControllerProperty, e.NewValue is true ? new Controller(grid) : null);
        });
    }

    private sealed class Controller
    {
        private readonly DataGrid _grid;

        private Canvas? _layer;
        private Rectangle? _band;
        private DispatcherTimer? _autoScroll;

        private bool _armed, _active, _additive;
        private Point _pressedAt;          // grid coordinates, for the drag threshold
        private Point _current;            // grid coordinates, the latest pointer position
        private double _anchorDocY;        // where the press landed, in whole-list coordinates
        private int _anchorIndex;
        private (int First, int Last)? _applied;
        private HashSet<object> _keep = [];   // the Ctrl-kept selection, never unselected by the band
        private IPointer? _pointer;

        public Controller(DataGrid grid)
        {
            _grid = grid;
            // Tunnelled, and heard handled or not: the grid takes presses for its own selection, and the band is decided first.
            _grid.AddHandler(InputElement.PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, handledEventsToo: true);
            _grid.AddHandler(InputElement.PointerMovedEvent, OnMove, RoutingStrategies.Tunnel, handledEventsToo: true);
            _grid.AddHandler(InputElement.PointerReleasedEvent, OnRelease, RoutingStrategies.Tunnel, handledEventsToo: true);
            _grid.AddHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        public void Detach()
        {
            End();
            _grid.RemoveHandler(InputElement.PointerPressedEvent, OnPress);
            _grid.RemoveHandler(InputElement.PointerMovedEvent, OnMove);
            _grid.RemoveHandler(InputElement.PointerReleasedEvent, OnRelease);
            _grid.RemoveHandler(InputElement.PointerCaptureLostEvent, OnCaptureLost);
        }

        private IList? Items => _grid.ItemsSource as IList;

        // ── Gesture ───────────────────────────────────────────────────────────

        private void OnPress(object? sender, PointerPressedEventArgs e)
        {
            _armed = false;
            if (!e.GetCurrentPoint(_grid).Properties.IsLeftButtonPressed || e.ClickCount > 1) return;
            if (_grid.SelectionMode != DataGridSelectionMode.Extended) return;
            if (BlocksMarquee(e.Source as StyledElement)) return;
            if (Rows() is not { } rows || Items is not { Count: > 0 } items) return;
            if (Measure(rows) is not { } measure) return;

            double y = e.GetPosition(rows).Y;
            _anchorDocY  = measure.Offset + y;
            _anchorIndex = MarqueeRange.IndexAt(y - measure.FirstTop, measure.RowHeight, measure.FirstIndex, items.Count);
            _pressedAt   = e.GetPosition(_grid);
            _current     = _pressedAt;
            _additive    = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            _pointer     = e.Pointer;
            _armed       = true;

            // Deliberately not handled: a host that clears the selection on a press into empty space must still run.
        }

        private void OnMove(object? sender, PointerEventArgs e)
        {
            if (!_armed) return;
            if (!e.GetCurrentPoint(_grid).Properties.IsLeftButtonPressed) { End(); return; }

            _current = e.GetPosition(_grid);

            if (!_active)
            {
                if (!DragThreshold.Exceeded(_pressedAt, _current)) return;
                Begin();
            }

            Update();
            e.Handled = true;
        }

        private void OnRelease(object? sender, PointerReleasedEventArgs e)
        {
            bool wasActive = _active;
            End();
            if (wasActive) e.Handled = true;   // a band is not a click: nothing downstream should read it as one
        }

        private void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e) => End();

        private void Begin()
        {
            _active  = true;
            _applied = null;
            _keep    = _additive ? [.. _grid.SelectedItems.Cast<object>()] : [];
            if (!_additive) _grid.SelectedItems.Clear();

            _pointer?.Capture(_grid);

            if (AdornerLayer.GetAdornerLayer(_grid) is { } adorners)
            {
                _band  = new Rectangle { StrokeThickness = 1, IsHitTestVisible = false };
                _band.Bind(Shape.StrokeProperty, _grid.GetResourceObservable("AccentBrush"));
                _band.Bind(Shape.FillProperty, _grid.GetResourceObservable("AccentBrush", brush => brush is ISolidColorBrush solid
                    ? new SolidColorBrush(solid.Color, 0.18)
                    : null));
                _layer = new Canvas { IsHitTestVisible = false, ClipToBounds = true, Children = { _band } };
                AdornerLayer.SetAdornedElement(_layer, _grid);
                adorners.Children.Add(_layer);
            }

            _autoScroll = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, OnAutoScrollTick);
            _autoScroll.Start();
        }

        private void End()
        {
            _armed = false;
            if (!_active) return;
            _active = false;   // before letting go of the pointer: that raises PointerCaptureLost

            _autoScroll?.Stop();
            _autoScroll = null;

            if (_layer is not null && AdornerLayer.GetAdornerLayer(_grid) is { } adorners) adorners.Children.Remove(_layer);
            _layer = null;
            _band  = null;

            if (_pointer?.Captured == _grid) _pointer.Capture(null);
            _pointer = null;
        }

        // ── Band → selection ──────────────────────────────────────────────────

        private void Update()
        {
            if (Rows() is not { } rows || Items is not { } items || Measure(rows) is not { } measure) return;

            var y = _grid.TranslatePoint(_current, rows)?.Y ?? 0;
            Apply(MarqueeRange.Resolve(_anchorIndex,
                MarqueeRange.IndexAt(y - measure.FirstTop, measure.RowHeight, measure.FirstIndex, items.Count), items.Count));

            // The anchor is pinned to the list, not to the screen, so an auto-scroll grows the band rather than dragging it.
            var anchor = rows.TranslatePoint(new Point(0, _anchorDocY - measure.Offset), _grid) ?? default;
            var band   = new Rect(new Point(_pressedAt.X, anchor.Y), _current).Intersect(RowsBounds(rows));
            if (_band is null) return;
            Canvas.SetLeft(_band, band.X);
            Canvas.SetTop(_band, band.Y);
            _band.Width  = Math.Max(0, band.Width);
            _band.Height = Math.Max(0, band.Height);
        }

        /// <summary>Moves the selection to <paramref name="range"/>, touching only the rows that entered or left it.</summary>
        private void Apply((int First, int Last)? range)
        {
            if (_applied == range || Items is not { } items) return;

            var selected = _grid.SelectedItems;
            int count    = items.Count;

            if (_applied is { } was)
                for (int i = was.First; i <= was.Last && i < count; i++)
                {
                    if (range is { } still && i >= still.First && i <= still.Last) continue;
                    var item = items[i]!;
                    if (!_keep.Contains(item)) selected.Remove(item);
                }

            if (range is { } now)
                for (int i = now.First; i <= now.Last && i < count; i++)
                {
                    if (_applied is { } had && i >= had.First && i <= had.Last) continue;
                    var item = items[i]!;
                    if (!_keep.Contains(item) && !selected.Contains(item)) selected.Add(item);
                }

            _applied = range;
        }

        private void OnAutoScrollTick(object? sender, EventArgs e)
        {
            if (!_active || Rows() is not { } rows || Items is not { } items || Measure(rows) is not { } measure) return;

            var y = _grid.TranslatePoint(_current, rows)?.Y ?? 0;
            int next;
            if (y < 0) next = measure.FirstIndex - 1;
            else if (y > rows.Bounds.Height) next = measure.LastIndex + 1;
            else return;

            if (next < 0 || next >= items.Count) return;
            _grid.ScrollIntoView(items[next], null);
            Update();
        }

        // ── Measuring the grid ────────────────────────────────────────────────

        private DataGridRowsPresenter? Rows()
            => _grid.GetVisualDescendants().OfType<DataGridRowsPresenter>().FirstOrDefault();

        /// <summary>
        /// Where the rows stand: the first one on screen, its top, the uniform row height, and the offset of the rows'
        /// area from the top of the whole list — read off the rows that exist, since a virtualising grid makes no others.
        /// </summary>
        private static Metrics? Measure(DataGridRowsPresenter rows)
        {
            var shown = rows.Children.OfType<DataGridRow>()
                .Where(r => r.IsVisible && r.Index >= 0 && r.Bounds.Height > 0)
                .OrderBy(r => r.Index)
                .ToList();
            if (shown.Count == 0) return null;

            var first = shown.FirstOrDefault(r => r.Bounds.Bottom > 0) ?? shown[0];
            double height = first.Bounds.Height;
            return new Metrics(first.Index, shown[^1].Index, first.Bounds.Y, height, first.Index * height - first.Bounds.Y);
        }

        private readonly record struct Metrics(int FirstIndex, int LastIndex, double FirstTop, double RowHeight, double Offset);

        private Rect RowsBounds(DataGridRowsPresenter rows)
        {
            var origin = rows.TranslatePoint(default, _grid) ?? default;
            return new Rect(origin, rows.Bounds.Size);
        }

        /// <summary>True where a press already means something else: a row, a column header, a scroll bar.</summary>
        private bool BlocksMarquee(StyledElement? source)
        {
            for (var at = source; at is not null && !ReferenceEquals(at, _grid); at = (at as Visual)?.GetVisualParent() as StyledElement)
                if (at is DataGridRow or DataGridColumnHeader or ScrollBar or Thumb) return true;
            return false;
        }
    }
}
