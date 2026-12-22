using CommunityToolkit.Mvvm.Input;
using Nexaflow.Features.Projects.Model;

namespace Nexaflow.Features.Projects.ViewModels;

/// <summary>The page's part in its project's tasks: the tab over them, and the ways to it.</summary>
public partial class ProjectDetailViewModel
{
    /// <summary>What the Tasks tab shows.</summary>
    public ProjectTasksViewModel Tasks { get; }

    /// <summary>Shows a task, selected; false when the project has none with that id.</summary>
    internal bool ShowTask(Guid id)
    {
        if (!Tasks.ShowTask(id)) return false;
        SelectedTabIndex = TasksTab;
        return true;
    }

    /// <summary>Begins a task from the backlog item, for the person to say what it may do.</summary>
    [RelayCommand]
    private void MakeTask(BacklogItemViewModel? item)
    {
        item ??= SelectedItem;
        if (item is null || IsReadOnly) return;
        Tasks.Begin(TaskFor(item));
        SelectedTabIndex = TasksTab;
    }

    /// <summary>The task of carrying out <paramref name="item"/>.</summary>
    internal static AgentTask TaskFor(BacklogItemViewModel item) => new()
    {
        Title = item.Title,
        Item  = item.Id,
        Text  = $"Carry out the backlog item '{item.Title}'."
              + (string.IsNullOrWhiteSpace(item.Description) ? string.Empty : $"\n\n{item.Description}"),
    };
}
