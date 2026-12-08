using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Tables;

/// <summary>
/// The rows of a <see cref="NexaGrid"/> inside its scroll viewer. It claims the whole list's height, so the scroll viewer scrolls
/// it all, but makes a row only for the items in view and a few either side; a row scrolled away is hidden and handed to the
/// next item that comes into view, so scrolling a million rows makes no more rows than fit on screen. Where every row is one
/// height the arithmetic is exact; where rows size to their content each is measured as it is made, and the rest reckoned.
/// </summary>
public sealed class NexaGridRowsPresenter : Panel
{
    /// <summary>How many rows are made beyond each edge of the view, so a key or a short scroll finds its row already there.</summary>
    private const int RowsBeyondView = 2;

    private readonly Dictionary<int, NexaGridRow> _realized = [];
    private readonly Stack<NexaGridRow> _spare = new();
    private Rect _viewport;
    private NexaGrid? _grid;

    // The scroll viewer's anchoring: every row made is a candidate, so rows inserted or removed above the view leave the row
    // the reader was on where it was, rather than sliding it away.
    private IScrollAnchorProvider? _anchors;

    public NexaGridRowsPresenter()
    {
        EffectiveViewportChanged += (_, e) =>
        {
            if (_viewport == e.EffectiveViewport) return;
            var widthChanged = Math.Abs(_viewport.Width - e.EffectiveViewport.Width) > 0.5;
            var acrossChanged = Math.Abs(_viewport.X - e.EffectiveViewport.X) > 0.5;
            _viewport = e.EffectiveViewport;
            if (widthChanged) _grid?.OnViewportWidthChanged(_viewport.Width);
            if (acrossChanged || widthChanged) _grid?.OnHorizontalViewChanged(_viewport.X, _viewport.Width);
            InvalidateMeasure();
        };
    }

    /// <summary>The part of the rows in view, in the rows' own coordinates.</summary>
    internal Rect Viewport => _viewport;

    /// <summary>The rows made for items, by index.</summary>
    internal IReadOnlyDictionary<int, NexaGridRow> Realized => _realized;

    /// <summary>How many rows a page key passes: as many as are wholly in view.</summary>
    internal int RowsPerPage =>
        _grid is null || _viewport.Height <= 0 ? 10 : Math.Max(1, (int)(_viewport.Height / Math.Max(1, _grid.Extents.Estimate)));

    internal void Attach(NexaGrid grid)
    {
        _grid = grid;
        InvalidateMeasure();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _anchors = null;
        for (var at = this.GetVisualParent(); at is not null; at = at.GetVisualParent())
            if (at is IScrollAnchorProvider anchors)
            {
                _anchors = anchors;
                break;
            }
        foreach (var row in _realized.Values) _anchors?.RegisterAnchorCandidate(row);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        foreach (var row in _realized.Values) _anchors?.UnregisterAnchorCandidate(row);
        _anchors = null;
    }

    internal NexaGridRow? RowAt(int index) => _realized.GetValueOrDefault(index);

    /// <summary>The list changed wholesale: every row is let go, to be made again for the items now in view.</summary>
    internal void Reset()
    {
        foreach (var row in _realized.Values) Recycle(row);
        _realized.Clear();
        InvalidateMeasure();
    }

    /// <summary><paramref name="count"/> items were inserted at <paramref name="at"/>: the rows after move down with their items.</summary>
    internal void Inserted(int at, int count) => Reindex(index => index >= at ? index + count : index);

    /// <summary><paramref name="count"/> items were removed at <paramref name="at"/>: their rows are let go, the rows after move up.</summary>
    internal void Removed(int at, int count) => Reindex(index => index < at ? index : index >= at + count ? index - count : -1);

    /// <summary>The item at <paramref name="from"/> moved to <paramref name="to"/>.</summary>
    internal void Moved(int from, int to) => Reindex(index =>
    {
        if (index == from) return to;
        var gone = index > from ? index - 1 : index;
        return gone >= to ? gone + 1 : gone;
    });

    /// <summary>The item at <paramref name="index"/> was replaced: its row shows the new one.</summary>
    internal void Replaced(int index)
    {
        if (_realized.TryGetValue(index, out var row) && _grid is not null) row.DataContext = _grid.ItemAt(index);
    }

    /// <summary>The rows in view, top first.</summary>
    internal IEnumerable<NexaGridRow> RowsInOrder() => _realized.OrderBy(pair => pair.Key).Select(pair => pair.Value);

    /// <summary>
    /// The grid's columns changed: every row lets go of the cells of columns that went — the rows waiting to be used again as
    /// well as those in use, or a row coming back would draw a gone column's cells over the new ones.
    /// </summary>
    internal void OnColumnsChanged()
    {
        foreach (var row in _realized.Values) row.OnColumnsChanged();
        foreach (var row in _spare) row.OnColumnsChanged();
    }

    /// <summary>
    /// The columns' widths, or those in view, changed: every row lays its cells out again — the rows waiting to be used again as
    /// well as those in use, or a row coming back to the same item would keep the cells' old widths, its words giving them no
    /// reason of their own to be laid out again.
    /// </summary>
    internal void OnColumnLayoutChanged()
    {
        foreach (var row in _realized.Values) row.OnColumnLayoutChanged();
        foreach (var row in _spare) row.OnColumnLayoutChanged();
    }

