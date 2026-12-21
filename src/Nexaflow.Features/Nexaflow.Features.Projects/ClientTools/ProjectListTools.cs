using Nexaflow.Features.Common.ClientTools;
using Nexaflow.Features.Projects.Model;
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

        new DelegateClientTool(
            "set_project_bucket",
            "Choose which bucket the list shows - the active projects, the shelf or the archive - as the list's three tabs do. list_projects, " +
            "read_project and the others then work on that bucket.",
            [ new ClientToolParameter("bucket", "\"projects\", \"shelf\" or \"archive\".") ],
            ToolSafety.SafeOperation,
            async (args, _) =>
            {
                if (!vm.IsEnabled) return ToolResult.Error("The Projects feature is disabled for this workspace.");
                var bucket = ToolArgs.Str(args, "bucket", "tab", "name")?.Trim().ToLowerInvariant() switch
                {
                    "projects" or "project" or "active" => ProjectBucket.Projects,
                    "shelf" or "shelved"                => ProjectBucket.Shelf,
                    "archive" or "archives" or "archived" => ProjectBucket.Archive,
                    _                                   => (ProjectBucket?)null,
                };
                if (bucket is null) return ToolResult.Error("'bucket' must be projects, shelf or archive.");
                await vm.RunOnUiAsync(() => vm.SelectedBucket = bucket.Value);
                return ToolResult.Ok($"{vm.SelectedBucket} bucket", $"The list shows the {vm.SelectedBucket} bucket: {vm.ProjectCount} project(s).");
            }),

        MoveTool(vm, "archive_project", ProjectBucket.Archive, "Put an active project away in the archive, moving its folder to the archive folder, as the Archive button does.", activeOnly: true),
        MoveTool(vm, "shelve_project", ProjectBucket.Shelf, "Put an active project on the shelf, moving its folder to the shelf folder, as the Shelf button does.", activeOnly: true),
        MoveTool(vm, "reactivate_project", ProjectBucket.Projects, "Bring a project on the shelf or in the archive back among the active projects, moving its folder to the projects folder, as the Reactivate button does.", activeOnly: false),
    ];

    /// <summary>A tool that moves a project's folder into <paramref name="to"/>'s: the person's project goes somewhere else on disk, so it asks first.</summary>
    private static DelegateClientTool MoveTool(ProjectsViewModel vm, string name, ProjectBucket to, string what, bool activeOnly) => new(
        name,
        what + " Identify the project by folder name or display name; defaults to the selected project. The move runs in the background and the list is read again when it lands.",
        [ new ClientToolParameter("project", "Folder name or display name. Optional - defaults to the selected project.", Required: false) ],
        ToolSafety.RequiresApproval,
        async (args, _) =>
        {
            if (!vm.IsEnabled) return ToolResult.Error("The Projects feature is disabled for this workspace.");
            if (activeOnly != vm.SelectedBucket.IsActive())
                return ToolResult.Error(activeOnly
                    ? $"Only a project among the active projects can be put away; the list is showing the {vm.SelectedBucket} bucket (reactivate_project brings one back)."
                    : "A project among the active projects is already active; the list is showing the Projects bucket (set_project_bucket chooses another).");
            var key  = ToolArgs.Str(args, "project", "name", "folder", "id");
            var item = Find(vm, key);
            if (item is null)
                return ToolResult.Error(key is null ? "No project is selected." : $"No project named '{key}' in the {vm.SelectedBucket} bucket.");

            var moved = await vm.RunOnUiAsync(() => vm.MoveProjectAsync(item, to));
            return moved
                ? ToolResult.Ok($"moved '{item.DisplayName}'", $"Moved '{item.DisplayName}' to the {to} bucket.")
                : ToolResult.Error($"Could not move '{item.DisplayName}'", $"'{item.DisplayName}' was not moved to the {to} bucket: no folder is set for it, another move is under way, or the copy failed.");
        });

    private static ProjectSummaryItem? Find(ProjectsViewModel vm, string? key) => key is null
        ? vm.SelectedProject
        : vm.Projects.FirstOrDefault(p => string.Equals(p.FolderName, key, StringComparison.OrdinalIgnoreCase)
                                       || string.Equals(p.DisplayName, key, StringComparison.OrdinalIgnoreCase));

    private static async Task<ToolResult> OpenAsync(ProjectsViewModel vm, System.Text.Json.Nodes.JsonObject args, Action<ProjectSummaryItem> open, string said)
    {
        if (!vm.IsEnabled) return ToolResult.Error("The Projects feature is disabled for this workspace.");
        var key  = ToolArgs.Str(args, "project", "name", "folder", "id");
        var item = Find(vm, key);
        if (item is null)
            return ToolResult.Error(key is null ? "No project is selected." : $"No project named '{key}' in the {vm.SelectedBucket} bucket.");

        await vm.RunOnUiAsync(() => open(item));
        return ToolResult.Ok("opened", $"{said} '{item.DisplayName}'.");
    }
}
