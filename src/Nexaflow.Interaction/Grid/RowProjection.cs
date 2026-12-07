using System.Collections;
using System.Collections.Specialized;

namespace Nexaflow.Interaction.Grid;

/// <summary>
/// A list's rows as a grid shows them: only those <see cref="Filter"/> lets through, in <see cref="Order"/>, or in the list's
/// own order without one. It follows the list as it changes, saying each change as the insert, removal or move it is — so a
/// virtualizing grid keeps its rows, its selection and its place — and says Reset only when the list itself was reset or the
/// filter or order changed.
/// <para>
/// A grid with neither filter nor order shows the list itself and needs none of this. Rows that compare equal keep the list's
/// own order between them, so a sort is stable.
/// </para>
/// </summary>
public sealed class RowProjection : IList, IReadOnlyList<object?>, INotifyCollectionChanged, IDisposable
{
    private readonly IList _source;
    private readonly List<int> _shown = [];   // for each row shown, its index in the source

    public RowProjection(IList source, Func<object?, bool>? filter = null, IComparer<object?>? order = null)
    {
        _source = source;
        Filter = filter;
        Order = order;
        Rebuild();
        if (_source is INotifyCollectionChanged changing) changing.CollectionChanged += OnSourceChanged;
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    /// <summary>The list shown.</summary>
    public IList Source => _source;

    /// <summary>Which rows are shown; all when null.</summary>
    public Func<object?, bool>? Filter { get; private set; }

    /// <summary>The order rows are shown in; the list's own when null.</summary>
    public IComparer<object?>? Order { get; private set; }

    /// <summary>Shows the rows <paramref name="filter"/> lets through, in <paramref name="order"/> — a Reset.</summary>
    public void Reshape(Func<object?, bool>? filter, IComparer<object?>? order)
    {
        Filter = filter;
        Order = order;
        Rebuild();
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>Where the source row at <paramref name="sourceIndex"/> is shown, or -1 when it is not.</summary>
    public int ShownIndexOf(int sourceIndex)
    {
        for (var i = 0; i < _shown.Count; i++)
            if (_shown[i] == sourceIndex) return i;
        return -1;
    }

    public void Dispose()
    {
        if (_source is INotifyCollectionChanged changing) changing.CollectionChanged -= OnSourceChanged;
    }

    // ── The list ──

    public int Count => _shown.Count;

    public object? this[int index]
    {
        get => _source[_shown[index]];
        set => throw new NotSupportedException("A projection shows a list; it is changed through the list.");
    }

    public int IndexOf(object? value)
    {
        for (var i = 0; i < _shown.Count; i++)
            if (Equals(_source[_shown[i]], value)) return i;
        return -1;
    }

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public IEnumerator<object?> GetEnumerator()
    {
        foreach (var index in _shown) yield return _source[index];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public void CopyTo(Array array, int index)
    {
        foreach (var item in this) array.SetValue(item, index++);
    }

    bool IList.IsReadOnly => true;
    bool IList.IsFixedSize => false;
    bool ICollection.IsSynchronized => false;
    object ICollection.SyncRoot => this;
    int IList.Add(object? value) => throw new NotSupportedException();
    void IList.Clear() => throw new NotSupportedException();
    void IList.Insert(int index, object? value) => throw new NotSupportedException();
    void IList.Remove(object? value) => throw new NotSupportedException();
    void IList.RemoveAt(int index) => throw new NotSupportedException();

    // ── Following the source ──

    private void Rebuild()
    {
        _shown.Clear();
        for (var i = 0; i < _source.Count; i++)
            if (Filter is null || Filter(_source[i])) _shown.Add(i);
        if (Order is { } order) _shown.Sort((a, b) => Compare(order, a, b));
    }

    private void OnSourceChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewItems is { } added && e.NewStartingIndex >= 0:
                Inserted(e.NewStartingIndex, added.Count);
                break;
            case NotifyCollectionChangedAction.Remove when e.OldItems is { } removed && e.OldStartingIndex >= 0:
                Removed(e.OldStartingIndex, removed);
                break;
            case NotifyCollectionChangedAction.Replace when e.OldItems is { } was && e.NewItems is { } now && e.NewStartingIndex >= 0:
                Removed(e.NewStartingIndex, was);
                Inserted(e.NewStartingIndex, now.Count);
                break;
            case NotifyCollectionChangedAction.Move when e.OldItems is { Count: 1 } moved && e.OldStartingIndex >= 0 && e.NewStartingIndex >= 0:
                Moved(e.OldStartingIndex, e.NewStartingIndex, moved[0]);
                break;
            default:
                Rebuild();
                CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
                break;
        }
    }

    private void Inserted(int at, int count)
    {
        for (var i = 0; i < _shown.Count; i++)
            if (_shown[i] >= at) _shown[i] += count;

        for (var source = at; source < at + count; source++)
        {
            var item = _source[source];
            if (Filter is not null && !Filter(item)) continue;
            var place = PlaceFor(source);
            _shown.Insert(place, source);
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, item, place));
        }
    }

    private void Removed(int at, IList items)
    {
        var count = items.Count;
        for (var i = _shown.Count - 1; i >= 0; i--)
        {
            var source = _shown[i];
            if (source < at) continue;
            if (source >= at + count)
            {
                _shown[i] = source - count;
                continue;
            }

            _shown.RemoveAt(i);
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, items[source - at], i));
        }
    }

    private void Moved(int from, int to, object? item)
    {
        var was = ShownIndexOf(from);
        for (var i = 0; i < _shown.Count; i++)
        {
            var source = _shown[i];
            if (source == from) _shown[i] = to;
            else if (from < to && source > from && source <= to) _shown[i] = source - 1;
            else if (from > to && source >= to && source < from) _shown[i] = source + 1;
        }
        if (was < 0) return;

        // In the list's own order a move is a move here too; in an order of the grid's, only where it now sorts matters.
        _shown.RemoveAt(was);
        var place = PlaceFor(to);
        _shown.Insert(place, to);
        if (place != was)
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Move, item, place, was));
    }

    /// <summary>Where the source row at <paramref name="source"/> belongs among those shown.</summary>
    private int PlaceFor(int source)
    {
        int lo = 0, hi = _shown.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            var before = Order is { } order ? Compare(order, _shown[mid], source) < 0 : _shown[mid] < source;
            if (before) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private int Compare(IComparer<object?> order, int a, int b)
    {
        var by = order.Compare(_source[a], _source[b]);
        return by != 0 ? by : a.CompareTo(b);
    }
}
