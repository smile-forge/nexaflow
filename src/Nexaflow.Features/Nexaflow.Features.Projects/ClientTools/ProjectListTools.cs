using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects.ViewModels;

namespace Nexaflow.Features.Projects.ClientTools;

/// <summary>
/// What the person does in the project list besides reading it: read the folder again, open a project's page, open its files. Each leaves
/// the page and the shell as the list's buttons do.
/// </summary>
internal static class ProjectListTools
{
    public static IReadOnlyList<IClientTool> For(ProjectsViewModel vm) =>
    [
        new DelegateClientTool(
            "refresh_projects",
            "Read the current bucket's folder again, as the list's refresh button does, so projects added or changed on disk since are listed.",
            [],
            ToolSafety.SafeOperation,
            async (_, _) =>
            {
                if (!vm.IsEnabled) return ToolResult.Error("The Projects feature is disabled for this workspace.");
                await vm.RunOnUiAsync(() => vm.RefreshCommand.Execute(null));
                return ToolResult.Ok("refreshed", $"{vm.ProjectCount} project(s) in the {vm.SelectedBucket} bucket.");
            }),

        new DelegateClientTool(
            "open_project",
            "Open a project's own page (its description, criteria and backlog) in a tab, as the list's Open Project button does. Identify it by folder " +
            "name or display name; defaults to the selected project.",
            [ new ClientToolParameter("project", "Folder name or display name. Optional - defaults to the selected project.", Required: false) ],
            ToolSafety.SafeOperation,
            (args, _) => OpenAsync(vm, args, item => vm.OpenProjectCommand.Execute(item), "Opened the page of")),

        new DelegateClientTool(
            "open_project_files",
            "Open a project's folder in a file tab, as the list's Open Files button does. Identify it by folder name or display name; defaults to the " +
            "selected project.",
            [ new ClientToolParameter("project", "Folder name or display name. Optional - defaults to the selected project.", Required: false) ],
            ToolSafety.SafeOperation,
            (args, _) => OpenAsync(vm, args, item => vm.OpenFilesCommand.Execute(item), "Opened the files of")),
    ];

    private static async Task<ToolResult> OpenAsync(ProjectsViewModel vm, System.Text.Json.Nodes.JsonObject args, Action<ProjectSummaryItem> open, string said)
    {
        if (!vm.IsEnabled) return ToolResult.Error("The Projects feature is disabled for this workspace.");
        var key  = ToolArgs.Str(args, "project", "name", "folder", "id");
        var item = key is null
            ? vm.SelectedProject
            : vm.Projects.FirstOrDefault(p => string.Equals(p.FolderName, key, StringComparison.OrdinalIgnoreCase)
                                           || string.Equals(p.DisplayName, key, StringComparison.OrdinalIgnoreCase));
        if (item is null)
            return ToolResult.Error(key is null ? "No project is selected." : $"No project named '{key}' in the {vm.SelectedBucket} bucket.");

        await vm.RunOnUiAsync(() => open(item));
        return ToolResult.Ok("opened", $"{said} '{item.DisplayName}'.");
    }
}
