using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.VisualTree;

namespace Nexaflow.Visuals.Avalonia.Common.Trees.Automation;

/// <summary>
/// The tree as UI Automation reads it: a tree whose selection is its list's. Its children are the rows it has made, top first,
/// each a direct child, as a list's items are — so a row not on screen is not in the automation tree until scrolling makes it,
/// as in any virtualizing list, and a tree of thousands of nodes is a screenful of automation nodes.
/// </summary>
public sealed class NexaTreeAutomationPeer : ListBoxAutomationPeer
{
    public NexaTreeAutomationPeer(NexaTree owner) : base(owner)
    {
        // A row made, handed back or moved changes what the tree holds, and in what order.
        owner.ContainerPrepared      += (_, _) => InvalidateChildren();
        owner.ContainerClearing      += (_, _) => InvalidateChildren();
        owner.ContainerIndexChanged  += (_, _) => InvalidateChildren();
    }

    private new NexaTree Owner => (NexaTree)base.Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Tree;

    protected override string GetClassNameCore() => nameof(NexaTree);

    /// <summary>The rows it has made, top first — the order a reader moves through them, not the order the list made them in.</summary>
    protected override IReadOnlyList<AutomationPeer>? GetChildrenCore()
        => [.. Owner.GetRealizedContainers()
                    .Where(made => made.IsVisible)
                    .OrderBy(Owner.IndexFromContainer)
                    .Select(GetOrCreate)];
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

    /// <summary>The tree it is a row of — the children it is one of — rather than the panel that holds it.</summary>
    protected override AutomationPeer? GetParentCore()
        => Row.FindAncestorOfType<NexaTree>() is { } tree ? GetOrCreate(tree) : base.GetParentCore();
}
