using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Trees.Automation;

/// <summary>
/// The tree as UI Automation reads it: a tree whose selection is its list's, its items nested as its nodes are — the tree holds
/// the top rows, and each row its own content and then the rows under it, top first. Only the rows the list has made are
/// there, so a row not on screen is not in the automation tree until scrolling makes it, as in any virtualizing list, and a
/// tree of thousands of nodes is a screenful of automation nodes; a made row whose parent's row is not made sits under the
/// tree itself.
/// </summary>
public sealed class NexaTreeAutomationPeer : ListBoxAutomationPeer
{
    public NexaTreeAutomationPeer(NexaTree owner) : base(owner)
    {
        owner.ContainerPrepared      += (_, _) => RowsChanged();
        owner.ContainerClearing      += (_, _) => RowsChanged();
        owner.ContainerIndexChanged  += (_, _) => RowsChanged();
    }

    private new NexaTree Owner => (NexaTree)base.Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tree;

    protected override string GetClassNameCore() => nameof(NexaTree);

    /// <summary>The rows made whose parent's row is not: the roots on screen, and any row whose parent is scrolled away.</summary>
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        var made = Owner.RowsMade();
        var rows = made.Select(item => item.Row).ToHashSet();
        return [.. made.Where(item => item.Row!.Parent is not { } parent || !rows.Contains(parent)).Select(GetOrCreate)];
    }

    /// <summary>A row made, handed back or moved changes which rows hold which — the tree's own, and every made row's.</summary>
    private void RowsChanged()
    {
        InvalidateChildren();
        foreach (var item in Owner.RowsMade())
            if (FromElement(item) is NexaTreeItemAutomationPeer peer) peer.OnRowsChanged();
    }
}

/// <summary>A row as UI Automation reads it: a tree item, selected as a list's item is, that expands and collapses.</summary>
public sealed class NexaTreeItemAutomationPeer : ListItemAutomationPeer, IExpandCollapseProvider
{
    /// <summary>The state last told, so a change is told once.</summary>
    private ExpandCollapseState _told;

    public NexaTreeItemAutomationPeer(NexaTreeItem owner) : base(owner)
    {
        _told = ExpandCollapseState;
        owner.PropertyChanged += OnOwnerChanged;
    }

    private NexaTreeItem Row => (NexaTreeItem)Owner;

    public ExpandCollapseState ExpandCollapseState
        => !Row.HasChildren   ? ExpandCollapseState.LeafNode
         : Row.IsExpanded     ? ExpandCollapseState.Expanded
         :                      ExpandCollapseState.Collapsed;

    public bool ShowsMenu => false;

    public void Expand() => Open(true);

    public void Collapse() => Open(false);

    private void Open(bool open)
    {
        EnsureEnabled();
        if (!Row.HasChildren) throw new InvalidOperationException("The node has no children to show.");
        Row.SetCurrentValue(NexaTreeItem.IsExpandedProperty, open);
    }

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.TreeItem;

    protected override string GetClassNameCore() => nameof(NexaTreeItem);

    private void OnOwnerChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != NexaTreeItem.IsExpandedProperty && e.Property != NexaTreeItem.HasChildrenProperty) return;

        var was = _told;
        _told = ExpandCollapseState;
        if (was != _told) RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, was, _told);
    }

    /// <summary>The row of the node above — while it is made — or else the tree; never the panel that holds the row.</summary>
    protected override AutomationPeer? GetParentCore()
    {
        if (Tree is not { } tree) return base.GetParentCore();
        return Row.Row?.Parent is { } parent && tree.RowsMade().FirstOrDefault(item => ReferenceEquals(item.Row, parent)) is { } above
            ? GetOrCreate(above)
            : GetOrCreate(tree);
    }

    /// <summary>Its own content, then the rows made of the nodes under it, top first.</summary>
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
    {
        var own = base.GetChildrenCore() ?? [];
        if (Tree is not { } tree || Row.Row is not { } row) return own;
        return [.. own, .. tree.RowsMade().Where(item => ReferenceEquals(item.Row!.Parent, row)).Select(GetOrCreate)];
    }

    /// <summary>The rows under it may have come or gone.</summary>
    internal void OnRowsChanged() => InvalidateChildren();

    private NexaTree? Tree => Row.FindAncestorOfType<NexaTree>();
}
