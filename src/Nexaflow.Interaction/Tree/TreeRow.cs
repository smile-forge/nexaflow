namespace Nexaflow.Interaction.Tree;

/// <summary>A node as a tree draws it: one row, at its depth under the tree's roots.</summary>
public sealed class TreeRow
{
    internal TreeRow(ITreeNode node, TreeRow? parent)
    {
        Node   = node;
        Parent = parent;
        Depth  = parent is null ? 0 : parent.Depth + 1;
    }

    /// <summary>The node.</summary>
    public ITreeNode Node { get; }

    /// <summary>The row of the node this one is under; null for one of the tree's roots.</summary>
    public TreeRow? Parent { get; }

    /// <summary>How many levels down from the tree's roots it is — what its row is indented by.</summary>
    public int Depth { get; }

    public override string ToString() => $"{new string(' ', Depth)}{Node}";
}
