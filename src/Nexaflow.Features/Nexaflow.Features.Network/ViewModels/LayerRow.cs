using CommunityToolkit.Mvvm.ComponentModel;

namespace Nexaflow.Features.Network.ViewModels;

/// <summary>One installed discovery layer, and whether the user wants it.</summary>
public sealed partial class LayerRow(string id, string name, string description, bool enabled) : ObservableObject
{
    public string Id { get; } = id;
    public string Name { get; } = name;
    public string Description { get; } = description;

    [ObservableProperty] private bool _isEnabled = enabled;
}
