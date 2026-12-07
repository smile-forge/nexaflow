namespace Nexaflow.Interaction.Grid;

/// <summary>
/// Where each row of a virtualizing list stands and how far the list reaches, when only the rows on screen have ever been
/// measured. Rows of one fixed height are exact arithmetic. Rows that size to their content are reckoned at
/// <see cref="Estimate"/> until measured, each measured row correcting the reckoning by how far it differs, so a row's top is
/// <c>index × Estimate</c> plus the corrections before it — summed in a Fenwick tree that keeps only the nodes a measured row
/// touches, so a top, or the row at an offset, costs a logarithm of the list rather than a walk down it, and a list two billion
/// rows long costs what has been measured of it, not a slot for every row.
/// <para>
/// The estimate is fixed by the first row measured and never revised: revising it would move every unmeasured row, and the
/// scroll position with them, each time a taller row came into view.
/// </para>
/// </summary>
public sealed class RowExtents
{
    private readonly double _fixedHeight;
    private readonly Dictionary<int, double> _corrections = [];
    private readonly Dictionary<int, double> _tree = [];   // the Fenwick tree's nodes a correction has reached, by node
    private bool _treeStale = true;

    /// <param name="fixedHeight">Every row's height, or NaN for rows that size to their content.</param>
    /// <param name="estimate">What an unmeasured row is taken for until one is measured, when rows size to their content.</param>
    public RowExtents(double fixedHeight, double estimate = 24)
    {
        _fixedHeight = fixedHeight;
        Estimate = double.IsNaN(fixedHeight) ? estimate : fixedHeight;
        _estimateSettled = !double.IsNaN(fixedHeight);
    }

    private bool _estimateSettled;

    /// <summary>Whether every row is the same height, so nothing is ever measured.</summary>
    public bool IsFixed => !double.IsNaN(_fixedHeight);

    /// <summary>The height an unmeasured row is taken for.</summary>
    public double Estimate { get; private set; }

    /// <summary>How many rows the list holds.</summary>
    public int Count { get; private set; }

    /// <summary>The whole list's height.</summary>
    public double Total => Count == 0 ? 0 : Top(Count);

    /// <summary>The list now holds <paramref name="count"/> rows, none measured — a list replaced wholesale.</summary>
    public void Reset(int count)
    {
        Count = Math.Max(0, count);
        _corrections.Clear();
        _treeStale = true;
    }

    /// <summary><paramref name="count"/> rows were inserted at <paramref name="at"/>, unmeasured.</summary>
    public void Inserted(int at, int count)
    {
        if (count <= 0) return;
        Count += count;
        if (IsFixed) return;
        _treeStale = true;
        if (_corrections.Count > 0) Rekey(index => index >= at ? index + count : index);
    }

    /// <summary><paramref name="count"/> rows were removed at <paramref name="at"/>.</summary>
    public void Removed(int at, int count)
    {
        if (count <= 0) return;
        Count = Math.Max(0, Count - count);
        if (IsFixed) return;
        _treeStale = true;
        if (_corrections.Count > 0) Rekey(index => index < at ? index : index >= at + count ? index - count : -1);
    }

    /// <summary>A row moved from <paramref name="from"/> to <paramref name="to"/>, keeping its measure.</summary>
    public void Moved(int from, int to)
    {
        if (from == to || IsFixed || _corrections.Count == 0) return;
        var had = _corrections.Remove(from, out var correction);
        Rekey(index =>
        {
            var gone = index > from ? index - 1 : index;      // as if removed …
            return gone >= to ? gone + 1 : gone;              // … then inserted at its new place
        });
        if (had) _corrections[to] = correction;
        _treeStale = true;
    }

    /// <summary>
    /// The row at <paramref name="index"/> measured <paramref name="height"/>; true when that moved anything below it. The first
    /// row measured in a list that sizes to content sets the estimate every other row is taken for.
    /// </summary>
    public bool Measured(int index, double height)
    {
        if (IsFixed || index < 0 || index >= Count || double.IsNaN(height)) return false;

        if (!_estimateSettled)
        {
            Estimate = height;
            _estimateSettled = true;
            _treeStale = true;
            return true;
        }

        var correction = height - Estimate;
        var had = _corrections.TryGetValue(index, out var was) ? was : 0;
        if (Math.Abs(correction - had) < 0.01) return false;

        if (Math.Abs(correction) < 0.01) _corrections.Remove(index);
        else _corrections[index] = correction;

        if (!_treeStale) Add(index, correction - had);
        return true;
    }

    /// <summary>The height of the row at <paramref name="index"/>, measured or reckoned.</summary>
    public double Height(int index) =>
        IsFixed ? _fixedHeight : Estimate + (_corrections.TryGetValue(index, out var c) ? c : 0);

    /// <summary>The top of the row at <paramref name="index"/>; <see cref="Count"/> gives the bottom of the last.</summary>
    public double Top(int index)
    {
        index = Math.Clamp(index, 0, Count);
        if (IsFixed) return index * _fixedHeight;
        return index * Estimate + CorrectionsBefore(index);
    }

    /// <summary>The row at <paramref name="offset"/> from the top of the list: clamped to the first and the last.</summary>
    public int IndexAt(double offset)
    {
        if (Count == 0) return -1;
        if (offset <= 0) return 0;
        if (IsFixed) return Math.Min(Count - 1, (int)(offset / _fixedHeight));

        // The last row whose top is at or above the offset: tops only grow, so a binary search finds it.
        int lo = 0, hi = Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) >>> 1;
            if (Top(mid) <= offset) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }

    private void Rekey(Func<int, int> moved)
    {
        var kept = new List<KeyValuePair<int, double>>(_corrections);
        _corrections.Clear();
        foreach (var (index, correction) in kept)
        {
            var to = moved(index);
            if (to >= 0 && to < Count) _corrections[to] = correction;
        }
        _treeStale = true;
    }

    // ── The Fenwick tree over the corrections ──

    private double CorrectionsBefore(int index)
    {
        if (_corrections.Count == 0) return 0;
        if (_treeStale) Rebuild();

        double sum = 0;
        for (var i = index; i > 0; i -= i & -i) sum += _tree.GetValueOrDefault(i);
        return sum;
    }

    // Node numbers run to Count, which may be int.MaxValue: stepped in a long, so the step past the last cannot wrap.
    private void Add(int index, double delta)
    {
        for (long i = index + 1L; i <= Count; i += i & -i)
            _tree[(int)i] = _tree.GetValueOrDefault((int)i) + delta;
    }

    private void Rebuild()
    {
        _tree.Clear();
        _treeStale = false;
        foreach (var (index, correction) in _corrections) Add(index, correction);
    }
}
