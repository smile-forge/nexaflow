using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.ProductManager.Model;
using Nexaflow.Interaction.Tree;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Product.Model;

namespace Nexaflow.Features.ProductManager.ViewModels;

/// <summary>
/// A folder or a file in the snaplink picker's tree (only those a snaplink can name). A folder lists what is in it the first
/// time it is opened, until then standing on a placeholder that shows its expander.
/// </summary>
public sealed partial class FileNode : ObservableObject, ITreeNode
{
    private readonly Func<string, IReadOnlyList<FileNode>>? _load;
    private bool _loaded;

    private FileNode(string name, string fullPath, bool isFolder, Func<string, IReadOnlyList<FileNode>>? load, bool isPlaceholder)
    {
        Name          = name;
        FullPath      = fullPath;
        IsFolder      = isFolder;
        IsPlaceholder = isPlaceholder;
        _load         = load;
        if (isFolder) Children.Add(new FileNode("…", string.Empty, false, null, isPlaceholder: true));
    }

    public static FileNode Folder(string name, string fullPath, Func<string, IReadOnlyList<FileNode>> load) => new(name, fullPath, true, load, false);

    public static FileNode File(string name, string fullPath) => new(name, fullPath, false, null, false);

    public string Name { get; }
    public string FullPath { get; }
    public bool IsFolder { get; }

    /// <summary>The stand-in under a folder not yet opened; it is given no row.</summary>
    public bool IsPlaceholder { get; }

    public ObservableCollection<FileNode> Children { get; } = [];

    IReadOnlyList<ITreeNode> ITreeNode.Children => Children;

    public bool HasChildren => Children.Count > 0;

    [ObservableProperty] private bool _isExpanded;

    partial void OnIsExpandedChanged(bool value)
    {
        if (!value || _loaded || _load is null) return;
        _loaded = true;
        Children.Clear();
        foreach (var c in _load(FullPath)) Children.Add(c);
        OnPropertyChanged(nameof(HasChildren));
    }
}

/// <summary>A link the picker offers for the file chosen in it, listed at its depth in the file's outline.</summary>
public sealed record SnaplinkTarget(string Label, int Depth, Snaplink Link);

/// <summary>
/// The snaplink picker beside the snaplinks card: a tree of the product's markdown and code files, and — once a file is
/// chosen — what in it a link can point at (the whole file, its headings, or its types and their members). Produces the
/// <see cref="Snaplink"/> the card adds.
/// </summary>
public sealed partial class SnaplinkPickerViewModel : ObservableObject
{
    private readonly SnaplinkTargetCatalog _catalog;

    public ObservableCollection<FileNode> Roots { get; } = [];
    public ObservableCollection<SnaplinkTarget> Targets { get; } = [];

    /// <summary>The file chosen in the tree; choosing one lists what in it can be linked.</summary>
    [ObservableProperty] private FileNode? _selectedFile;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelectedTarget))]
    private SnaplinkTarget? _selectedTarget;

    [ObservableProperty] private string _selectedFileLabel = Str.Get("ProductManager.Picker.PickFile");

    public bool HasSelectedTarget => SelectedTarget is not null;

    public SnaplinkPickerViewModel(string root)
    {
        _catalog = new SnaplinkTargetCatalog(root);
        foreach (var n in Load(root)) Roots.Add(n);
    }

    private IReadOnlyList<FileNode> Load(string dir) =>
        [.. _catalog.Entries(dir).Select(e => e.IsFolder ? FileNode.Folder(e.Name, e.FullPath, Load) : FileNode.File(e.Name, e.FullPath))];

    partial void OnSelectedFileChanged(FileNode? value)
    {
        Targets.Clear();
        SelectedTarget = null;
        if (value is null || value.IsFolder || value.IsPlaceholder)
        {
            SelectedFileLabel = Str.Get("ProductManager.Picker.PickFile");
            return;
        }

        SelectedFileLabel = _catalog.Relative(value.FullPath);
        foreach (var link in _catalog.LinksIn(value.FullPath)) Targets.Add(new SnaplinkTarget(link.Label, link.Depth, link.Link));
        SelectedTarget = Targets.FirstOrDefault();
    }

    /// <summary>A fresh snaplink for what is chosen, so the one added is not shared with the picker's list.</summary>
    public Snaplink? BuildSelectedLink()
    {
        if (SelectedTarget is not { Link: { } t }) return null;
        return new Snaplink
        {
            Type = t.Type, Doc = t.Doc, TitlePath = t.TitlePath is null ? null : [.. t.TitlePath],
            Class = t.Class, Method = t.Method, Ast = t.Ast, Status = Status.Should
        };
    }
}
