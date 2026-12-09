using System.ComponentModel;

namespace Nexaflow.Interaction.Tree;

/// <summary>
/// A node a tree shows: its children, whether it is open, and whether it has children to open onto. A tree over these draws
/// them as <see cref="TreeRows"/> — a row for each node whose parents are all open — and follows them as they change.
/// </summary>
/// <remarks>
/// Raise <see cref="INotifyPropertyChanged.PropertyChanged"/> for <see cref="IsExpanded"/> and <see cref="HasChildren"/>, and let
/// <see cref="Children"/> say when it changes (<see cref="System.Collections.Specialized.INotifyCollectionChanged"/>): an open
/// node's children are heard, and a shut node's rows are taken out when it shuts.
/// </remarks>
public interface ITreeNode : INotifyPropertyChanged
{
    /// <summary>The nodes under this one, in the order the tree shows them.</summary>
    IReadOnlyList<ITreeNode> Children { get; }

    /// <summary>Whether the node is open, its children on the rows beneath it.</summary>
    bool IsExpanded { get; set; }

    /// <summary>Whether the node has children to open onto — or, before they are read, is known to have: what its expander
    /// is drawn for.</summary>
    bool HasChildren { get; }

    /// <summary>
    /// Whether the node only stands in for children not yet read, so its parent shows an expander before they are; it is
    /// given no row.
    /// </summary>
    bool IsPlaceholder => false;

    /// <summary>
    /// Whether the node is shown. One a filter leaves out has no row, nor has anything under it; raise
    /// <see cref="INotifyPropertyChanged.PropertyChanged"/> for it as it changes, and the node goes back in at its place.
    /// </summary>
    bool IsShown => true;
}
