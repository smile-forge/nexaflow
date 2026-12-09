using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Interaction;
using Nexaflow.Interaction.Tree;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Nexaflow.Shell.Controls;

/// <summary>
/// A row of a picker's tree: a place on disk whose contents are read the first time it is opened.
/// <para>
/// The read runs off the UI thread and lands as one change, because a folder can hold tens of thousands of entries —
/// %TEMP% routinely does — and a picker that read them on the UI thread, one notification each, showed a blank window
/// for seconds before it drew anything. Opening a folder twice reads it once.
/// </para>
/// </summary>
internal abstract partial class PickerNode<TNode> : ObservableObject, ITreeNode where TNode : PickerNode<TNode>
{
    public string FullPath    { get; }
    /// <summary>The row's text; a root takes its fuller label once its provider has described it.</summary>
    [ObservableProperty] private string _displayName;

    /// <summary>Holds a placeholder until the node is opened, which is what gives an unread folder its expander.</summary>
    public RangeObservableCollection<TNode> Children { get; } = [];

    IReadOnlyList<ITreeNode> ITreeNode.Children => Children;

    /// <summary>Whether the node has rows under it to open onto — an unread folder's placeholder counts: what its expander is
    /// drawn for.</summary>
    public bool HasChildren => Children.Count > 0;

    /// <summary>Whether this node only stands in for an unread folder's contents, and so is no row of its own.</summary>
    private bool _isPlaceholder;

    bool ITreeNode.IsPlaceholder => _isPlaceholder;

    [ObservableProperty] private bool _isExpanded;
    private Task? _reading;

    protected PickerNode(string fullPath, string displayName, TNode? placeholder)
    {
        FullPath    = fullPath;
        _displayName = displayName;
        Children.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasChildren));
        if (placeholder is null) return;

        ((PickerNode<TNode>)placeholder)._isPlaceholder = true;
        Children.Add(placeholder);
    }

    /// <summary>
    /// Reads the node's contents into <see cref="Children"/>, once. Called on the UI thread; the read itself is not, and
    /// the children land back on the caller's thread. A place that refuses to be read opens empty.
    /// </summary>
    public Task LoadAsync() => _reading ??= ReadIntoChildrenAsync();

    /// <summary>A node opened is read: the tree expanding it is all it takes.</summary>
    partial void OnIsExpandedChanged(bool value)
    {
        if (value) _ = LoadAsync();
    }

    private async Task ReadIntoChildrenAsync()
    {
        if (FullPath.Length == 0) return;

        var path = FullPath;
        var read = await Task.Run(() =>
        {
            try { return ReadChildren(path); }
            catch (UnauthorizedAccessException) { return []; }
            catch (IOException) { return []; }
        });

        Children.ReplaceAll(read);
    }

    /// <summary>What <paramref name="path"/> holds, in the order it is shown. Runs on a worker thread.</summary>
    protected abstract IReadOnlyList<TNode> ReadChildren(string path);
}
