using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

namespace Nexaflow.Interaction.Tree;

/// <summary>
/// A tree as the rows it draws: every shown node whose parents are all open and shown, in the order the tree reads from top
/// to bottom, each at its depth.
/// <para>
/// A tree drawn as a list per open node, nested in its parent's, can only estimate where the rows it has not drawn lie — and
/// estimates badly, because an open node's row holds all of its children, so a node opened or shut above moves what is on
/// screen and a node scrolled to is missed. One flat list of rows draws only what is on screen and knows exactly where every
/// row is, however many thousands of children a node has.
/// </para>
/// <para>
/// Opening a node puts its open subtree in after its row and shutting it takes it out, each as one change to
/// <see cref="Rows"/> however many rows that is; a change to an open node's children is told the same way, at its place, and
/// so is a node a filter leaves out (<see cref="ITreeNode.IsShown"/>) or lets back in.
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

    /// <summary>
    /// The nodes a filter leaves out among the roots and the children of the open nodes on the list, by the row of the node they
    /// are under — null for a root. They have no row, so they are heard here, to be put in at their place when let back in.
    /// </summary>
    private readonly Dictionary<ITreeNode, TreeRow?> _hidden = new(ReferenceEqualityComparer.Instance);

    /// <summary>The same nodes, by what they are under: the parent's row, or the roots' list itself for a root — so a parent's
    /// are let go together, even when the children they were among have been replaced.</summary>
    private readonly Dictionary<object, List<ITreeNode>> _hiddenUnder = new(ReferenceEqualityComparer.Instance);

    /// <param name="roots">The tree's roots; heard when they say they change.</param>
    public TreeRows(IEnumerable<ITreeNode> roots)
    {
        _roots = roots;
        Rows   = new ReadOnlyObservableCollection<TreeRow>(_rows);
        if (_roots is INotifyCollectionChanged told) told.CollectionChanged += OnRootsChanged;
        LayOutRoots();
    }

    /// <summary>The rows, top to bottom.</summary>
    public ReadOnlyObservableCollection<TreeRow> Rows { get; }

    /// <summary>Raised once the rows have changed.</summary>
    public event Action? Changed;

    /// <summary>The row <paramref name="node"/> has, or null while it is not on the list — under a shut node, filtered out, or
    /// none.</summary>
    public TreeRow? RowOf(ITreeNode? node) => node is not null && _shown.TryGetValue(node, out var row) ? row : null;

    /// <summary>Stops following the tree; the rows stay as they are.</summary>
    public void Dispose()
    {
        if (_roots is INotifyCollectionChanged told) told.CollectionChanged -= OnRootsChanged;
        foreach (var row in _rows) Unfollow(row);
        foreach (var node in _hidden.Keys) node.PropertyChanged -= OnHiddenChanged;
        _hidden.Clear();
        _hiddenUnder.Clear();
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

    /// <summary>Whether <paramref name="node"/> is given a row where its parent's children are laid out: a placeholder never is,
    /// and a node a filter leaves out is not while it is.</summary>
    private static bool HasRow(ITreeNode node) => !node.IsPlaceholder && node.IsShown;

    /// <summary>The rows <paramref name="nodes"/> make under <paramref name="parent"/>: each one's row, then those of its open
    /// subtree.</summary>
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
            if (!HasRow(node)) continue;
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

    /// <summary>The roots laid out afresh, and those a filter leaves out heard.</summary>
    private void LayOutRoots()
    {
        Insert(0, BlockOf(null, _roots));
        WatchHiddenUnder(null);
    }

    /// <summary>Lays <paramref name="row"/>'s open subtree out under it afresh: none while it is shut.</summary>
    private void Relay(TreeRow row)
    {
        var at = _rows.IndexOf(row);
        if (at < 0) return;

        Remove(at + 1, EndOfBlock(at));
        UnwatchHiddenUnder(row);
        if (!row.Node.IsExpanded) return;

        Insert(at + 1, BlockOf(row, row.Node.Children));
        WatchHiddenUnder(row);
    }

    /// <summary>Takes the row at <paramref name="at"/> off the list with its open subtree.</summary>
    private void RemoveBlock(int at) => Remove(at, EndOfBlock(at));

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

    /// <summary>Hears an open node's children: the list of them, and those of them a filter leaves out.</summary>
    private void Hear(TreeRow row)
    {
        if (row.Node.Children is INotifyCollectionChanged children && _heard.TryAdd(children, row))
            children.CollectionChanged += OnChildrenChanged;
        WatchHiddenUnder(row);
    }

    private void Unhear(TreeRow row)
    {
        if (row.Node.Children is INotifyCollectionChanged children && _heard.Remove(children))
            children.CollectionChanged -= OnChildrenChanged;
        UnwatchHiddenUnder(row);
    }

    /// <summary>The nodes under <paramref name="parent"/> — the roots, for none — in the order the tree shows them.</summary>
    private IReadOnlyList<ITreeNode> ChildrenOf(TreeRow? parent)
        => parent?.Node.Children ?? _roots as IReadOnlyList<ITreeNode> ?? [.. _roots];

    private void WatchHiddenUnder(TreeRow? parent)
    {
        foreach (var node in ChildrenOf(parent))
            if (!node.IsPlaceholder && !node.IsShown) WatchHidden(node, parent);
    }

    /// <summary>What the hidden nodes under <paramref name="parent"/> are kept by.</summary>
    private object KeyOf(TreeRow? parent) => (object?)parent ?? _roots;

    private void WatchHidden(ITreeNode node, TreeRow? parent)
    {
        if (!_hidden.TryAdd(node, parent)) return;
        node.PropertyChanged += OnHiddenChanged;

        var key = KeyOf(parent);
        if (!_hiddenUnder.TryGetValue(key, out var under)) _hiddenUnder[key] = under = [];
        under.Add(node);
    }

    private void UnwatchHidden(ITreeNode node)
    {
        if (!_hidden.Remove(node, out var parent)) return;
        node.PropertyChanged -= OnHiddenChanged;
        if (_hiddenUnder.TryGetValue(KeyOf(parent), out var under)) under.Remove(node);
    }

    private void UnwatchHiddenUnder(TreeRow? parent)
    {
        if (!_hiddenUnder.Remove(KeyOf(parent), out var under)) return;
        foreach (var node in under)
        {
            _hidden.Remove(node);
            node.PropertyChanged -= OnHiddenChanged;
        }
    }

    // ── What changes them ─────────────────────────────────────────────────

    /// <summary>The roots change when a tree starts over, so it is laid out afresh.</summary>
    private void OnRootsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Remove(0, _rows.Count);
        UnwatchHiddenUnder(null);
        LayOutRoots();
        Changed?.Invoke();
    }

    /// <summary>A node on the list opened or shut, or was left out by a filter: its open subtree goes in under it or comes out,
    /// or its row goes with it.</summary>
    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (RowOf(sender as ITreeNode) is not { } row) return;

        switch (e.PropertyName)
        {
            case nameof(ITreeNode.IsExpanded):
                if (row.Node.IsExpanded) Hear(row);
                else Unhear(row);
                Relay(row);
                break;

            case nameof(ITreeNode.IsShown) when !row.Node.IsShown:
                RemoveBlock(_rows.IndexOf(row));
                WatchHidden(row.Node, row.Parent);
                break;

            default:
                return;
        }
        Changed?.Invoke();
    }

    /// <summary>A node a filter left out is let back in: its row, and its open subtree's, go in at its place.</summary>
    private void OnHiddenChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ITreeNode.IsShown) || sender is not ITreeNode node || !node.IsShown
            || !_hidden.TryGetValue(node, out var parent)) return;

        UnwatchHidden(node);
        var place = IndexIn(ChildrenOf(parent), node);
        if (place < 0) return;

        Insert(PlaceBefore(parent, place + 1), BlockOf(parent, new[] { node }));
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
                foreach (ITreeNode node in added)
                    if (!node.IsPlaceholder && !node.IsShown) WatchHidden(node, parent);
                break;

            case NotifyCollectionChangedAction.Remove when e.OldItems is { } removed:
                foreach (ITreeNode gone in removed)
                {
                    UnwatchHidden(gone);
                    if (RowOf(gone) is { } row && ReferenceEquals(row.Parent, parent)) RemoveBlock(_rows.IndexOf(row));
                }
                break;

            default:
                Relay(parent);
                break;
        }
        Changed?.Invoke();
    }

    /// <summary>Where rows go that come before the child at <paramref name="next"/> of <paramref name="parent"/> — of the roots,
    /// for none: at the row of the first child from there that has one, or after the parent's whole open subtree where none
    /// does.</summary>
    private int PlaceBefore(TreeRow? parent, int next)
    {
        var children = ChildrenOf(parent);
        for (var i = next; i < children.Count; i++)
            if (RowOf(children[i]) is { } after && ReferenceEquals(after.Parent, parent)) return _rows.IndexOf(after);
        return parent is null ? _rows.Count : EndOfBlock(_rows.IndexOf(parent));
    }

    private static int IndexIn(IReadOnlyList<ITreeNode> nodes, ITreeNode node)
    {
        for (var i = 0; i < nodes.Count; i++)
            if (ReferenceEquals(nodes[i], node)) return i;
        return -1;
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
