using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Interaction.Tree;
using Nexaflow.Localization;
using Nexaflow.Services.Initiatives.Product.Model;
using Nexaflow.Services.Initiatives.Product.Services;

namespace Nexaflow.Features.ProductManager.ViewModels;

/// <summary>A status as the product pages say it, and the order a click cycles it through. Its colour is the view's,
/// from the theme's <c>Status.*</c> tokens.</summary>
public static class StatusInfo
{
    public static readonly IReadOnlyList<Status> All = [Status.Should, Status.Shouldnt, Status.Done, Status.Faulted];

    public static string Display(Status s) => s switch
    {
        Status.Should   => Str.Get("ProductManager.Status.Should"),
        Status.Shouldnt => Str.Get("ProductManager.Status.Shouldnt"),
        Status.Done     => Str.Get("ProductManager.Status.Done"),
        Status.Faulted  => Str.Get("ProductManager.Status.Faulted"),
        _               => s.ToString().ToLowerInvariant()
    };

    /// <summary>The status a click on a status pill moves to: should → shouldn't → done → faulted → should.</summary>
    public static Status Next(Status s) => s switch
    {
        Status.Should   => Status.Shouldnt,
        Status.Shouldnt => Status.Done,
        Status.Done     => Status.Faulted,
        _               => Status.Should
    };
}

/// <summary>A row of "needs your attention": a faulted node, its note, and the way to it.</summary>
public sealed record AttentionRow(string Id, string Title, Status Status, string? Note)
{
    public static AttentionRow Of(ProductAggregator.AttentionNode node) => new(node.Id, node.Title, node.Status, node.Note);
}

/// <summary>
/// One cross-cutting concern shown as a box: its tag, a status that cycles on a click, the snaplinks it carries, and its
/// removal. Edits are gated to the editable (Current) version.
/// </summary>
public partial class ConcernBox : ObservableObject
{
    public ConcernLink Model { get; }
    public bool IsEditable { get; }
    private readonly Action _save;
    private readonly Action<ConcernBox> _remove;
    private readonly Action<ConcernBox> _editSnaplinks;

    [ObservableProperty] private Status _status;

    public ConcernBox(ConcernLink model, bool editable, Action save, Action<ConcernBox> remove, Action<ConcernBox> editSnaplinks)
    {
        Model          = model;
        IsEditable     = editable;
        _save          = save;
        _remove        = remove;
        _editSnaplinks = editSnaplinks;
        _status        = model.Status;
    }

    public string Tag => Model.Tag;
    public bool HasSnaplinks => Model.Snaplinks is { Count: > 0 };
    public IReadOnlyList<Snaplink> Snaplinks => Model.Snaplinks ?? [];

    partial void OnStatusChanged(Status value)
    {
        Model.Status = value;
        _save();
    }

    [RelayCommand]
    private void Cycle()
    {
        if (IsEditable) Status = StatusInfo.Next(Status);
    }

    [RelayCommand] private void Remove() { if (IsEditable) _remove(this); }
    [RelayCommand] private void EditSnaplinks() => _editSnaplinks(this);

    /// <summary>Re-raises what follows from the concern's snaplinks after they were edited.</summary>
    public void RefreshSnaplinks()
    {
        OnPropertyChanged(nameof(HasSnaplinks));
        OnPropertyChanged(nameof(Snaplinks));
    }
}

/// <summary>A defined concern in Settings: its name, whether new nodes get it, whether it needs a snaplink once settled, and its removal.</summary>
public partial class ConcernDefRow : ObservableObject
{
    public string Name { get; }
    private readonly Action<ConcernDefRow> _remove;

    [ObservableProperty] private bool _isDefault;

    /// <summary>Must a node's link to this concern carry a snaplink once done or faulted? (Tests need proof.)</summary>
    [ObservableProperty] private bool _requiresSnaplink;

    public ConcernDefRow(string name, bool isDefault, bool requiresSnaplink, Action<ConcernDefRow> remove)
    {
        Name              = name;
        _isDefault        = isDefault;
        _requiresSnaplink = requiresSnaplink;
        _remove           = remove;
    }

    [RelayCommand] private void Remove() => _remove(this);

    public ConcernDef ToDef() => new() { Name = Name, IsDefault = IsDefault, RequiresSnaplink = RequiresSnaplink };
}

/// <summary>A snaplink row: its type, what it points at, its status, and the ways to open or remove it.</summary>
public partial class SnaplinkRow : ObservableObject
{
    public Snaplink Model { get; }
    private readonly Action _save;
    private readonly Action<SnaplinkRow> _remove;
    private readonly Action<SnaplinkRow>? _open;

    public string Type => Model.Type;
    public string Display => Model.Display;

    /// <summary>What a menu lists it by: just the file (or the URL) — not the heading or class.method under it.</summary>
    public string FileLabel => FileLabelOf(Model);

    public static string FileLabelOf(Snaplink link) => link.Type == "url"
        ? link.Target ?? "(url)"
        : string.IsNullOrEmpty(link.Doc) ? link.Display : Path.GetFileName(link.Doc);

    [ObservableProperty] private Status _status;

    public SnaplinkRow(Snaplink model, Action save, Action<SnaplinkRow> remove, Action<SnaplinkRow>? open = null)
    {
        Model   = model;
        _save   = save;
        _remove = remove;
        _open   = open;
        _status = model.Status ?? Status.Should;
    }

    partial void OnStatusChanged(Status value) { Model.Status = value; _save(); }

    [RelayCommand] private void Remove() => _remove(this);
    [RelayCommand] private void Open() => _open?.Invoke(this);
}

/// <summary>
/// A node in the Restructure card's tree, which is dragged to re-parent. The top entry is the product itself
/// (<see cref="IsProductRoot"/>): the place to drop a node to make it top-level, never dragged itself.
/// </summary>
public sealed partial class RestructureNode(string id, string title, Status? status) : ObservableObject, ITreeNode
{
    public string Id { get; } = id;
    public string Title { get; } = title;

    /// <summary>The node's own status, drawn as a dot beside it; none for the product row.</summary>
    public Status? Status { get; } = status;

    public bool IsProductRoot => Id == Model.ProductEditing.RootSentinel;

    public ObservableCollection<RestructureNode> Children { get; } = [];

    IReadOnlyList<ITreeNode> ITreeNode.Children => Children;

    public bool HasChildren => Children.Count > 0;

    /// <summary>Open from the start: the card is for seeing the whole shape at once.</summary>
    [ObservableProperty] private bool _isExpanded = true;
}
