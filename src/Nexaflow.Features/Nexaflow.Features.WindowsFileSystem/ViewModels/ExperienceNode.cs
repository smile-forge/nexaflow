using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Interaction.Tree;

namespace Nexaflow.Features.WindowsFileSystem.ViewModels;

/// <summary>
/// A level of the file-open experience tree in Options → File Type Actions: one segment of an experience id
/// (<c>/text/markdown</c> is <c>text</c> under the root, then <c>markdown</c> under it) and the levels below it.
/// </summary>
public sealed partial class ExperienceNode : ObservableObject, ITreeNode
{
public ExperienceNode(string segment, string fullId)
{
    Segment = segment;
    FullId  = fullId;
    Children.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasChildren));
}

    /// <summary>The words shown for this level.</summary>
    public string Segment { get; }

    /// <summary>The experience id this level stands for.</summary>
    public string FullId { get; }

    public ObservableCollection<ExperienceNode> Children { get; } = [];

    IReadOnlyList<ITreeNode> ITreeNode.Children => Children;

    /// <summary>Whether there are levels below this one: what its expander is drawn for.</summary>
    public bool HasChildren => Children.Count > 0;

    /// <summary>Open by default: the tree is short, and every experience is there to be found.</summary>
    [ObservableProperty] private bool _isExpanded = true;
}
