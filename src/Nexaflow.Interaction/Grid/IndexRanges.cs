namespace Nexaflow.Interaction.Grid;

/// <summary>An inclusive run of indexes, <see cref="First"/> to <see cref="Last"/>.</summary>
public readonly record struct IndexRange(int First, int Last)
{
    public int Count => Last - First + 1;

    public bool Contains(int index) => index >= First && index <= Last;
}

/// <summary>
/// A set of indexes kept as sorted, disjoint runs — so a million rows selected is one run, not a million entries — which follows
/// the list it indexes: an insert pushes the runs after it down, a removal pulls them up and drops what was removed.
/// </summary>
public sealed class IndexRanges
{
    private readonly List<IndexRange> _runs = [];

    /// <summary>The runs, in order, none touching another.</summary>
    public IReadOnlyList<IndexRange> Runs => _runs;

    /// <summary>How many indexes the set holds.</summary>
    public int Count { get; private set; }

    public bool IsEmpty => _runs.Count == 0;

    /// <summary>The lowest index held, or -1.</summary>
    public int First => _runs.Count == 0 ? -1 : _runs[0].First;

    public bool Contains(int index) => RunHolding(index) >= 0;

    /// <summary>Every index held, lowest first.</summary>
    public IEnumerable<int> Indexes()
    {
        foreach (var run in _runs)
            for (var i = run.First; i <= run.Last; i++) yield return i;
    }

    public void Clear()
    {
        _runs.Clear();
        Count = 0;
    }

    public void Add(int index) => Add(index, index);

    /// <summary>Takes in <paramref name="first"/> to <paramref name="last"/>, merging with every run it touches.</summary>
    public void Add(int first, int last)
    {
        if (last < first) (first, last) = (last, first);
        if (first < 0) throw new ArgumentOutOfRangeException(nameof(first));

        // The runs that touch or overlap the new one — adjacent counts, so [1,2] and [3,4] become [1,4].
        var at = FirstEndingAtOrAfter(first - 1);
        var end = at;
        while (end < _runs.Count && _runs[end].First <= last + 1)
        {
            first = Math.Min(first, _runs[end].First);
            last  = Math.Max(last, _runs[end].Last);
            Count -= _runs[end].Count;
            end++;
        }

        _runs.RemoveRange(at, end - at);
        _runs.Insert(at, new IndexRange(first, last));
        Count += last - first + 1;
    }

    public void Remove(int index) => Remove(index, index);

    /// <summary>Lets go of <paramref name="first"/> to <paramref name="last"/>, splitting a run it falls inside.</summary>
    public void Remove(int first, int last)
    {
        if (last < first) (first, last) = (last, first);

        var at = FirstEndingAtOrAfter(first);
        while (at < _runs.Count && _runs[at].First <= last)
        {
            var run = _runs[at];
            _runs.RemoveAt(at);
            Count -= run.Count;

            if (run.First < first)
            {
                _runs.Insert(at++, new IndexRange(run.First, first - 1));
                Count += first - run.First;
            }
            if (run.Last > last)
            {
                _runs.Insert(at++, new IndexRange(last + 1, run.Last));
                Count += run.Last - last;
            }
        }
    }

    /// <summary><paramref name="count"/> indexes were inserted at <paramref name="at"/>: everything from there on moves down.</summary>
    public void Inserted(int at, int count)
    {
        if (count <= 0) return;
        for (var i = _runs.Count - 1; i >= 0; i--)
        {
            var run = _runs[i];
            if (run.Last < at) break;
            if (run.First >= at)
            {
                _runs[i] = new IndexRange(run.First + count, run.Last + count);
                continue;
            }

            // The insert lands inside this run: it splits, and what was inserted is not held.
            _runs[i] = new IndexRange(run.First, at - 1);
            _runs.Insert(i + 1, new IndexRange(at + count, run.Last + count));
        }
    }

    /// <summary><paramref name="count"/> indexes were removed at <paramref name="at"/>: they go, and everything after moves up.</summary>
    public void Removed(int at, int count)
    {
        if (count <= 0) return;
        Remove(at, at + count - 1);

        for (var i = _runs.Count - 1; i >= 0; i--)
        {
            var run = _runs[i];
            if (run.Last < at) break;
            _runs[i] = new IndexRange(run.First - count, run.Last - count);
        }

        // A removal can close the gap between two runs.
        for (var i = _runs.Count - 1; i > 0; i--)
        {
            if (_runs[i - 1].Last + 1 < _runs[i].First) continue;
            _runs[i - 1] = new IndexRange(_runs[i - 1].First, _runs[i].Last);
            _runs.RemoveAt(i);
        }
    }

    /// <summary>An index moved from <paramref name="from"/> to <paramref name="to"/>; whether it was held goes with it.</summary>
    public void Moved(int from, int to)
    {
        if (from == to) return;
        var held = Contains(from);
        Removed(from, 1);
        Inserted(to, 1);
        if (held) Add(to);
    }

    private int RunHolding(int index)
    {
        int lo = 0, hi = _runs.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) >>> 1;
            var run = _runs[mid];
            if (index < run.First) hi = mid - 1;
            else if (index > run.Last) lo = mid + 1;
            else return mid;
        }
        return -1;
    }

    /// <summary>The first run whose last index is at or after <paramref name="index"/>.</summary>
    private int FirstEndingAtOrAfter(int index)
    {
        int lo = 0, hi = _runs.Count;
        while (lo < hi)
        {
            var mid = (lo + hi) >>> 1;
            if (_runs[mid].Last < index) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }
}
