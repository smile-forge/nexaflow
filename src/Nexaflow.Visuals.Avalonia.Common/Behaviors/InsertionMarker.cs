using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Platform;

namespace Nexaflow.Visuals.Avalonia.Common.Behaviors;

/// <summary>
/// The line a drag draws across the gap a drop would land in, so a reorder or an insert says where before it happens.
/// <para>
/// One marker exists at a time — moving it is what the caller does on every <c>DragOver</c>, and <see cref="Clear"/>
/// takes it down when the drag leaves or lands. The gap is the one <see cref="ItemGaps"/> numbers, and the line follows
/// the panel's orientation. Drawn on the window's adorner layer, so no item template has to leave room for it.
/// </para>
/// </summary>
public sealed class InsertionMarker
{
    private LineAdorner? _adorner;
    private AdornerLayer? _layer;

    /// <summary>The gap the marker stands in, or null while it is cleared.</summary>
    public int? Gap { get; private set; }

    /// <summary>The line on screen, while there is one: for a test to see where it stands.</summary>
    internal Control? Line => _adorner;

    /// <summary>Moves the line onto <paramref name="gap"/> of <paramref name="list"/>, or clears it when neither item
    /// beside that gap is realized.</summary>
    public void Show(ItemsControl list, int gap)
    {
        if (!ItemGaps.TryGapSegment(list, gap, out var from, out var to, out var horizontal)) { Clear(); return; }

        if (!ReferenceEquals(_adorner?.Adorned, list))
        {
            Clear();
            _layer = AdornerLayer.GetAdornerLayer(list);
            if (_layer is null) return;

            _adorner = new LineAdorner(list);
            AdornerLayer.SetAdornedElement(_adorner, list);
            _layer.Children.Add(_adorner);
        }

        _adorner!.MoveTo(from, to, horizontal);
        Gap = gap;
    }

    public void Clear()
    {
        if (_adorner is not null) _layer?.Children.Remove(_adorner);
        _adorner = null;
        _layer   = null;
        Gap      = null;
    }

    internal sealed class LineAdorner : Control
    {
        private const double Thickness = 2;

        private Point _from, _to;
        private bool  _horizontal;

        public LineAdorner(Control adorned)
        {
            Adorned = adorned;
            IsHitTestVisible = false;   // a drop goes through it to the list
        }

        public Control Adorned { get; }

        public void MoveTo(Point from, Point to, bool horizontal)
        {
            if (from == _from && to == _to && horizontal == _horizontal) return;
            (_from, _to, _horizontal) = (from, to, horizontal);
            InvalidateVisual();
        }

        /// <summary>
        /// The line as drawn over a list of <paramref name="size"/>: kept whole inside it, since the gap before the first
        /// item sits on its edge, where half a line would be clipped away.
        /// </summary>
        internal (Point From, Point To) Segment(Size size)
        {
            var (from, to) = (_from, _to);
            if (_horizontal)
            {
                var x = Math.Clamp(from.X, Thickness / 2, size.Width - Thickness / 2);
                return (from.WithX(x), to.WithX(x));
            }

            var y = Math.Clamp(from.Y, Thickness / 2, size.Height - Thickness / 2);
            return (from.WithY(y), to.WithY(y));
        }

        public override void Render(DrawingContext context)
        {
            var size = Bounds.Size;
            if (size.Width <= 0 || size.Height <= 0) return;

            var (from, to) = Segment(size);
            using (context.PushClip(new Rect(size)))
                context.DrawLine(new Pen(Accent(), Thickness), from, to);
        }

        /// <summary>
        /// The accent the app already uses for "this is where it goes" — the selected row's edge; where the theme names
        /// none, the system's own accent.
        /// </summary>
        private IBrush Accent()
            => Adorned.TryFindResource("AccentBrush", Adorned.ActualThemeVariant, out var found) && found is IBrush brush
                ? brush
                : new ImmutableSolidColorBrush((Application.Current?.PlatformSettings?.GetColorValues() ?? new PlatformColorValues()).AccentColor1);
    }
}
