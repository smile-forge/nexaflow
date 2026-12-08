using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Dotnet.Models;

namespace Nexaflow.Features.Dotnet.ViewModels;

/// <summary>
/// One target offered by a picker of the viewlet — a solution or project to act on, or a project for a solution to run: its name,
/// where it is, whether it is the one in use, and picking it.
/// </summary>
public sealed partial class DotnetTargetChoice(DotnetTarget target, Action<DotnetTarget> pick) : ObservableObject
{
    public DotnetTarget Target => target;

    public string DisplayName => target.DisplayName;

    /// <summary>The file, so two of one name are told apart.</summary>
    public string Path => target.Path;

    /// <summary>True for the one in use now.</summary>
    [ObservableProperty] private bool _isCurrent;

    [RelayCommand]
    private void Pick() => pick(target);
}
