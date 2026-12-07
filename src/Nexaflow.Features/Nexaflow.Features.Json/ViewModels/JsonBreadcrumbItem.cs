using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Json.Models;

namespace Nexaflow.Features.Json.ViewModels;

/// <summary>One step of the selected node's path, from <c>$</c> down: clicked, it selects that node.</summary>
public sealed class JsonBreadcrumbItem
{
    public string         Label           { get; init; } = string.Empty;
    public JsonNodeModel? Node            { get; init; }
    public IRelayCommand  NavigateCommand { get; init; } = null!;

    /// <summary>Whether a step follows this one, so a separator is drawn after it.</summary>
    public bool HasNext { get; init; }
}
