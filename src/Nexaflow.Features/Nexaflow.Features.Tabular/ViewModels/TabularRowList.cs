using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Features.Tabular.ViewModels;

/// <summary>
/// The grid's rows: a place for each row shown, holding the row's view-model where the page has read it and nothing — which the grid draws
/// as a row still to come — where it has not. Nothing is held for the places between, so a file of millions of rows costs the window read,
/// not a list of millions.
/// <para>
/// Every change is said the way the grid can follow it without losing its place or its selection: a window read is the places it filled
/// and emptied, replaced; rows counted or found are places added at the end, or taken from it; a new set of rows altogether — another
/// filter, another order — is a reset.
/// </para>
/// <para>
/// A grid never walks it, for a walk would read the file: an item's place is found among the rows held, the rows a copy needs are read
/// from the file a run at a time (<see cref="IWindowedRows"/>), and a typed name is looked for in the file (<see cref="IFindableRows"/>) —
/// the page doing both, as it knows which rows of the file the places show. A header's sort is the page's too (<see cref="ISortableRows"/>):
/// only it holds the rows, and it says the new order as a reset.
/// </para>
/// </summary>
public sealed class TabularRowList : IList, INotifyCollectionChanged, IWindowedRows, IFindableRows, ISortableRows
{
    private readonly ITabularPlaces _places;

    private Dictionary<int, TabularRowViewModel> _held = [];
    private int _count;

    internal TabularRowList(ITabularPlaces places) => _places = places;

    /// <summary>How many times a place not read was asked for — what a grid that walked the list would show as millions.</summary>
    internal long UnreadLookups { get; private set; }

    public async ValueTask<IReadOnlyList<object?>> ReadRowsAsync(int first, int count, CancellationToken ct)
        => [.. await _places.ReadPlacesAsync(first, count, ct)];

    /// <summary>A column's sort key is its index, as the grid's columns are given it.</summary>
    public Task<int> FindRowAsync(string key, string prefix, int from, CancellationToken ct)
        => int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var column)
            ? _places.FindPlaceAsync(column, prefix, from, ct)
            : Task.FromResult(-1);

    public void SortBy(string key, bool ascending)
    {
        if (int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var column)) _places.SortBy(column, ascending);
    }

    public void RestoreOwnOrder() => _places.RestoreFileOrder();

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    public int Count => _count;

    /// <summary>The row at <paramref name="index"/>; null, while it is not read — and the window there is then read.</summary>
    public object? this[int index]
    {
        get
        {
            if (_held.TryGetValue(index, out var row)) return row;
            if (index >= 0 && index < _count)
            {
                UnreadLookups++;
                _places.Want(index);
            }
            return null;
        }
        set => throw new NotSupportedException();
    }

    /// <summary>Holds <paramref name="rows"/> at their places, and nothing anywhere else.</summary>
    public void Hold(IReadOnlyDictionary<int, TabularRowViewModel> rows)
    {
        var before = _held;
        _held = rows.Where(pair => pair.Key >= 0 && pair.Key < _count).ToDictionary();

        var changed = before.Keys.Concat(_held.Keys)
            .Distinct()
            .Where(place => !ReferenceEquals(before.GetValueOrDefault(place), _held.GetValueOrDefault(place)))
            .Order()
            .ToList();

        // One replacement for each run of places side by side.
        for (var start = 0; start < changed.Count;)
        {
            var end = start;
            while (end + 1 < changed.Count && changed[end + 1] == changed[end] + 1) end++;
            var places = changed.GetRange(start, end - start + 1);
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(
                NotifyCollectionChangedAction.Replace,
                places.Select(place => (object?)_held.GetValueOrDefault(place)).ToList(),
                places.Select(place => (object?)before.GetValueOrDefault(place)).ToList(),
                places[0]));
            start = end + 1;
        }
    }

    /// <summary>The rows shown grew or shrank to <paramref name="count"/>: places added or taken at the end.</summary>
    public void Resize(int count)
    {
        count = Math.Max(0, count);
        if (count == _count) return;

        if (count > _count)
        {
            var from = _count;
            _count = count;
            CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(
                NotifyCollectionChangedAction.Add, new Placeholders(count - from), from));
            return;
        }

        var removed = _count - count;
        foreach (var place in _held.Keys.Where(place => place >= count).ToList()) _held.Remove(place);
        _count = count;
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(
            NotifyCollectionChangedAction.Remove, new Placeholders(removed), count));
    }

    /// <summary>A new set of <paramref name="count"/> rows, none of them read yet.</summary>
    public void Reset(int count)
    {
        _held  = [];
        _count = Math.Max(0, count);
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    public int IndexOf(object? value)
    {
        // From the row the item is, not by walking the places.
        if (value is not TabularRowViewModel row) return -1;
        var place = _places.PlaceOf(row.AbsoluteIndex);
        return place >= 0 && _held.TryGetValue(place, out var held) && ReferenceEquals(held, row) ? place : -1;
    }

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public void CopyTo(Array array, int index)
    {
        for (var i = 0; i < _count; i++) array.SetValue(_held.GetValueOrDefault(i), index + i);
    }

    public IEnumerator GetEnumerator()
    {
        for (var i = 0; i < _count; i++) yield return _held.GetValueOrDefault(i);
    }

    public bool IsReadOnly     => true;
    public bool IsFixedSize    => false;
    public bool IsSynchronized => false;
    public object SyncRoot     => this;

    public int  Add(object? value)               => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value)            => throw new NotSupportedException();
    public void RemoveAt(int index)              => throw new NotSupportedException();
    public void Clear()                          => throw new NotSupportedException();

    /// <summary>So many places with nothing in them yet: what an addition or a removal at the end names, with no list made to name it.</summary>
    private sealed class Placeholders(int count) : IList
    {
        public int Count => count;
        public object? this[int index] { get => null; set => throw new NotSupportedException(); }
        public bool IsReadOnly     => true;
        public bool IsFixedSize    => true;
        public bool IsSynchronized => false;
        public object SyncRoot     => this;
        public int  IndexOf(object? value)  => value is null && count > 0 ? 0 : -1;
        public bool Contains(object? value) => IndexOf(value) >= 0;
        public void CopyTo(Array array, int index)
        {
            for (var i = 0; i < count; i++) array.SetValue(null, index + i);
        }
        public IEnumerator GetEnumerator()
        {
            for (var i = 0; i < count; i++) yield return null;
        }
        public int  Add(object? value)               => throw new NotSupportedException();
        public void Insert(int index, object? value) => throw new NotSupportedException();
        public void Remove(object? value)            => throw new NotSupportedException();
        public void RemoveAt(int index)              => throw new NotSupportedException();
        public void Clear()                          => throw new NotSupportedException();
    }
}
