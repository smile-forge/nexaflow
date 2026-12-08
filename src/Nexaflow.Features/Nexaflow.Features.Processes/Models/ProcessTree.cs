namespace Nexaflow.Features.Processes.Models;

/// <summary>
/// The running processes as a forest, keyed by PID: the latest sample of each, who is whose parent, and the walk that lays them
/// out as the list shows them. Folding in a snapshot says which PIDs are new to it — never seen, or reused by a process that
/// started later — and which are gone, so whoever keeps one thing per process knows what to make and what to drop.
/// <para>
/// A process is nested under its parent only when the parent is itself running and linking them closes no loop: Windows
/// reuses PIDs, so a "parent" can be a stranger that took the id, a process its own parent, or two processes each other's.
/// Such a process is a root instead — nothing is lost, and the walk always ends.
/// </para>
/// </summary>
public sealed class ProcessTree
{
    private readonly Dictionary<int, ProcessSample> _samples = [];
    private readonly Dictionary<int, List<int>> _children = [];
    private readonly Dictionary<int, int> _parents = [];
    private readonly List<int> _roots = [];

    /// <summary>How many processes the last snapshot held.</summary>
    public int Count => _samples.Count;

    /// <summary>Every running process's latest sample.</summary>
    public IEnumerable<ProcessSample> Samples => _samples.Values;

    /// <summary>The processes no running process parents.</summary>
    public IReadOnlyList<int> Roots => _roots;

    public ProcessSample? Find(int pid) => _samples.GetValueOrDefault(pid);

    /// <summary>The processes <paramref name="pid"/> started that are still running and nest under it.</summary>
    public IReadOnlyList<int> ChildrenOf(int pid) => _children.TryGetValue(pid, out var kids) ? kids : [];

    public bool HasChildren(int pid) => _children.TryGetValue(pid, out var kids) && kids.Count > 0;

    /// <summary>The process <paramref name="pid"/> nests under, or null for a root.</summary>
    public int? ParentOf(int pid) => _parents.TryGetValue(pid, out var parent) ? parent : null;

    /// <summary>
    /// Takes <paramref name="snapshot"/> as the running set: its samples replace the last ones, a process missing from it is gone,
    /// and the parent links are drawn again.
    /// </summary>
    public ProcessTreeChange Take(ProcessSnapshot snapshot)
    {
        var fresh = new List<int>();
        var live = new HashSet<int>(snapshot.Processes.Count);

        foreach (var sample in snapshot.Processes)
        {
            if (!live.Add(sample.Pid)) continue;   // a PID listed twice is one process; the first sample stands
            // A different start time on a known PID is another process that took the id.
            if (!_samples.TryGetValue(sample.Pid, out var before)
                || before.StartTime is { } was && sample.StartTime is { } now && was != now)
                fresh.Add(sample.Pid);
            _samples[sample.Pid] = sample;
        }

        var gone = _samples.Keys.Where(pid => !live.Contains(pid)).ToList();
        foreach (var pid in gone) _samples.Remove(pid);

        Link();
        return new ProcessTreeChange(fresh, gone);
    }

    private void Link()
    {
        _children.Clear();
        _parents.Clear();
        _roots.Clear();

        foreach (var sample in _samples.Values)
        {
            var parent = sample.ParentPid;
            if (parent != sample.Pid && _samples.ContainsKey(parent) && !ParentChainReaches(parent, sample.Pid))
            {
                _parents[sample.Pid] = parent;
                if (!_children.TryGetValue(parent, out var kids)) _children[parent] = kids = [];
                kids.Add(sample.Pid);
            }
            else _roots.Add(sample.Pid);
        }
    }

    /// <summary>Whether following <paramref name="start"/>'s parents reaches <paramref name="target"/> — linking target under
    /// start would then close a loop. Bounded against a loop already there.</summary>
    private bool ParentChainReaches(int start, int target)
    {
        var seen = new HashSet<int>();
        for (var at = start; _samples.TryGetValue(at, out var sample); at = sample.ParentPid)
        {
            if (sample.ParentPid == target) return true;
            if (!seen.Add(sample.ParentPid)) return false;
        }
        return false;
    }

    /// <summary>
    /// The processes as the list shows them, each with how deep it sits. As a tree: the roots in <paramref name="order"/>, each
    /// followed by its children in that order where <paramref name="isExpanded"/> says it is open. Flat, or while
    /// <paramref name="filter"/> narrows the list: every process it keeps, in order, at depth 0 — a tree with holes cut in it
    /// would hide a match under a parent that did not match.
    /// </summary>
    public IReadOnlyList<ProcessPlace> Lay(bool asTree, ProcessFilter filter, ProcessOrder order, Func<int, bool> isExpanded)
    {
        var laid = new List<ProcessPlace>(_samples.Count);
        if (!asTree || filter.IsActive)
        {
            var kept = _samples.Values.Where(filter.Matches).ToList();
            kept.Sort(order.Compare);
            foreach (var sample in kept) laid.Add(new ProcessPlace(sample.Pid, 0));
            return laid;
        }

        foreach (var root in Ordered(_roots, order)) Walk(root, 0);
        return laid;

        void Walk(int pid, int depth)
        {
            laid.Add(new ProcessPlace(pid, depth));
            if (!isExpanded(pid) || !_children.TryGetValue(pid, out var kids)) return;
            foreach (var kid in Ordered(kids, order)) Walk(kid, depth + 1);
        }
    }

    private List<int> Ordered(IEnumerable<int> pids, ProcessOrder order)
    {
        var samples = pids.Select(pid => _samples[pid]).ToList();
        samples.Sort(order.Compare);
        return samples.ConvertAll(s => s.Pid);
    }
}

/// <summary>What folding a snapshot into a <see cref="ProcessTree"/> changed: the PIDs new to it, and the PIDs gone from it.</summary>
public sealed record ProcessTreeChange(IReadOnlyList<int> Fresh, IReadOnlyList<int> Gone);

/// <summary>A process's place in the list as shown: which it is, and how deep under its root.</summary>
public readonly record struct ProcessPlace(int Pid, int Depth);
