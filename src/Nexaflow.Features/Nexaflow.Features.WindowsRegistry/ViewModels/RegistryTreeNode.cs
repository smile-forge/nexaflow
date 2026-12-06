using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.WindowsRegistry.Model;
using Nexaflow.Features.WindowsRegistry.Services;

namespace Nexaflow.Features.WindowsRegistry.ViewModels;

/// <summary>
/// A key node in the left tree. Children are discovered lazily on first expand (the regedit behaviour),
/// using the same dummy-child trick as the file-system tree so the expand arrow shows before load. What a
/// key holds is read through <see cref="RegistryKeyReader"/>; the node keeps only what the tree shows.
/// </summary>
public sealed partial class RegistryTreeNode : ObservableObject
{
    public RegistryKeyPath Key  { get; }
    public string          Name { get; }

    public RegistryRoot Root    => Key.Root;
    /// <summary>Path under the hive (e.g. <c>Software\Foo</c>); empty for the hive root node.</summary>
    public string       SubPath => Key.SubPath;
    /// <summary>Full path including the hive token, e.g. <c>HKCU\Software\Foo</c> (or just <c>HKCU</c>).</summary>
    public string       FullPath => Key.FullPath;

    public ObservableCollection<RegistryTreeNode> Children { get; } = [];

    // Dummy child keeps the expand arrow visible before the real load.
    internal static readonly RegistryTreeNode Dummy = new();

    private RegistryTreeNode()   // dummy only
    {
        Key  = RegistryKeyPath.HiveOf(RegistryRoot.CurrentUser);
        Name = "…";
    }

    public RegistryTreeNode(RegistryRoot root, string subPath, string name)
        : this(new RegistryKeyPath(root, subPath), name) { }

    public RegistryTreeNode(RegistryKeyPath key, string name)
    {
        Key  = key;
        Name = name;
        // Only show an expand arrow when the key actually has subkeys (cheap SubKeyCount probe).
        if (RegistryKeyReader.HasSubKeys(key))
            Children.Add(Dummy);
    }

    [ObservableProperty] private bool _isExpanded;
    [ObservableProperty] private bool _isSelected;

    partial void OnIsExpandedChanged(bool value)
    {
        if (value) LoadChildren();
    }

    /// <summary>The loaded child called <paramref name="name"/>, matched as the registry matches names.</summary>
    public RegistryTreeNode? ChildNamed(string name) =>
        Children.FirstOrDefault(c => !ReferenceEquals(c, Dummy) && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Discards loaded children back to the unexpanded (dummy) state so a re-expand re-reads.</summary>
    public void ResetChildren()
    {
        Children.Clear();
        if (RegistryKeyReader.HasSubKeys(Key))
            Children.Add(Dummy);
#pragma warning disable MVVMTK0034   // collapsed without loading: the next expand is what reads
        _isExpanded = false;
#pragma warning restore MVVMTK0034
        OnPropertyChanged(nameof(IsExpanded));
    }

    private void LoadChildren()
    {
        if (!(Children.Count == 1 && ReferenceEquals(Children[0], Dummy))) return;
        Children.Clear();
        foreach (var name in RegistryKeyReader.SubKeyNames(Key))
            Children.Add(new RegistryTreeNode(Key.Child(name), name));
    }
}