    /// <summary>Scrolls so the row at <paramref name="index"/> is in view — made or not.</summary>
    internal void BringRowIntoView(int index, double left = 0, double width = 1)
    {
        if (_grid is null || index < 0 || index >= _grid.Extents.Count) return;
        var extents = _grid.Extents;
        this.BringIntoView(new Rect(left, extents.Top(index), Math.Max(1, width), Math.Max(1, extents.Height(index))));
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_grid is null) return default;
        var extents = _grid.Extents;
        var width = Math.Max(_grid.ColumnsWidth, _viewport.Width);

        if (extents.Count == 0)
        {
            foreach (var row in _realized.Values) Recycle(row);
            _realized.Clear();
            return new Size(width, 0);
        }

        // Where the view is, from the scroll viewer — current the moment it scrolls; before its first layout, what it offers
        // stands in for the view.
        var view = _grid.ScrollView ?? _viewport;
        var top = view.Height > 0 ? view.Top : 0;
        var height = view.Height > 0 ? view.Height : double.IsFinite(availableSize.Height) ? availableSize.Height : 600;

        var first = Math.Max(0, extents.IndexAt(top) - RowsBeyondView);
        var last = extents.IndexAt(top + height) + RowsBeyondView;
        var wanted = new HashSet<int>();
        var rowHeight = extents.IsFixed ? extents.Estimate : double.PositiveInfinity;
        var kept = _grid.RowsToKeep().ToHashSet();

        // Rows scrolled away are let go first, so the rows scrolled to are the same rows handed on rather than new ones.
        foreach (var index in _realized.Keys.Where(index => (index < first || index > last) && !kept.Contains(index)).ToList())
        {
            Recycle(_realized[index]);
            _realized.Remove(index);
        }

        // Rows that size to their content can turn out shorter than reckoned, so the run goes on until the view is filled.
        for (var index = first; index < extents.Count && (index <= last || extents.Top(index) < top + height); index++)
        {
            var row = Realize(index);
            wanted.Add(index);
            row.Measure(new Size(width, rowHeight));
            if (!extents.IsFixed) extents.Measured(index, row.DesiredSize.Height);
        }

        // The row the keyboard is in, and an open edit, are kept made wherever they scroll to.
        foreach (var keep in kept)
        {
            if (keep < 0 || keep >= extents.Count || wanted.Contains(keep)) continue;
            var row = Realize(keep);
            wanted.Add(keep);
            row.Measure(new Size(width, rowHeight));
        }

        foreach (var index in _realized.Keys.Where(index => !wanted.Contains(index)).ToList())
        {
            Recycle(_realized[index]);
            _realized.Remove(index);
        }

        _grid.OnRowsRealized();
        return new Size(width, extents.Total);
    }

    // Each row is arranged at the width it measured — its columns' — not handed the whole width to shrink into: a row measured
    // again only because the room it was offered changed keeps its arrangement marked valid, and one arranged in the same rect
    // as before is not arranged again, so a row grown with a star column would stay the width it was first laid out at.
    protected override Size ArrangeOverride(Size finalSize)
    {
        if (_grid is null) return finalSize;
        var extents = _grid.Extents;
        foreach (var (index, row) in _realized)
            row.Arrange(new Rect(0, extents.Top(index), row.DesiredSize.Width, extents.Height(index)));
        return finalSize;
    }

    private NexaGridRow Realize(int index)
    {
        if (_realized.TryGetValue(index, out var row)) return row;

        if (_spare.TryPop(out var spare)) row = spare;
        else
        {
            // Given its item before it joins the tree: a row stands for its item, so it never takes the grid's own data context
            // for it, even for the moment before the item arrives — a style or binding on the row would read the wrong object.
            row = new NexaGridRow(_grid!) { HorizontalAlignment = HorizontalAlignment.Left, Index = index, DataContext = _grid!.ItemAt(index) };
            Children.Add(row);
        }

        row.Index = index;
        row.DataContext = _grid!.ItemAt(index);
        row.RefreshPending();
        row.IsVisible = true;
        _realized[index] = row;
        _anchors?.RegisterAnchorCandidate(row);
        _grid.OnRowRealized(row);
        return row;
    }

    private void Recycle(NexaGridRow row)
    {
        _grid?.OnRowRecycling(row);
        _anchors?.UnregisterAnchorCandidate(row);
        row.IsVisible = false;
        row.Index = -1;
        _spare.Push(row);
    }

    private void Reindex(Func<int, int> moved)
    {
        if (_grid is null) return;
        var held = _realized.ToList();
        _realized.Clear();
        foreach (var (index, row) in held)
        {
            var to = moved(index);
            if (to < 0 || _realized.ContainsKey(to))
            {
                Recycle(row);
                continue;
            }
            row.Index = to;
            _realized[to] = row;
            _grid.OnRowRealized(row);
        }
        InvalidateMeasure();
    }
}
