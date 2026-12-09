using CommunityToolkit.Mvvm.ComponentModel;
using Nexaflow.Features.ProductManager.Graph.Model;

namespace Nexaflow.Features.ProductManager.Graph.ViewModels;

/// <summary>
/// One community in the Segments rail: its swatch (the colour its nodes are filled with), the node that names it, how many of
/// its nodes the neighbourhood holds, and a show/hide toggle. The starting visibility is written to the field, so building a
/// row never calls back — only the reader's toggle does.
/// </summary>
public sealed partial class CommunitySegmentViewModel : ObservableObject
{
    private readonly Action<CommunitySegmentViewModel>? _onToggle;

    public CommunitySegmentViewModel(int id, string label, int count, bool isVisible, Action<CommunitySegmentViewModel>? onToggle)
    {
        Id = id;
        Label = label;
        _count = count;
        _isVisible = isVisible;
        _onToggle = onToggle;
    }

    public int Id { get; }
    public string Label { get; }

    /// <summary>The theme swatch the community is drawn in.</summary>
    public string SwatchKey => GraphPalette.CommunityKey(Id);

    /// <summary>How many nodes this community contributes to the neighbourhood.</summary>
    [ObservableProperty] private int _count;

    /// <summary>Whether the community's nodes are shown; two-way with the row's check box.</summary>
    [ObservableProperty] private bool _isVisible;

    partial void OnIsVisibleChanged(bool value) => _onToggle?.Invoke(this);
}
