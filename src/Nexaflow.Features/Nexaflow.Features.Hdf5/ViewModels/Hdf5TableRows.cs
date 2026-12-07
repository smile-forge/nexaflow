using System.Collections;
using System.Collections.Specialized;
using Nexaflow.Features.Hdf5.Models;

namespace Nexaflow.Features.Hdf5.ViewModels;

/// <summary>
/// A dataset's rows as a grid reads them: one per row of the table, those of the window read standing as themselves and every other
/// one null, which the grid draws as a row still waiting to be read. Only the window is held, so a table of any length costs what is
/// on screen; a new window is passed on as the rows it changed, so the grid redraws just those and keeps its place.
/// </summary>
public sealed class Hdf5TableRows : IList, IReadOnlyList<object?>, INotifyCollectionChanged
{
    private int _count;
    private int _start;
    private IReadOnlyList<Hdf5TableRow> _window = [];

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    /// <summary>The rows of the table, read or not.</summary>
    public int Count => _count;

    /// <summary>The rows read, from <see cref="WindowStart"/> on.</summary>
    public IReadOnlyList<Hdf5TableRow> Window => _window;

    /// <summary>Where the window's first row stands.</summary>
    public int WindowStart => _start;

    public object? this[int index]
    {
        get => RowAt(index);
        set => throw new NotSupportedException();
    }

    /// <summary>The row at <paramref name="index"/> when the window holds it; null while it is not read.</summary>
    public Hdf5TableRow? RowAt(int index) => Within(index, _start, _window);

    /// <summary>Whether the window holds every row from <paramref name="first"/> to <paramref name="last"/>, as far as the table goes.</summary>
    public bool Holds(int first, int last)
    {
        last = Math.Min(last, _count - 1);
        return last < first || (first >= _start && last < _start + _window.Count);
    }

    /// <summary>The table now has <paramref name="count"/> rows, none of them read: a table laid out afresh.</summary>
    internal void Reset(int count)
    {
        _count  = Math.Max(0, count);
        _start  = 0;
        _window = [];
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// The rows from <paramref name="start"/> are now <paramref name="rows"/>: the rows the old window held and those the new one holds
    /// are passed on as replaced — one run where they meet, else two — so a row the window left goes back to waiting.
    /// </summary>
    internal void Show(int start, IReadOnlyList<Hdf5TableRow> rows)
    {
        var (oldStart, oldWindow) = (_start, _window);
        _start  = start;
        _window = rows;
        if (CollectionChanged is not { } handler) return;

        int oldEnd = oldStart + oldWindow.Count, newEnd = start + rows.Count;
        if (oldWindow.Count == 0)                      Replaced(handler, start, newEnd, oldStart, oldWindow);
        else if (rows.Count == 0)                      Replaced(handler, oldStart, oldEnd, oldStart, oldWindow);
        else if (oldEnd >= start && newEnd >= oldStart) Replaced(handler, Math.Min(oldStart, start), Math.Max(oldEnd, newEnd), oldStart, oldWindow);
        else
        {
            Replaced(handler, oldStart, oldEnd, oldStart, oldWindow);
            Replaced(handler, start, newEnd, oldStart, oldWindow);
        }
    }

    private void Replaced(NotifyCollectionChangedEventHandler handler, int from, int to, int oldStart, IReadOnlyList<Hdf5TableRow> oldWindow)
    {
        from = Math.Max(0, from);
        to   = Math.Min(to, _count);
        if (to <= from) return;

        var now = new object?[to - from];
        var was = new object?[to - from];
        for (int i = 0; i < now.Length; i++)
        {
            now[i] = RowAt(from + i);
            was[i] = Within(from + i, oldStart, oldWindow);
        }
        handler(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, now, was, from));
    }

    private static Hdf5TableRow? Within(int index, int start, IReadOnlyList<Hdf5TableRow> window)
    {
        int at = index - start;
        return at >= 0 && at < window.Count ? window[at] : null;
    }

    public int IndexOf(object? value) => value is Hdf5TableRow row && ReferenceEquals(RowAt(row.Index), row) ? row.Index : -1;

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public void CopyTo(Array array, int index)
    {
        for (int i = 0; i < Count; i++) array.SetValue(this[i], index + i);
    }

    public IEnumerator<object?> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return this[i];
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool IsReadOnly     => true;
    public bool IsFixedSize    => false;
    public bool IsSynchronized => false;
    public object SyncRoot     => this;

    public int  Add(object? value)               => throw new NotSupportedException();
    public void Insert(int index, object? value) => throw new NotSupportedException();
    public void Remove(object? value)            => throw new NotSupportedException();
    public void RemoveAt(int index)              => throw new NotSupportedException();
    public void Clear()                          => throw new NotSupportedException();
}
