using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Nexaflow.Interaction.Tree;

/// <summary>
/// A tree as the rows it draws: every node whose parents are all open, in the order the tree reads from top to bottom, each
/// at its depth.
/// <para>
/// A tree drawn as a list per open node, nested in its parent's, can only estimate where the rows it has not drawn lie — and
/// estimates badly, because an open node's row holds all of its children, so a node opened or shut above moves what is on
/// screen and a node scrolled to is missed. One flat list of rows of one height draws only what is on screen and knows
/// exactly where every row is, however many thousands of children a node has.
/// </para>
/// <para>
/// Opening a node puts its open subtree in after its row and shutting it takes it out, each as one change to
/// <see cref="Rows"/> however many rows that is; a change to an open node's children is told the same way, at its place.
/// </para>
/// </summary>
public sealed class TreeRows : IDisposable
{
    private readonly IEnumerable<ITreeNode> _roots;
    private readonly RowList _rows = [];

    /// <summary>The row each node on the list has.</summary>
    private readonly Dictionary<ITreeNode, TreeRow> _shown = new(ReferenceEqualityComparer.Instance);

    /// <summary>The rows of the open nodes on the list, by the children list of theirs that is heard.</summary>
    private readonly Dictionary<INotifyCollectionChanged, TreeRow> _heard = new(ReferenceEqualityComparer.Instance);

    /// <param name="roots">The tree's roots; heard when they say they change.</param>
    public TreeRows(IEnumerable<ITreeNode> roots)
    {
        _roots = roots;
        Rows   = new ReadOnlyObservableCollection<TreeRow>(_rows);
        if (_roots is INotifyCollectionChanged told) told.CollectionChanged += OnRootsChanged;
        Insert(0, BlockOf(null, _roots));
    }

    /// <summary>The rows, top to bottom.</summary>
    public ReadOnlyObservableCollection<TreeRow> Rows { get; }

    /// <summary>Raised once the rows have changed.</summary>
    public event Action? Changed;

    /// <summary>The row <paramref name="node"/> has, or null while it is not on the list — under a shut node, or none.</summary>
    public TreeRow? RowOf(ITreeNode? node) => node is not null && _shown.TryGetValue(node, out var row) ? row : null;

    /// <summary>Stops following the tree; the rows stay as they are.</summary>
    public void Dispose()
    {
        if (_roots is INotifyCollectionChanged told) told.CollectionChanged -= OnRootsChanged;
        foreach (var row in _rows) Unfollow(row);
        _shown.Clear();
    }

    // ── The arrow keys ────────────────────────────────────────────────────

    /// <summary>Right: a shut node with children opens, and an open one gives the row of its first child to move to.</summary>
    /// <returns>The row to move to; null where the node opened instead, or has nothing under it.</returns>
    public TreeRow? ExpandOrDescend(TreeRow row)
    {
        if (!row.Node.HasChildren) return null;
        if (!row.Node.IsExpanded)
        {
            row.Node.IsExpanded = true;
            return null;
        }

        var at = _rows.IndexOf(row);
        return at >= 0 && at + 1 < _rows.Count && ReferenceEquals(_rows[at + 1].Parent, row) ? _rows[at + 1] : null;
    }

    /// <summary>Left: an open node shuts, and a shut one gives the row of the node it is under to move to.</summary>
    /// <returns>The row to move to; null where the node shut instead, or is one of the roots.</returns>
    public TreeRow? CollapseOrAscend(TreeRow row)
    {
        if (row.Node.IsExpanded && row.Node.HasChildren)
        {
            row.Node.IsExpanded = false;
            return null;
        }
        return row.Parent;
    }

    // ── Laying the rows out ───────────────────────────────────────────────

    /// <summary>The rows <paramref name="nodes"/> make under <paramref name="parent"/>: each one's row, then those of its open
    /// subtree. A placeholder is given none.</summary>
    private static List<TreeRow> BlockOf(TreeRow? parent, IEnumerable nodes)
    {
        var rows = new List<TreeRow>();
        AddBlock(rows, parent, nodes);
        return rows;
    }

    private static void AddBlock(List<TreeRow> rows, TreeRow? parent, IEnumerable nodes)
    {
        foreach (ITreeNode node in nodes)
        {
            if (node.IsPlaceholder) continue;
            var row = new TreeRow(node, parent);
            rows.Add(row);
            if (node.IsExpanded) AddBlock(rows, row, node.Children);
        }
    }

    /// <summary>Where the rows after the open subtree of the row at <paramref name="at"/> begin.</summary>
    private int EndOfBlock(int at)
    {
        var depth = _rows[at].Depth;
        var end   = at + 1;
        while (end < _rows.Count && _rows[end].Depth > depth) end++;
        return end;
    }

