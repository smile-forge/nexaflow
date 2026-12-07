using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using Nexaflow.Features.Hdf5.Models;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Features.Hdf5.ViewModels;

/// <summary>
/// A dataset's rows as a grid reads them: one per row of the table, those of the window read standing as themselves and every other
/// one null, which the grid draws as a row still waiting to be read. Only the window is held, so a table of any length costs what is
/// on screen. Asking for a row not read starts reading the window around it; a new window is passed on as the rows it changed, so the
/// grid redraws just those and keeps its place.
/// <para>
/// Being a window (<see cref="IWindowedRows"/>), the grid never walks it: a copy reads the rows it needs through
/// <see cref="ReadRowsAsync"/>, and letters typed into the grid find a row by its index (<see cref="IFindableRows"/>), which is
/// reckoned rather than read.
/// </para>
/// </summary>
public sealed class Hdf5TableRows : IList, IReadOnlyList<object?>, INotifyCollectionChanged, IWindowedRows, IFindableRows
{
    /// <summary>The naming column's sort key: a row is found by its index.</summary>
    public const string IndexKey = nameof(Hdf5TableRow.Index);

    private readonly Hdf5TableReader _reader;
    private readonly Hdf5SliceViewModel _slice;
    private readonly Action<int> _wanted;

    private int _count;
    private int _start;
    private IReadOnlyList<Hdf5TableRow> _window = [];

    /// <param name="reader">Reads a run of rows through the slice as it stands.</param>
    /// <param name="slice">How the dataset lies on the table.</param>
    /// <param name="wanted">Asked to read the window around a row the grid wants and the window does not hold.</param>
    internal Hdf5TableRows(Hdf5TableReader reader, Hdf5SliceViewModel slice, Action<int> wanted)
    {
        _reader = reader;
        _slice  = slice;
        _wanted = wanted;
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    /// <summary>The rows of the table, read or not.</summary>
    public int Count => _count;

    /// <summary>The rows read, from <see cref="WindowStart"/> on.</summary>
    public IReadOnlyList<Hdf5TableRow> Window => _window;

    /// <summary>Where the window's first row stands.</summary>
    public int WindowStart => _start;

    /// <summary>The row at <paramref name="index"/>; null while it is not read, which starts reading the window around it.</summary>
    public object? this[int index]
    {
        get
        {
            var row = RowAt(index);
            if (row is null && index >= 0 && index < _count) _wanted(index);
            return row;
        }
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

    /// <summary>The <paramref name="count"/> rows from <paramref name="first"/>, read through the slice as it stands — one hyperslab.</summary>
    public async ValueTask<IReadOnlyList<object?>> ReadRowsAsync(int first, int count, CancellationToken ct) =>
        await _reader.ReadAsync(_slice.Snapshot(), first, count, ct);

    /// <summary>The first row from <paramref name="from"/> on, going round, whose index begins with <paramref name="prefix"/>; -1 where none does.</summary>
    public Task<int> FindRowAsync(string key, string prefix, int from, CancellationToken ct) =>
        Task.FromResult(key == IndexKey ? IndexBeginningWith(prefix, from, _count) : -1);

    /// <summary>
    /// The first index from <paramref name="from"/> on, going round past the last of <paramref name="count"/>, whose decimal digits
    /// begin with <paramref name="prefix"/>. Reckoned, not searched: the indices beginning with <c>p</c> are <c>p</c>, then
    /// <c>p0</c>–<c>p9</c>, then <c>p00</c>–<c>p99</c> and so on, each run above the one before, so the first of them at or past
    /// <paramref name="from"/> is found in as many steps as an index has digits.
    /// </summary>
    internal static int IndexBeginningWith(string prefix, int from, int count)
    {
        if (count <= 0 || prefix.Length is 0 or > 10 || !prefix.All(char.IsAsciiDigit)) return -1;
        if (prefix[0] == '0') return prefix == "0" ? 0 : -1;   // 0 is the only index written with a leading zero

        long p = long.Parse(prefix, CultureInfo.InvariantCulture);
        if (p >= count) return -1;
        from = Math.Clamp(from, 0, count - 1);
        for (long scale = 1; p * scale < count; scale *= 10)
        {
            long first = p * scale, last = Math.Min((p + 1) * scale - 1, count - 1L);
            if (from <= last) return (int)Math.Max(first, from);
        }
        return (int)p;   // none at or past from: round to the first of them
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

    /// <summary>Where a row stands, from the index it carries — never a walk.</summary>
    public int IndexOf(object? value) => value is Hdf5TableRow row && ReferenceEquals(RowAt(row.Index), row) ? row.Index : -1;

    public bool Contains(object? value) => IndexOf(value) >= 0;

    public void CopyTo(Array array, int index)
    {
        for (int i = 0; i < Count; i++) array.SetValue(RowAt(i), index + i);
    }

    public IEnumerator<object?> GetEnumerator()
    {
        for (int i = 0; i < Count; i++) yield return RowAt(i);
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
