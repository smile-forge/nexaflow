using System.Collections;
using System.Collections.Specialized;
using System.Globalization;
using Nexaflow.Features.Hdf5.Models;
using Nexaflow.Interaction.Grid;

namespace Nexaflow.Features.Hdf5.ViewModels;

/// <summary>
/// A dataset's rows as a grid reads them: one per row of the table, those of the runs read standing as themselves and every other one
/// null, which the grid draws as a row still waiting to be read. Asking for a row not read starts reading the run around it; a run read
/// is passed on as the rows it changed, so the grid redraws just those and keeps its place.
/// <para>
/// It holds the few runs last used (<see cref="MaxRuns"/>), not one: the grid can want rows far apart at once — the screen, and the
/// keyboard's row it keeps drawn wherever it is — and a single window would go back and forth between them, each read undoing the
/// last. A run longer unused than the others is let go of when another is read.
/// </para>
/// <para>
/// Being a window (<see cref="IWindowedRows"/>), the grid never walks it: a copy reads the rows it needs through
/// <see cref="ReadRowsAsync"/>, holding none of them, and letters typed into the grid find a row by its index
/// (<see cref="IFindableRows"/>), which is reckoned rather than read.
/// </para>
/// </summary>
public sealed class Hdf5TableRows : IList, IReadOnlyList<object?>, INotifyCollectionChanged, IWindowedRows, IFindableRows
{
    /// <summary>The naming column's sort key: a row is found by its index.</summary>
    public const string IndexKey = nameof(Hdf5TableRow.Index);

    /// <summary>The most runs held: the screen's one or two, the keyboard's row, and one to spare.</summary>
    public const int MaxRuns = 4;

    /// <summary>A run of rows read, and when it was last used.</summary>
    private sealed class Run(int start, IReadOnlyList<Hdf5TableRow> rows, long used)
    {
        public int Start { get; } = start;
        public IReadOnlyList<Hdf5TableRow> Rows { get; } = rows;
        public int End => Start + Rows.Count;
        public long Used { get; set; } = used;
        public bool Contains(int index) => index >= Start && index < End;
    }

    private readonly Hdf5TableReader _reader;
    private readonly Hdf5SliceViewModel _slice;
    private readonly Action<int> _wanted;

    // Oldest read first, so the newest read of a row — after a re-read — is the one found.
    private readonly List<Run> _runs = [];
    private int _count;
    private long _clock;

    /// <param name="reader">Reads a run of rows through the slice as it stands.</param>
    /// <param name="slice">How the dataset lies on the table.</param>
    /// <param name="wanted">Asked to read the run around a row the grid wants and no run holds.</param>
    internal Hdf5TableRows(Hdf5TableReader reader, Hdf5SliceViewModel slice, Action<int> wanted)
    {
        _reader = reader;
        _slice  = slice;
        _wanted = wanted;
    }

    public event NotifyCollectionChangedEventHandler? CollectionChanged;

    /// <summary>The rows of the table, read or not.</summary>
    public int Count => _count;

    /// <summary>The runs held, oldest read first.</summary>
    internal IReadOnlyList<(int Start, int Count)> Held => [.. _runs.Select(r => (r.Start, r.Rows.Count))];

    /// <summary>The row at <paramref name="index"/>; null while it is not read, which starts reading the run around it.</summary>
    public object? this[int index]
    {
        get
        {
            if (RunOf(index) is { } run)
            {
                run.Used = ++_clock;
                return run.Rows[index - run.Start];
            }
            if (index >= 0 && index < _count) _wanted(index);
            return null;
        }
        set => throw new NotSupportedException();
    }

    /// <summary>The row at <paramref name="index"/> when a run holds it; null while it is not read.</summary>
    public Hdf5TableRow? RowAt(int index) => RunOf(index) is { } run ? run.Rows[index - run.Start] : null;

    /// <summary>The run read from <paramref name="start"/>, as a read from there left it; empty when none is held.</summary>
    public IReadOnlyList<Hdf5TableRow> RunFrom(int start) => _runs.LastOrDefault(r => r.Start == start)?.Rows ?? [];

    /// <summary>Whether one run holds every row from <paramref name="first"/> to <paramref name="last"/>, as far as the table goes.</summary>
    public bool Holds(int first, int last)
    {
        last = Math.Min(last, _count - 1);
        return last < first || _runs.Any(r => r.Contains(first) && r.Contains(last));
    }

    /// <summary>The <paramref name="count"/> rows from <paramref name="first"/>, read through the slice as it stands — one hyperslab — and held by none of the runs.</summary>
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
        _count = Math.Max(0, count);
        _runs.Clear();
        CollectionChanged?.Invoke(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Reset));
    }

    /// <summary>
    /// <paramref name="rows"/> were read from <paramref name="start"/>: held as a run, and passed on as replaced; the run longest
    /// unused is let go of past <see cref="MaxRuns"/>, its rows going back to waiting unless another run holds them.
    /// </summary>
    internal void Hold(int start, IReadOnlyList<Hdf5TableRow> rows)
    {
        if (rows.Count == 0) return;
        var before = _runs.ToArray();
        var run = new Run(start, rows, ++_clock);
        _runs.Add(run);

        var changed = new List<Run> { run };
        while (_runs.Count > MaxRuns)
        {
            var oldest = _runs.MinBy(r => r.Used)!;
            _runs.Remove(oldest);
            changed.Add(oldest);
        }
        foreach (var span in changed) Replaced(span.Start, span.End, before);
    }

    /// <summary>Lets go of every run — read through a slice that no longer stands — its rows going back to waiting.</summary>
    internal void ForgetRuns()
    {
        var before = _runs.ToArray();
        _runs.Clear();
        foreach (var span in before) Replaced(span.Start, span.End, before);
    }

    private void Replaced(int from, int to, IReadOnlyList<Run> before)
    {
        if (CollectionChanged is not { } handler) return;
        from = Math.Max(0, from);
        to   = Math.Min(to, _count);
        if (to <= from) return;

        var now = new object?[to - from];
        var was = new object?[to - from];
        for (int i = 0; i < now.Length; i++)
        {
            now[i] = RowAt(from + i);
            was[i] = Within(before, from + i);
        }
        handler(this, new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, now, was, from));
    }

    private Run? RunOf(int index)
    {
        for (int i = _runs.Count - 1; i >= 0; i--)
            if (_runs[i].Contains(index)) return _runs[i];
        return null;
    }

    private static Hdf5TableRow? Within(IReadOnlyList<Run> runs, int index)
    {
        for (int i = runs.Count - 1; i >= 0; i--)
            if (runs[i].Contains(index)) return runs[i].Rows[index - runs[i].Start];
        return null;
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