    /// <summary>Lays <paramref name="row"/>'s open subtree out under it afresh: none while it is shut.</summary>
    private void Relay(TreeRow row)
    {
        var at = _rows.IndexOf(row);
        if (at < 0) return;
        Remove(at + 1, EndOfBlock(at));
        if (row.Node.IsExpanded) Insert(at + 1, BlockOf(row, row.Node.Children));
    }

    private void Insert(int at, List<TreeRow> rows)
    {
        if (rows.Count == 0) return;
        foreach (var row in rows) Follow(row);
        _rows.InsertRange(at, rows);
    }

    /// <summary>Takes the rows from <paramref name="from"/> up to <paramref name="to"/> off the list.</summary>
    private void Remove(int from, int to)
    {
        if (to <= from) return;
        for (var i = from; i < to; i++) Unfollow(_rows[i]);
        _rows.RemoveRange(from, to - from);
    }

    private void Follow(TreeRow row)
    {
        _shown[row.Node] = row;
        row.Node.PropertyChanged += OnNodeChanged;
        if (row.Node.IsExpanded) Hear(row);
    }

    private void Unfollow(TreeRow row)
    {
        row.Node.PropertyChanged -= OnNodeChanged;
        Unhear(row);
        if (_shown.TryGetValue(row.Node, out var shown) && ReferenceEquals(shown, row)) _shown.Remove(row.Node);
    }

    private void Hear(TreeRow row)
    {
        if (row.Node.Children is INotifyCollectionChanged children && _heard.TryAdd(children, row))
            children.CollectionChanged += OnChildrenChanged;
    }

    private void Unhear(TreeRow row)
    {
        if (row.Node.Children is INotifyCollectionChanged children && _heard.Remove(children))
            children.CollectionChanged -= OnChildrenChanged;
    }

    // ── What changes them ─────────────────────────────────────────────────

    /// <summary>The roots change when a tree starts over, so it is laid out afresh.</summary>
    private void OnRootsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Remove(0, _rows.Count);
        Insert(0, BlockOf(null, _roots));
        Changed?.Invoke();
    }

    /// <summary>A node on the list opened or shut: its open subtree goes in under it, or comes out.</summary>
    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ITreeNode.IsExpanded) || RowOf(sender as ITreeNode) is not { } row) return;

        if (row.Node.IsExpanded) Hear(row);
        else Unhear(row);
        Relay(row);
        Changed?.Invoke();
    }

    /// <summary>An open node's children changed: what came is put in at its place, and what went is taken out with its open
    /// subtree; anything else — a read that replaced them all — lays the node's subtree out again.</summary>
    private void OnChildrenChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (sender is not INotifyCollectionChanged children || !_heard.TryGetValue(children, out var parent)) return;

        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add when e.NewItems is { } added:
                var next = e.NewStartingIndex < 0 ? parent.Node.Children.Count : e.NewStartingIndex + added.Count;
                Insert(PlaceBefore(parent, next), BlockOf(parent, added));
                break;

            case NotifyCollectionChangedAction.Remove when e.OldItems is { } removed:
                foreach (ITreeNode gone in removed)
                {
                    if (RowOf(gone) is not { } row || !ReferenceEquals(row.Parent, parent)) continue;
                    var at = _rows.IndexOf(row);
                    Remove(at, EndOfBlock(at));
                }
                break;

            default:
                Relay(parent);
                break;
        }
        Changed?.Invoke();
    }

    /// <summary>Where rows go that come before <paramref name="parent"/>'s child at <paramref name="next"/>: at the row of the
    /// first child from there that has one, or after the parent's whole open subtree where none does.</summary>
    private int PlaceBefore(TreeRow parent, int next)
    {
        var children = parent.Node.Children;
        for (var i = next; i < children.Count; i++)
            if (RowOf(children[i]) is { } after && ReferenceEquals(after.Parent, parent)) return _rows.IndexOf(after);
        return EndOfBlock(_rows.IndexOf(parent));
    }

    /// <summary>The rows, told to a list a run at a time: a node with thousands of children opens as one change, not one per
    /// child, and not as a reset that would throw away where the list is scrolled to and what it has selected.</summary>
    private sealed class RowList : ObservableCollection<TreeRow>
    {
        private List<TreeRow> Held => (List<TreeRow>)Items;

        public void InsertRange(int at, List<TreeRow> rows)
        {
            CheckReentrancy();
            Held.InsertRange(at, rows);
            Tell(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Add, rows, at));
        }

        public void RemoveRange(int at, int count)
        {
            CheckReentrancy();
            var gone = Held.GetRange(at, count);
            Held.RemoveRange(at, count);
            Tell(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Remove, gone, at));
        }

        private void Tell(NotifyCollectionChangedEventArgs change)
        {
            OnPropertyChanged(new PropertyChangedEventArgs(nameof(Count)));
            OnPropertyChanged(new PropertyChangedEventArgs("Item[]"));
            OnCollectionChanged(change);
        }
    }
}
