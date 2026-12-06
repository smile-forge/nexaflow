using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Icons;
using Nexaflow.IO.Network.Actions;

namespace Nexaflow.Features.Network.ViewModels;

/// <summary>One action, already bound to the device it was offered for.</summary>
public sealed partial class ActionRow(IDeviceAction action, Func<IDeviceAction, Task> run) : ObservableObject
{
    public IDeviceAction Action { get; } = action;
    public string DisplayName => Action.DisplayName;

    /// <summary>The action's own icon, drawn as the shell draws every icon.</summary>
    public IconRef Icon { get; } = IconRef.Parse(action.Icon);

    public string Description => Action.Description;
    public bool IsDestructive => Action.IsDestructive;

    [RelayCommand]
    private Task Run() => run(Action);
}
